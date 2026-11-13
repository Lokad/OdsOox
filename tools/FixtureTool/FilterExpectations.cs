using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Fixture intent resolves live package targets and checks criteria separately from saved
// hidden state and data. It never reapplies predicates or infers visibility from cell values.
public static class FilterExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
        var roots = Links("").Where(e => (string?)e.Attribute("Type") == r.NamespaceName + "/officeDocument").ToArray();
        Require(roots.Length == 1, "Filter workbook root differs."); if (roots.Length != 1) { return errors; }
        var bookPart = Target("", roots[0]); var book = Read(bookPart); var links = Links(bookPart);
        var stringLinks = links.Where(e => (string?)e.Attribute("Type") == r.NamespaceName + "/sharedStrings" && (string?)e.Attribute("TargetMode") != "External").ToArray();
        Require(stringLinks.Length <= 1, "Shared strings are ambiguous.");
        var strings = stringLinks.Length == 1 ? Read(Target(bookPart, stringLinks[0])).Root?.Elements(s + "si").ToArray() ?? [] : [];
        var sheets = book.Descendants(s + "sheet").ToArray();
        var specs = intent.GetProperty("filtering").EnumerateArray().ToArray();
        Require(sheets.Length == specs.Length, "Filter worksheet count differs.");
        var databaseNames = specs.Select(e => e.GetProperty("databaseName").GetString()).ToArray();
        Require(book.Descendants(s + "definedName").Where(n => !((string?)n.Attribute("name") ?? "").StartsWith("_xlnm.", StringComparison.Ordinal))
            .All(n => n.Attribute("localSheetId") is null && databaseNames.Contains(ContentExpectations.DecodeXstring((string?)n.Attribute("name") ?? ""), StringComparer.Ordinal)), "Unexpected database name content.");
        foreach (var spec in specs)
        {
            var selected = sheets.Where(e => ContentExpectations.DecodeXstring((string?)e.Attribute("name") ?? "") == spec.GetProperty("sheet").GetString()).ToArray();
            Require(selected.Length == 1, "Filter sheet identity differs."); if (selected.Length != 1) { continue; }
            var related = links.Where(e => (string?)e.Attribute("Id") == (string?)selected[0].Attribute(r + "id")
                && (string?)e.Attribute("Type") == r.NamespaceName + "/worksheet" && (string?)e.Attribute("TargetMode") != "External").ToArray();
            Require(related.Length == 1, "Filter worksheet relationship differs."); if (related.Length != 1) { continue; }
            var sheetPart = Target(bookPart, related[0]); var sheet = Read(sheetPart);
            var tables = new List<XElement>(); var tableLinks = sheet.Root?.Element(s + "tableParts")?.Elements(s + "tablePart").ToArray() ?? [];
            if (tableLinks.Length != 0)
            {
                var local = Links(sheetPart);
                foreach (var item in tableLinks)
                {
                    var targets = local.Where(e => (string?)e.Attribute("Id") == (string?)item.Attribute(r + "id")
                        && (string?)e.Attribute("Type") == r.NamespaceName + "/table" && (string?)e.Attribute("TargetMode") != "External").ToArray();
                    Require(targets.Length == 1, "Live filter table relationship differs.");
                    if (targets.Length == 1 && Read(Target(sheetPart, targets[0])).Root is { } table) { tables.Add(table); }
                }
            }
            var expectedName = spec.GetProperty("databaseName").GetString() ?? "";
            Require(tables.Count <= 1, "Filter table binding is ambiguous.");
            var expectedRange = spec.GetProperty("range").GetString() ?? "";
            var expectedSheet = spec.GetProperty("sheet").GetString() ?? "";
            var aliases = book.Descendants(s + "definedName").Where(n => ContentExpectations.DecodeXstring((string?)n.Attribute("name") ?? "") == expectedName
                && n.Attribute("localSheetId") is null).ToArray();
            var qualified = "'" + expectedSheet.Replace("'", "''", StringComparison.Ordinal) + "'!" + expectedRange;
            var aliasMatches = aliases.Length == 1 && new[] { qualified, expectedSheet + "!" + expectedRange }
                .Contains(ContentExpectations.DecodeXstring(aliases[0].Value).Replace("$", "", StringComparison.Ordinal), StringComparer.Ordinal);
            var namedTables = tables.Where(t => ContentExpectations.DecodeXstring((string?)t.Attribute("displayName") ?? "") == expectedName
                && ((string?)t.Attribute("name") is null || ContentExpectations.DecodeXstring((string?)t.Attribute("name") ?? "") == expectedName)).ToArray();
            Require(aliasMatches || namedTables.Length == 1, "Database full-range identity differs.");
            foreach (var table in tables)
            {
                Require(((string?)table.Attribute("ref") ?? "").Replace("$", "", StringComparison.Ordinal) == expectedRange
                    && ((string?)table.Attribute("headerRowCount") ?? "1") == "1" && ((string?)table.Attribute("totalsRowCount") ?? "0") == "0", "Filter table bounds/header policy differs.");
                var headers = table.Element(s + "tableColumns")?.Elements(s + "tableColumn").Select(c => ContentExpectations.DecodeXstring((string?)c.Attribute("name") ?? "")).ToArray() ?? [];
                Require(headers.SequenceEqual(spec.GetProperty("headers").EnumerateArray().Select(h => h.GetString())), "Filter table header identities differ.");
            }
            var filters = (sheet.Root?.Elements(s + "autoFilter") ?? []).Concat(tables.SelectMany(t => t.Elements(s + "autoFilter"))).ToArray();
            Require(filters.Length == 1, "Native filter range is missing or ambiguous.");
            var filter = filters.FirstOrDefault();
            Require(((string?)filter?.Attribute("ref") ?? "").Replace("$", "", StringComparison.Ordinal) == spec.GetProperty("range").GetString(), "Filter area differs.");
            Require(Flag(sheet.Root?.Element(s + "sheetPr"), "filterMode", false) == spec.GetProperty("active").GetBoolean(), "Applied filter mode differs.");
            var actual = filter?.Elements(s + "filterColumn").ToArray() ?? []; var columns = spec.GetProperty("columns").EnumerateArray().ToArray();
            Require(filter is null || filter.Elements().Count() == actual.Length, "Unexpected filter operation content.");
            var width = spec.GetProperty("width").GetInt32(); var buttons = spec.GetProperty("buttons").GetBoolean();
            Require(actual.Select(e => Integer(e, "colId")).Distinct().Count() == actual.Length, "Filter fields are duplicated.");
            Require(actual.All(e => Integer(e, "colId") >= 0 && Integer(e, "colId") < width), "Filter field is outside its range.");
            for (var field = 0; field < width; field++)
            {
                var found = actual.Where(e => Integer(e, "colId") == field).ToArray();
                var wanted = columns.Where(e => e.GetProperty("field").GetInt32() == field).ToArray();
                Require(found.Length <= 1 && wanted.Length <= 1, "Filter field is ambiguous.");
                Require(found.Length == (wanted.Length != 0 || !buttons ? 1 : 0), "Filter column/control coverage differs.");
                if (found.Length != 1) { continue; }
                var node = found[0];
                Require((!Flag(node, "hiddenButton", false) && Flag(node, "showButton", true)) == buttons, "Filter button visibility differs.");
                if (wanted.Length == 0) { Require(!node.HasElements, "Unexpected field predicate."); continue; }
                var expected = wanted[0]; var kind = expected.GetProperty("kind").GetString();
                if (kind == "selection")
                {
                    var selection = node.Element(s + "filters");
                    Require(node.Elements().Count() == 1, "Selection filter kind differs.");
                    string[] values; bool blank;
                    if (selection is not null)
                    {
                        values = selection.Elements(s + "filter").Select(e => ContentExpectations.DecodeXstring((string?)e.Attribute("val") ?? "")).Order(StringComparer.Ordinal).ToArray();
                        Require(selection.Elements().Count() == values.Length, "Unexpected selection operation content.");
                        blank = Flag(selection, "blank", false);
                    }
                    else
                    {
                        var custom = node.Element(s + "customFilters");
                        var clauses = custom?.Elements(s + "customFilter").ToArray() ?? [];
                        Require(clauses.Length != 0 && !Flag(custom, "and", false) && clauses.All(c => (string?)c.Attribute("operator") is null or "equal"), "Selection disjunction differs.");
                        Require(custom?.Elements().Count() == clauses.Length, "Unexpected selection operation content.");
                        var decoded = clauses.Select(c => LiteralPattern(ContentExpectations.DecodeXstring((string?)c.Attribute("val") ?? ""))).ToArray();
                        Require(decoded.All(v => v is not null), "Selection changed into a wildcard pattern.");
                        blank = decoded.Contains(""); values = decoded.Where(v => v is not null && v.Length != 0).Select(v => v ?? "").Order(StringComparer.Ordinal).ToArray();
                    }
                    Require(values.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(expected.GetProperty("values").EnumerateArray().Select(e => e.GetString()).Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase), "Selected filter values differ.");
                    Require(blank == expected.GetProperty("blank").GetBoolean(), "Blank selection differs.");
                }
                else
                {
                    var custom = node.Element(s + "customFilters"); var clauses = custom?.Elements(s + "customFilter").ToArray() ?? [];
                    Require(custom is not null && node.Elements().Count() == 1, "Comparison filter kind differs.");
                    Require(custom?.Elements().Count() == clauses.Length, "Unexpected comparison operation content.");
                    Require(clauses.Length == expected.GetProperty("clauses").GetArrayLength(), "Filter clause count differs.");
                    if (clauses.Length > 1) { Require(Flag(custom, "and", false) == expected.GetProperty("and").GetBoolean(), "Filter conjunction differs."); }
                    string Key(string op, string value) => op + ":" + (kind == "number" ? NumericLiterals.Canonical(value, false) ?? "!invalid:" + value : value.ToUpperInvariant());
                    var expectedKeys = expected.GetProperty("clauses").EnumerateArray().Select(c => Key(c.GetProperty("operator").GetString() ?? "", c.GetProperty("value").GetString() ?? "")).Order(StringComparer.Ordinal);
                    var actualKeys = clauses.Select(c => Key((string?)c.Attribute("operator") ?? "equal", ContentExpectations.DecodeXstring((string?)c.Attribute("val") ?? ""))).Order(StringComparer.Ordinal);
                    Require(actualKeys.SequenceEqual(expectedKeys), "Filter operator/literal pattern differs.");
                }
            }
            var hidden = sheet.Descendants(s + "row").Where(e => Flag(e, "hidden", false)).Select(e => Integer(e, "r")).Order().ToArray();
            Require(hidden.SequenceEqual(spec.GetProperty("hidden").EnumerateArray().Select(e => e.GetInt32()).Order()), "Saved row visibility differs.");
            var cells = sheet.Descendants(s + "c").Where(c => c.Element(s + "v") is not null || c.Element(s + "f") is not null
                || c.Element(s + "is") is not null || (string?)c.Attribute("t") is "inlineStr" or "s" or "str" or "b" or "e" or "d").ToArray();
            var expectedCells = spec.GetProperty("cells").EnumerateObject().ToArray();
            Require(cells.Length == expectedCells.Length, "Filtered worksheet cell count differs.");
            foreach (var wanted in expectedCells)
            {
                var found = cells.Where(e => (string?)e.Attribute("r") == wanted.Name).ToArray();
                Require(found.Length == 1, "Filtered cell binding differs."); if (found.Length != 1) { continue; }
                var cell = found[0]; var type = wanted.Value.GetProperty("type").GetString();
                var cellKind = (string?)cell.Attribute("t"); var scalar = cell.Element(s + "v")?.Value ?? "";
                XElement? text = cell.Element(s + "is");
                if (cellKind == "s")
                {
                    var valid = int.TryParse(scalar, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id >= 0 && id < strings.Length;
                    Require(valid, "Filtered shared-string binding differs."); text = valid ? strings[id] : null;
                }
                var value = type == "string" ? cellKind == "str" ? ContentExpectations.DecodeXstring(scalar) : string.Concat(text?.Descendants(s + "t").Select(e => ContentExpectations.DecodeXstring(e.Value)) ?? []) : scalar;
                Require(type == "string" ? cellKind is "inlineStr" or "s" or "str" : cellKind is null or "n", "Filtered cell type differs.");
                var expectedValue = wanted.Value.GetProperty("value").GetString();
                Require(type == "string" ? value == expectedValue : value is not null && NumericLiterals.Canonical(value, false) == NumericLiterals.Canonical(expectedValue ?? "", false), "Filtered cell value differs.");
                Require(cell.Element(s + "f")?.Value == (wanted.Value.TryGetProperty("formula", out var formula) ? formula.GetString() : null), "Filtered formula/cache differs.");
            }
        }
        return errors;

        bool Flag(XElement? node, string name, bool fallback)
        {
            var value = (string?)node?.Attribute(name); if (value is null) { return fallback; }
            Require(value is "true" or "false" or "1" or "0", "A filter state flag is invalid.");
            return value is "true" or "1";
        }
        static int Integer(XElement element, string name) => int.TryParse((string?)element.Attribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : -1;
        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing filter part.")).Open(); return XDocument.Load(stream); }
        XElement[] Links(string part)
        {
            var slash = part.LastIndexOf('/'); var rel = part.Length == 0 ? "_rels/.rels" : part[..(slash + 1)] + "_rels/" + part[(slash + 1)..] + ".rels";
            return Read(rel).Root?.Elements(p + "Relationship").ToArray() ?? [];
        }
        static string Target(string source, XElement link) => Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + source), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
    }

    private static string? LiteralPattern(string value)
    {
        var result = new System.Text.StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] is '*' or '?') { return null; }
            if (value[i] == '~' && i + 1 < value.Length && value[i + 1] is '*' or '?' or '~') { i++; }
            result.Append(value[i]);
        }
        return result.ToString();
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Literal validation intent follows live OPC relationships and compares covered areas
// without expanding cells. Equivalent rectangle splitting and numeric spellings pass.
public static class ValidationExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
        var roots = Links("").Where(e => (string?)e.Attribute("Type") == r.NamespaceName + "/officeDocument").ToArray();
        Require(roots.Length == 1, "Validation workbook root differs."); if (roots.Length != 1) { return errors; }
        var bookPart = Target("", roots[0]); var book = Read(bookPart); var links = Links(bookPart);
        var sheets = book.Descendants(s + "sheet").ToArray();
        CheckDateSystem(book, intent, errors);
        var specifications = intent.GetProperty("validations").EnumerateArray().ToArray();
        var completeData = intent.TryGetProperty("validationData", out var data) && data.GetBoolean();
        var listSources = completeData ? new ValidationListSources(zip, bookPart, book, links, intent, errors) : null;
        if (!completeData) { Require(sheets.Length == specifications.Length, "Validation worksheet count differs."); }
        foreach (var spec in specifications)
        {
            var selected = sheets.Where(e => ContentExpectations.DecodeXstring((string?)e.Attribute("name") ?? "") == spec.GetProperty("sheet").GetString()).ToArray();
            Require(selected.Length == 1, "Validation sheet identity differs."); if (selected.Length != 1) { continue; }
            var related = links.Where(e => (string?)e.Attribute("Id") == (string?)selected[0].Attribute(r + "id")
                && (string?)e.Attribute("Type") == r.NamespaceName + "/worksheet" && (string?)e.Attribute("TargetMode") != "External").ToArray();
            Require(related.Length == 1, "Validation worksheet relationship differs."); if (related.Length != 1) { continue; }
            var sheet = Read(Target(bookPart, related[0]));
            var sheetIndex = Array.IndexOf(sheets, selected[0]);
            listSources?.CheckOriginalSheet(sheet, spec, sheetIndex);
            var actual = new List<(Rectangle Area, XElement Rule)>();
            foreach (var node in sheet.Descendants(s + "dataValidation"))
            {
                var references = ((string?)node.Attribute("sqref") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                Require(references.Length != 0, "A validation binding is empty.");
                foreach (var reference in references)
                {
                    if (Rectangle.TryParse(reference, out var area)) { actual.Add((area, node)); }
                    else { Require(false, "A validation range is invalid."); }
                }
            }
            var expected = spec.GetProperty("rules").EnumerateArray().Select(rule =>
            {
                if (!Rectangle.TryParse(rule.GetProperty("range").GetString() ?? "", out var area)) { throw new InvalidDataException("Invalid authored validation area."); }
                return (Area: area, Rule: rule);
            }).ToArray();
            foreach (var wanted in expected)
            {
                long covered = 0;
                foreach (var found in actual)
                {
                    var overlap = wanted.Area.Intersection(found.Area);
                    if (overlap == 0) { continue; }
                    covered += overlap; CheckRule(found.Rule, wanted.Rule, sheetIndex, found.Area);
                }
                Require(covered == wanted.Area.Size, "Validation coverage differs.");
            }
            for (var i = 0; i < actual.Count; i++)
            {
                var area = actual[i].Area;
                Require(expected.Sum(wanted => wanted.Area.Intersection(area)) == area.Size, "An unexpected cell has validation.");
                for (var j = 0; j < i; j++) { Require(area.Intersection(actual[j].Area) == 0, "Validation bindings overlap."); }
            }
        }
        listSources?.Complete();
        return errors;

        void CheckRule(XElement node, JsonElement wanted, int sheetIndex, Rectangle area)
        {
            var type = (string?)node.Attribute("type") ?? "none";
            var expectedType = wanted.GetProperty("type").GetString();
            var blankOnly = expectedType == "none" && !wanted.GetProperty("allowEmpty").GetBoolean();
            var typed = expectedType is not ("none" or "list" or "custom");
            var blankValues = new Dictionary<(NameCell Cell, string Operand), NameValue>();
            Require(type == (blankOnly ? "custom" : expectedType), "Validation type differs.");
            if (expectedType is not ("none" or "list" or "custom"))
            {
                Require(((string?)node.Attribute("operator") ?? "between") == wanted.GetProperty("operator").GetString(), "Validation operator differs.");
            }
            if (expectedType == "list")
            {
                if (listSources is null) { throw new InvalidDataException("Literal-list intent requires the complete validationData profile."); }
                listSources.CheckList(node, wanted, sheetIndex);
            }
            else if (blankOnly)
            {
                var formulas = node.Elements(s + "formula1").ToArray(); Require(formulas.Length == 1 && !node.Elements(s + "formula2").Any(), "Blank-only validation operands differ.");
                if (formulas.Length == 1)
                {
                    foreach (var point in Corners())
                    { Require(ReferencedValidationExpectations.BlankOnlyMatches(Parse(formulas[0], point), Self(point)), "Blank-only validation binding differs."); }
                }
            }
            else { Operand("formula1", "first"); Operand("formula2", "second"); }
            if (typed)
            {
                foreach (var point in Corners())
                {
                    NameValue? first = blankValues.TryGetValue((point, "formula1"), out var lower) ? lower : null;
                    NameValue? second = blankValues.TryGetValue((point, "formula2"), out var upper) ? upper : null;
                    Require(BooleanBlank() || ReferencedValidationExpectations.BlankAccepted(wanted.GetProperty("operator").GetString() ?? "between", first, second)
                        == wanted.GetProperty("allowEmpty").GetBoolean(), "Validation empty-cell acceptance differs.");
                }
            }
            Flag("allowBlank", "allowEmpty"); Flag("showInputMessage", "showInput"); Flag("showErrorMessage", "showError");
            Require(((string?)node.Attribute("errorStyle") ?? "stop") == wanted.GetProperty("errorStyle").GetString(), "Validation error action differs.");
            foreach (var name in new[] { "promptTitle", "prompt", "errorTitle", "error" })
            {
                Require(ContentExpectations.DecodeXstring((string?)node.Attribute(name) ?? "") == wanted.GetProperty(name).GetString(), "Validation " + name + " differs.");
            }
            void Flag(string name, string property)
            {
                var value = (string?)node.Attribute(name) ?? "false";
                Require(value is "true" or "false" or "1" or "0", "A validation flag is invalid.");
                var expected = wanted.GetProperty(property).GetBoolean();
                if (name == "allowBlank" && typed)
                { Require(value is "false" or "0" || expected, "Validation blank bypass differs."); return; }
                Require((value is "true" or "1") == expected, "Validation " + name + " differs.");
            }
            void Operand(string name, string property)
            {
                var values = node.Elements(s + name).ToArray();
                if (!wanted.TryGetProperty(property, out var value)) { Require(values.Length == 0, "Unexpected validation operand."); return; }
                Require(values.Length == 1, "Validation literal operand differs."); if (values.Length != 1) { return; }
                foreach (var point in Corners())
                {
                    var parsed = Parse(values[0], point);
                    var bound = typed ? ReferencedValidationExpectations.SplitBound(parsed, Self(point)) : (Body: parsed, Blank: parsed);
                    blankValues.Add((point, name), bound.Blank);
                    var matches = value.ValueKind == JsonValueKind.Object
                        ? ReferencedValidationExpectations.ExpressionMatches(bound.Body, value)
                        : ReferencedValidationExpectations.LiteralMatches(bound.Body, value.GetString() ?? "");
                    Require(matches, "Validation operand or blank policy differs.");
                }
            }
            IEnumerable<NameCell> Corners() => new[] { new NameCell(area.Top, area.Left), new(area.Bottom, area.Right) }.Distinct();
            bool BooleanBlank() => (string?)node.Attribute("allowBlank") is "1" or "true";
            NameArea Self(NameCell point) => new((string?)sheets[sheetIndex].Attribute("name") ?? "", point.Row, point.Column, point.Row, point.Column);
            NameValue Parse(XElement formula, NameCell point)
            {
                var first = ((string?)node.Attribute("sqref") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                if (!Rectangle.TryParse(first, out var anchor)) { return NameValue.Failure("#REF!"); }
                return new NamedReferenceFormula(ContentExpectations.DecodeXstring(formula.Value), Self(point).Sheet, point.Row, point.Column, false,
                    new(anchor.Top, anchor.Left), static (_, _) => NameValue.Failure("#NAME?"), errors).Read();
            }
        }
        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing validation part.")).Open(); return XDocument.Load(stream); }
        XElement[] Links(string part)
        {
            var slash = part.LastIndexOf('/'); var rel = part.Length == 0 ? "_rels/.rels" : part[..(slash + 1)] + "_rels/" + part[(slash + 1)..] + ".rels";
            return Read(rel).Root?.Elements(p + "Relationship").ToArray() ?? [];
        }
        static string Target(string source, XElement link) => Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + source), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
    }

    internal static void CheckDateSystem(XDocument book, JsonElement intent, List<string> errors)
    {
        if (!intent.TryGetProperty("date1904", out var date1904)) { return; }
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var flag = (string?)book.Root?.Element(s + "workbookPr")?.Attribute("date1904") ?? "false";
        if (flag is not ("true" or "false" or "1" or "0")) { errors.Add("Validation date-system flag is invalid."); }
        if ((flag is "true" or "1") != date1904.GetBoolean()) { errors.Add("Validation date system differs."); }
    }

    internal readonly record struct Rectangle(int Left, int Top, int Right, int Bottom)
    {
        public long Size => (Right - Left + 1L) * (Bottom - Top + 1L);
        public long Intersection(Rectangle other) => Math.Max(0, Math.Min(Right, other.Right) - Math.Max(Left, other.Left) + 1L)
            * Math.Max(0, Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top) + 1L);
        public static bool TryParse(string reference, out Rectangle result)
        {
            result = default; var parts = reference.Split(':');
            if (parts.Length is < 1 or > 2 || !Cell(parts[0], out var left, out var top) || !Cell(parts[^1], out var right, out var bottom) || left > right || top > bottom) { return false; }
            result = new(left, top, right, bottom); return true;
        }
        private static bool Cell(string source, out int column, out int row)
        {
            column = 0; row = 0; var position = 0; var value = source.Replace("$", "", StringComparison.Ordinal).AsSpan();
            while (position < value.Length && value[position] is >= 'A' and <= 'Z')
            { column = column * 26 + value[position++] - 'A' + 1; if (column > 16384) { return false; } }
            return column > 0 && int.TryParse(value[position..], NumberStyles.None, CultureInfo.InvariantCulture, out row) && row is >= 1 and <= 1048576;
        }
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class RelativeNameExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
        => Check(path, intent, new HashSet<(string Name, int? Scope)>(), new HashSet<string>());

    internal static IReadOnlyList<string> Check(string path, JsonElement intent, IReadOnlySet<(string Name, int? Scope)> auxiliaryNames,
        IReadOnlySet<string> auxiliarySheets)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
        var profile = intent.GetProperty("namedReferences");
        var roots = Links("").Where(l => (string?)l.Attribute("Type") == r.NamespaceName + "/officeDocument" && l.Attribute("TargetMode") is null).ToArray();
        Require(roots.Length == 1, "Relative-name workbook root differs."); if (roots.Length != 1) { return errors; }
        var bookPart = Target("", roots[0]); var book = Read(bookPart); var links = Links(bookPart); var sheets = book.Root?.Element(s + "sheets")?.Elements(s + "sheet").ToArray() ?? [];
        var sheetSpecs = profile.GetProperty("sheets").EnumerateArray().ToArray(); var nameSpecs = profile.GetProperty("names").EnumerateArray().ToArray();
        var authoredSheets = sheets.Take(sheetSpecs.Length).ToArray();
        Require(authoredSheets.Select(Name).SequenceEqual(sheetSpecs.Select(n => n.GetProperty("name").GetString()))
            && sheets.Length == sheetSpecs.Length + auxiliarySheets.Count
            && sheets.Skip(sheetSpecs.Length).Select(Name).ToHashSet().SetEquals(auxiliarySheets), "Original name-fixture sheets/order differ.");
        var names = book.Root?.Element(s + "definedNames")?.Elements(s + "definedName").ToArray() ?? [];
        var claimed = new HashSet<XElement>();
        foreach (var spec in sheetSpecs)
        {
            var selected = sheets.Where(n => Name(n) == spec.GetProperty("name").GetString()).ToArray();
            if (selected.Length != 1) { Require(false, "An original relative-name sheet is missing/duplicated."); continue; }
            Require((string?)selected[0].Attribute("state") is null or "visible", "Original name-fixture sheet visibility differs.");
            var relations = links.Where(l => (string?)l.Attribute("Id") == (string?)selected[0].Attribute(r + "id") && (string?)l.Attribute("Type") == r.NamespaceName + "/worksheet" && l.Attribute("TargetMode") is null).ToArray();
            if (relations.Length != 1) { Require(false, "Relative-name live worksheet relationship differs."); continue; }
            // Name/binding intents can keep stored cell content in a separate intent.
            if (spec.TryGetProperty("cells", out var cells)) { CheckCells(Read(Target(bookPart, relations[0])), cells); }
        }
        foreach (var spec in nameSpecs)
        {
            var identity = spec.GetProperty("name").GetString() ?? ""; var specScope = SpecScope(spec); var actual = Select(identity, specScope); var expanded = false;
            // Caller-sheet globals may use local copies, with or without a global
            // fallback. Resolve each caller's selected definition and check every copy.
            if (specScope is null && spec.GetProperty("kind").GetString() == "reference" && spec.GetProperty("sheetMode").GetString() == "caller")
            {
                expanded = true; var copies = new List<XElement>(actual); Require(actual.Length <= 1, "A caller-sheet global is ambiguous.");
                for (var i = 0; i < authoredSheets.Length; i++)
                {
                    var local = Select(identity, i); Require(local.Length <= 1 && (local.Length == 1 || actual.Length == 1), "A caller-sheet name lacks an unambiguous definition."); copies.AddRange(local);
                }
                actual = copies.ToArray();
            }
            else { Require(actual.Length == 1, "A source named-expression identity/scope differs."); }
            foreach (var definition in actual)
            {
                Require(claimed.Add(definition), "A native name ambiguously represents multiple source definitions.");
                Require((string?)definition.Attribute("hidden") is null or "0" or "false", "A source name became hidden.");
                Require((string?)definition.Attribute("function") is null or "0" or "false", "A source name acquired function behavior.");
                Require((string?)definition.Attribute("vbProcedure") is null or "0" or "false", "A source name acquired macro behavior.");
            }
            if (actual.Length == 0 || !expanded && actual.Length != 1) { continue; }
            foreach (var caller in authoredSheets.Select(Name))
            {
                var selected = expanded ? Select(identity, Array.FindIndex(sheets, n => Name(n) == caller)) : actual;
                if (expanded && selected.Length == 0) { selected = Select(identity, null); }
                if (selected.Length != 1) { continue; }
                foreach (var address in profile.GetProperty("cases").EnumerateArray().Select(n => n.GetString() ?? ""))
                {
                    if (!Address(address, out var row, out var column)) { throw new InvalidDataException("Invalid authored name-use coordinate."); }
                    var active = new HashSet<XElement>(); var scope = Scope(selected[0]); var evaluationSheet = scope is { } index && index >= 0 && index < sheets.Length ? Name(sheets[index]) : caller;
                    var value = Evaluate(selected[0], evaluationSheet, row, column, active);
                    var expected = Expected(spec, caller, row, column, []);
                    Require(Equal(value, expected), "Named-reference meaning differs: " + spec.GetProperty("name").GetString() + " at " + caller + "!" + address + ".");
                }
            }
        }
        Require(names.All(n => claimed.Contains(n) || auxiliaryNames.Contains((Name(n), Scope(n)))), "Unexpected native named-expression identities/scopes.");
        var calc = book.Root?.Element(s + "calcPr");
        if (auxiliarySheets.Count == 0 && profile.TryGetProperty("calculateOnLoad", out var calculate) && !calculate.GetBoolean())
        { Require(calc is null, "A name-only workbook acquired calculation overrides."); }
        else { Require((string?)calc?.Attribute("calcMode") == "auto" && (string?)calc?.Attribute("fullCalcOnLoad") is "1" or "true", "Named workbook recalculation intent differs."); }
        return errors;

        NameValue Evaluate(XElement definition, string caller, int row, int column, HashSet<XElement> active)
        {
            if (!active.Add(definition)) { return NameValue.Failure("#NAME?"); }
            try
            {
                return new NamedReferenceFormula(ContentExpectations.DecodeXstring(definition.Value), caller, row, column, true, new(1, 1), (identifier, qualifier) =>
                {
                    var id = Array.FindIndex(sheets, n => string.Equals(Name(n), qualifier ?? caller, StringComparison.OrdinalIgnoreCase));
                    var local = Select(identifier, id >= 0 ? id : null); var found = local.Length == 0 ? Select(identifier, null) : local;
                    if (found.Length != 1) { Require(found.Length == 0, "A target alias has ambiguous scope."); return NameValue.Failure("#NAME?"); }
                    return Evaluate(found[0], caller, row, column, active);
                }, errors).Read();
            }
            finally { active.Remove(definition); }
        }

        NameValue Expected(JsonElement spec, string caller, int row, int column, HashSet<string> active)
        {
            var identity = (spec.TryGetProperty("scopeSheet", out var sc) ? sc.GetString() : "") + "!" + spec.GetProperty("name").GetString();
            if (!active.Add(identity)) { throw new InvalidDataException("Cyclic authored name intent."); }
            try
            {
                switch (spec.GetProperty("kind").GetString())
                {
                    case "number": return NameValue.Numeric(spec.GetProperty("value").GetInt64());
                    case "alias":
                        var target = spec.GetProperty("alias").GetString(); var match = nameSpecs.Where(n => n.GetProperty("name").GetString() == target && !n.TryGetProperty("scopeSheet", out _)).ToArray();
                        if (match.Length != 1) { throw new InvalidDataException("Invalid authored alias intent."); }
                        return Expected(match[0], caller, row, column, active);
                    case "reference":
                        var targetSheet = spec.GetProperty("sheetMode").GetString() == "fixed" ? spec.GetProperty("targetSheet").GetString() ?? "" : spec.TryGetProperty("scopeSheet", out var scope) ? scope.GetString() ?? "" : caller;
                        var top = Coordinate(spec.GetProperty("firstRow"), row); var bottom = Coordinate(spec.GetProperty("lastRow"), row);
                        var left = Coordinate(spec.GetProperty("firstColumn"), column); var right = Coordinate(spec.GetProperty("lastColumn"), column);
                        if (top is < 1 or > 1048576 || bottom is < 1 or > 1048576 || left is < 1 or > 16384 || right is < 1 or > 16384) { return NameValue.Failure("#REF!"); }
                        return NameValue.Reference(new(targetSheet, (int)Math.Min(top, bottom), (int)Math.Min(left, right), (int)Math.Max(top, bottom), (int)Math.Max(left, right)));
                    default: throw new InvalidDataException("Unknown authored named-reference kind.");
                }
            }
            finally { active.Remove(identity); }
        }

        void CheckCells(XDocument doc, JsonElement expected)
        {
            var cells = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var row in doc.Root?.Element(s + "sheetData")?.Elements(s + "row") ?? [])
            {
                foreach (var c in row.Elements(s + "c"))
                {
                    var address = (string?)c.Attribute("r") ?? "";
                    Require(Address(address, out var number, out _) && uint.TryParse((string?)row.Attribute("r"), out var rowNumber) && number == rowNumber, "Cell/row coordinates differ.");
                    Require(cells.TryAdd(address, c), "Duplicate original cell coordinate.");
                    Require(!Meaningful(c) || expected.TryGetProperty(address, out _), "Unexpected original name-fixture cell content.");
                }
            }
            foreach (var property in expected.EnumerateObject())
            {
                cells.TryGetValue(property.Name, out var cell); var wanted = property.Value; var type = (string?)cell?.Attribute("t");
                switch (wanted.GetProperty("type").GetString())
                {
                    case "blank": Require(cell is null || !Meaningful(cell), "Original blank became content."); break;
                    case "string": Require(cell is not null && Text(cell) == wanted.GetProperty("value").GetString(), "Original string/empty value differs."); break;
                    case "number": Require(cell is not null && type is null or "n" && NumericLiterals.Canonical(cell.Element(s + "v")?.Value ?? "", true) is { } value && value == NumericLiterals.Canonical(wanted.GetProperty("value").GetString() ?? "", true), "Original number/formula cache differs."); break;
                    default: throw new InvalidDataException("Unknown authored cell type.");
                }
                var formula = wanted.TryGetProperty("formula", out var expression) ? expression.GetString() : null;
                var actualFormula = cell?.Element(s + "f") is { } f ? ContentExpectations.DecodeXstring(f.Value) : null;
                Require(SameFormula(actualFormula, formula), "Original formula presence/identity differs.");
            }
        }

        string Text(XElement cell)
        {
            var kind = (string?)cell.Attribute("t"); XElement? value = null;
            if (kind == "inlineStr") { value = cell.Element(s + "is"); }
            else if (kind == "str") { return ContentExpectations.DecodeXstring(cell.Element(s + "v")?.Value ?? ""); }
            else if (kind == "s")
            {
                var shared = links.Where(l => (string?)l.Attribute("Type") == r.NamespaceName + "/sharedStrings" && l.Attribute("TargetMode") is null).ToArray();
                Require(shared.Length == 1, "Live shared-string table differs.");
                if (shared.Length == 1 && int.TryParse(cell.Element(s + "v")?.Value, out var index)) { value = Read(Target(bookPart, shared[0])).Root?.Elements(s + "si").ElementAtOrDefault(index); }
            }
            Require(value is not null, "An original string acquired a different type or missing value.");
            return string.Concat(value?.Descendants(s + "t").Select(n => ContentExpectations.DecodeXstring(n.Value)) ?? []);
        }
        int? SpecScope(JsonElement spec)
        {
            if (!spec.TryGetProperty("scopeSheet", out var target)) { return null; }
            var id = Array.FindIndex(sheets, n => Name(n) == target.GetString()); Require(id >= 0, "Authored scope sheet is missing."); return id;
        }
        XElement[] Select(string name, int? scope) => names.Where(n => string.Equals(Name(n), name, StringComparison.OrdinalIgnoreCase) && Scope(n) == scope).ToArray();
        int? Scope(XElement n)
        {
            var raw = (string?)n.Attribute("localSheetId"); if (raw is null) { return null; }
            var valid = uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id < sheets.Length;
            Require(valid, "A native name has an invalid sheet scope."); return valid ? (int)id : -1;
        }
        string Name(XElement n) => ContentExpectations.DecodeXstring((string?)n.Attribute("name") ?? "");
        XElement[] Links(string part)
        {
            var i = part.LastIndexOf('/'); var location = part.Length == 0 ? "_rels/.rels" : part[..(i + 1)] + "_rels/" + part[(i + 1)..] + ".rels";
            return Read(location).Root?.Elements(p + "Relationship").ToArray() ?? [];
        }
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing live named-reference package part.")).Open(); return XDocument.Load(stream); }
        static string Target(string part, XElement link) => Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + part), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
        static bool Meaningful(XElement cell) => cell.Elements().Any() || (string?)cell.Attribute("t") is "inlineStr" or "str" or "s";
        static long Coordinate(JsonElement axis, int current) => axis.TryGetProperty("fixed", out var absolute) ? absolute.GetInt64() : current + axis.GetProperty("offset").GetInt64();
        static bool Equal(NameValue a, NameValue b) => a.Number == b.Number && a.Boolean == b.Boolean && a.Error == b.Error && (a.Area is { } aa && b.Area is { } bb
            ? aa.Top == bb.Top && aa.Bottom == bb.Bottom && aa.Left == bb.Left && aa.Right == bb.Right && string.Equals(aa.Sheet, bb.Sheet, StringComparison.OrdinalIgnoreCase) : a.Area == b.Area);
        static bool Address(string value, out int row, out int column)
        {
            row = 0; column = 0; var at = 0;
            while (at < value.Length && value[at] is >= 'A' and <= 'Z') { if (column > 16384) { return false; } column = column * 26 + value[at++] - 'A' + 1; }
            return at > 0 && column <= 16384 && int.TryParse(value.AsSpan(at), NumberStyles.None, CultureInfo.InvariantCulture, out row) && row is > 0 and <= 1048576;
        }
        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
    }

    private static bool SameFormula(string? actual, string? expected)
    {
        if (actual is null || expected is null) { return actual == expected; }
        if (actual.Length != expected.Length) { return false; }
        var literal = false;
        for (var i = 0; i < actual.Length; i++)
        {
            if (literal ? actual[i] != expected[i] : char.ToUpperInvariant(actual[i]) != char.ToUpperInvariant(expected[i])) { return false; }
            if (actual[i] == '"') { literal = !literal; }
        }
        return true;
    }
}

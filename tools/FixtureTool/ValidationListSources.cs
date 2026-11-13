using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Rectangle = Lokad.OdsOox.FixtureTool.ValidationExpectations.Rectangle;

namespace Lokad.OdsOox.FixtureTool;

// Complete, fixture-specific original-data checks accompany the added native list sources.
// Auxiliary sheets/names are accepted only after resolving their live validation bindings.
internal sealed class ValidationListSources(ZipArchive zip, string bookPart, XDocument book,
    XElement[] links, JsonElement intent, List<string> errors)
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private readonly Dictionary<string, XDocument> documents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Rectangle>> sourceAreas = new(StringComparer.Ordinal);
    private readonly HashSet<XElement> usedNames = [];
    private readonly HashSet<XElement> usedSheets = [];
    private HashSet<string>? originalParts;
    private XElement[]? sharedStrings;

    public void CheckOriginalSheet(XDocument sheet, JsonElement spec, int sheetIndex)
    {
        var cells = Cells(sheet); var expected = spec.GetProperty("cells");
        foreach (var (address, cell) in cells)
        { Require(!Meaningful(cell) || expected.TryGetProperty(address, out _), "Unexpected original-sheet cell content."); }
        foreach (var property in expected.EnumerateObject())
        {
            cells.TryGetValue(property.Name, out var cell); var wanted = property.Value;
            var type = (string?)cell?.Attribute("t"); var value = cell?.Element(S + "v")?.Value ?? "";
            switch (wanted.GetProperty("type").GetString())
            {
                case "blank": Require(cell is null || !Meaningful(cell), "Original blank became content."); break;
                case "string": Require(cell is not null && Text(cell) == wanted.GetProperty("value").GetString(), "Original string/empty text differs."); break;
                case "number":
                    Require(cell is not null && type is null or "n" && NumericLiterals.Canonical(value, true) is { } number
                        && number == NumericLiterals.Canonical(wanted.GetProperty("value").GetString() ?? "", true), "Original number/cache differs."); break;
                default: throw new InvalidDataException("Unknown original validation-data cell type.");
            }
            var formula = wanted.TryGetProperty("formula", out var expression) ? expression.GetString() : null;
            var actualFormula = cell?.Element(S + "f")?.Value;
            Require(wanted.TryGetProperty("undefinedName", out _) ? string.Equals(actualFormula, formula, StringComparison.OrdinalIgnoreCase)
                : actualFormula == formula, "Original formula presence/expression differs.");
            if (wanted.TryGetProperty("undefinedName", out var missing))
            { Require(Names(missing.GetString() ?? "", sheetIndex).Length == 0, "A validation source captures an originally undefined name."); }
            if (wanted.TryGetProperty("undefinedSheet", out var missingSheet))
            { Require(!Sheets().Any(s => string.Equals(Name(s), missingSheet.GetString(), StringComparison.OrdinalIgnoreCase)), "A validation source captures an originally missing worksheet."); }
        }
    }

    public void CheckList(XElement rule, JsonElement wanted, int sheetIndex)
    {
        var flag = (string?)rule.Attribute("showDropDown") ?? "false";
        Require(flag is "true" or "false" or "1" or "0", "List dropdown flag is invalid.");
        Require((flag is "true" or "1") != wanted.GetProperty("showList").GetBoolean(), "List dropdown visibility differs.");
        var formulas = rule.Elements(S + "formula1").ToArray();
        // List validation uses formula1; formula2 has no role in this validation type.
        // https://learn.microsoft.com/en-us/office/vba/api/excel.validation.add
        Require(formulas.Length == 1, "List formula operands differ.");
        if (formulas.Length != 1) { return; }
        var expected = wanted.GetProperty("entries").EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
        var formula = ContentExpectations.DecodeXstring(formulas[0].Value).Trim(); string[] actual;
        if (formula.StartsWith('"'))
        {
            if (!Inline(formula, out actual)) { Require(false, "Inline list is not an unambiguous literal."); return; }
        }
        else
        {
            var definitions = Names(formula, sheetIndex);
            Require(definitions.Length == 1, "List source name/scope differs."); if (definitions.Length != 1) { return; }
            usedNames.Add(definitions[0]); var reference = ContentExpectations.DecodeXstring(definitions[0].Value).Trim(); var bang = reference.LastIndexOf('!');
            Require(bang > 0, "List source is not a qualified range."); if (bang <= 0) { return; }
            var name = reference[..bang].Trim('\'').Replace("''", "'", StringComparison.Ordinal);
            var sheet = Sheets().Where(s => string.Equals(Name(s), name, StringComparison.OrdinalIgnoreCase)).ToArray();
            Require(sheet.Length == 1 && !OriginalNames().Contains(name, StringComparer.OrdinalIgnoreCase), "Literal-list source is not independent auxiliary data.");
            if (sheet.Length != 1) { return; }
            Require(Hidden(sheet[0]), "List source sheet is visible.");
            usedSheets.Add(sheet[0]);
            var tokens = reference[(bang + 1)..].Split(':');
            Require(tokens.Length is 1 or 2 && tokens.All(Absolute), "Literal-list source range is relative or malformed.");
            var area = default(Rectangle);
            var validRange = tokens.Length is 1 or 2 && tokens.All(Absolute)
                && Rectangle.TryParse(reference[(bang + 1)..].ToUpperInvariant(), out area);
            Require(validRange, "Literal-list source exceeds native coordinates or has invalid range syntax."); if (!validRange) { return; }
            Require(area.Left == area.Right || area.Top == area.Bottom, "List source has more than one row and column.");
            Require(area.Size == expected.Length, "List entry count/duplicates differ.");
            if (area.Size != expected.Length || area.Left != area.Right && area.Top != area.Bottom) { return; }
            var part = SheetPart(sheet[0]); if (part is null) { return; }
            originalParts ??= Sheets().Where(s => OriginalNames().Contains(Name(s), StringComparer.Ordinal))
                .Select(SheetPart).OfType<string>().ToHashSet(StringComparer.Ordinal);
            Require(!originalParts.Contains(part), "Literal-list data aliases an original worksheet part.");
            if (!sourceAreas.TryGetValue(part, out var areas)) { areas = []; sourceAreas.Add(part, areas); } areas.Add(area);
            var cells = Cells(Read(part)); var values = new List<string>();
            for (var row = area.Top; row <= area.Bottom; row++)
            {
                for (var column = area.Left; column <= area.Right; column++)
                {
                    if (!cells.TryGetValue(Address(column, row), out var cell)) { Require(false, "A list source item is missing."); values.Add(""); continue; }
                    Require(cell.Element(S + "f") is null, "A literal list acquired a dependency formula."); values.Add(Text(cell));
                }
            }
            actual = values.ToArray();
        }
        Require(actual.SequenceEqual(expected, StringComparer.Ordinal), "Literal-list entries/order/duplicates differ.");
    }

    public void Complete()
    {
        var originals = OriginalNames(); var sheets = Sheets();
        Require(sheets.Where(s => originals.Contains(Name(s), StringComparer.Ordinal)).Select(Name)
            .SequenceEqual(originals), "Original sheet identity/order differs.");
        foreach (var sheet in sheets.Where(s => !originals.Contains(Name(s), StringComparer.Ordinal)))
        {
            Require(Hidden(sheet), "Unexpected visible worksheet."); Require(usedSheets.Contains(sheet), "An auxiliary sheet identity has no checked list source.");
            var part = SheetPart(sheet); if (part is null) { continue; }
            if (!sourceAreas.TryGetValue(part, out var areas)) { Require(false, "An auxiliary sheet has no checked list source."); continue; }
            var document = Read(part); Require(!document.Descendants(S + "dataValidation").Any(), "Auxiliary list data has unexpected validation.");
            foreach (var (address, cell) in Cells(document))
            {
                if (!Meaningful(cell)) { continue; }
                Require(Rectangle.TryParse(address, out var point) && areas.Any(a => a.Intersection(point) == 1), "Unexpected auxiliary cell content.");
                Require(cell.Element(S + "f") is null, "Auxiliary source contains a formula.");
            }
        }
        foreach (var wanted in intent.GetProperty("sourceNames").EnumerateArray())
        {
            int? index = null;
            if (wanted.TryGetProperty("sheet", out var scope))
            {
                var matches = sheets.Select((s, i) => (Sheet: s, Index: i)).Where(s => Name(s.Sheet) == scope.GetString()).ToArray();
                Require(matches.Length == 1, "Original name sheet scope differs."); if (matches.Length != 1) { continue; } index = matches[0].Index;
            }
            var matchesName = book.Descendants(S + "definedName").Where(n => Name(n) == wanted.GetProperty("name").GetString()
                && Scope(n, index)).ToArray();
            Require(matchesName.Length == 1, "Original defined-name identity/scope differs."); if (matchesName.Length != 1) { continue; }
            Require(NumericLiterals.Canonical(matchesName[0].Value, true) is { } value && value == NumericLiterals.Canonical(wanted.GetProperty("expression").GetString() ?? "", true), "Original defined-name value differs.");
            usedNames.Add(matchesName[0]);
        }
        Require(book.Descendants(S + "definedName").All(usedNames.Contains), "Unexpected or unchecked defined name.");
        if (intent.GetProperty("calculateOnLoad").GetBoolean())
        {
            var calculation = book.Root?.Element(S + "calcPr");
            Require((string?)calculation?.Attribute("calcMode") == "auto" && (string?)calculation?.Attribute("fullCalcOnLoad") is "true" or "1", "Original recalculation intent differs.");
        }
    }

    private XElement[] Names(string name, int sheet)
    {
        var candidates = book.Descendants(S + "definedName").Where(n => string.Equals(Name(n), name, StringComparison.OrdinalIgnoreCase)).ToArray();
        var local = candidates.Where(n => Scope(n, sheet)).ToArray();
        return local.Length != 0 ? local : candidates.Where(n => n.Attribute("localSheetId") is null).ToArray();
    }
    private static bool Scope(XElement name, int? sheet)
    {
        var value = (string?)name.Attribute("localSheetId");
        return sheet is null ? value is null : uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) && index == sheet.Value;
    }
    private string Text(XElement cell)
    {
        var type = (string?)cell.Attribute("t"); XElement? text = null;
        if (type == "inlineStr") { text = cell.Element(S + "is"); }
        else if (type == "str") { return ContentExpectations.DecodeXstring(cell.Element(S + "v")?.Value ?? ""); }
        else if (type == "s")
        {
            if (sharedStrings is null)
            {
                var tables = links.Where(l => (string?)l.Attribute("Type") == R.NamespaceName + "/sharedStrings" && (string?)l.Attribute("TargetMode") != "External").ToArray();
                Require(tables.Length == 1, "Live shared-string table differs."); sharedStrings = tables.Length == 1 ? Read(Target(tables[0])).Root?.Elements(S + "si").ToArray() ?? [] : [];
            }
            var valid = int.TryParse(cell.Element(S + "v")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index >= 0 && index < sharedStrings.Length;
            Require(valid, "Shared-string item differs."); if (valid) { text = sharedStrings[index]; }
        }
        else { Require(false, "A literal string acquired a non-string type."); }
        Require(text is not null, "A literal string item is missing.");
        return string.Concat(text?.Descendants(S + "t").Select(t => ContentExpectations.DecodeXstring(t.Value)) ?? []);
    }
    private Dictionary<string, XElement> Cells(XDocument document)
    {
        var cells = document.Root?.Element(S + "sheetData")?.Elements(S + "row").SelectMany(r => r.Elements(S + "c")).ToArray() ?? [];
        var groups = cells.GroupBy(c => (string?)c.Attribute("r") ?? "", StringComparer.Ordinal).ToArray();
        Require(groups.All(g => g.Key.Length != 0 && g.Count() == 1), "Cell coordinates are missing or duplicated."); return groups.ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
    }
    private string? SheetPart(XElement sheet)
    {
        var selected = links.Where(l => (string?)l.Attribute("Id") == (string?)sheet.Attribute(R + "id") && (string?)l.Attribute("Type") == R.NamespaceName + "/worksheet" && (string?)l.Attribute("TargetMode") != "External").ToArray();
        Require(selected.Length == 1, "List-source live worksheet relationship differs."); return selected.Length == 1 ? Target(selected[0]) : null;
    }
    private string Target(XElement link) => Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + bookPart), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
    private XDocument Read(string part)
    {
        if (!documents.TryGetValue(part, out var document)) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing literal-list part.")).Open(); document = XDocument.Load(stream); documents.Add(part, document); } return document;
    }
    private XElement[] Sheets() => book.Root?.Element(S + "sheets")?.Elements(S + "sheet").ToArray() ?? [];
    private string[] OriginalNames() => intent.GetProperty("validations").EnumerateArray().Select(s => s.GetProperty("sheet").GetString() ?? "").ToArray();
    private static bool Hidden(XElement sheet) => (string?)sheet.Attribute("state") is "hidden" or "veryHidden";
    private static string Name(XElement element) => ContentExpectations.DecodeXstring((string?)element.Attribute("name") ?? "");
    private static bool Meaningful(XElement cell) => cell.Element(S + "v") is not null || cell.Element(S + "f") is not null || cell.Element(S + "is") is not null || (string?)cell.Attribute("t") is "s" or "str" or "b" or "inlineStr";
    private void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
    private static bool Absolute(string value)
    {
        if (value.Length < 4 || value[0] != '$') { return false; }
        var dollar = value.IndexOf('$', 1); return value.StartsWith('$') && dollar > 1 && dollar + 1 < value.Length
            && value.AsSpan(1, dollar - 1).IndexOfAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz") < 0
            && value.AsSpan(dollar + 1).IndexOfAnyExceptInRange('0', '9') < 0;
    }
    private static string Address(int column, int row)
    {
        Span<char> letters = stackalloc char[3]; var at = letters.Length;
        while (column > 0) { letters[--at] = (char)('A' + (column - 1) % 26); column = (column - 1) / 26; }
        return new string(letters[at..]) + row.ToString(CultureInfo.InvariantCulture);
    }
    private static bool Inline(string formula, out string[] entries)
    {
        entries = []; if (formula.Length < 2 || formula[^1] != '"') { return false; }
        var raw = formula[1..^1];
        for (var i = 0; i < raw.Length; i++) { if (raw[i] != '"') { continue; } if (i + 1 == raw.Length || raw[++i] != '"') { return false; } }
        entries = raw.Replace("\"\"", "\"", StringComparison.Ordinal).Split(','); return true;
    }
}

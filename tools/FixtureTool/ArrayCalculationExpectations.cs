using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// A finite native-calculation oracle for authored grids, separate from saved caches.
// Declared data regions bound reference enumeration; operand edits test live dependencies.
public static class ArrayCalculationExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent, JsonElement calculations)
    {
        using var zip = ZipFile.OpenRead(path);
        var errors = new List<string>();
        var data = calculations.GetProperty("data").EnumerateArray().Select(Area).ToArray();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
        var root = Links("").Single(e => (string?)e.Attribute("Type") == r.NamespaceName + "/officeDocument" && e.Attribute("TargetMode") is null);
        var bookPart = Target("", root); var workbook = Read(bookPart); var relations = Links(bookPart);
        var epoch = (string?)workbook.Root?.Element(s + "workbookPr")?.Attribute("date1904") ?? "false";
        if (epoch is not ("false" or "true" or "0" or "1")) { errors.Add("The native calculation date system is invalid."); }
        var date1904 = epoch is "true" or "1";
        XNamespace compatibility = "http://schemas.microsoft.com/office/spreadsheetml/2024/workbookCompatibilityVersion";
        var textVersion = workbook.Root?.Element(s + "extLst")?.Elements(s + "ext")
            .SingleOrDefault(e => (string?)e.Attribute("uri") == "{D14903EA-33C4-47F7-8F05-3474C54BE107}")
            ?.Element(compatibility + "version");
        var unicodePositions = (string?)textVersion?.Attribute("setVersion") == "2";
        var resultSheet = intent.GetProperty("sheet").GetString() ?? "";
        var namedLookups = new Dictionary<string, NativeArrayFormula.Node>(StringComparer.OrdinalIgnoreCase);
        if (calculations.TryGetProperty("lookupNames", out var lookupNames))
        {
            foreach (var lookup in lookupNames.EnumerateArray())
            {
                var name = lookup.GetString() ?? "";
                var definition = workbook.Descendants(s + "definedName").SingleOrDefault(element => element.Attribute("localSheetId") is null
                    && string.Equals((string?)element.Attribute("name"), name, StringComparison.OrdinalIgnoreCase));
                if (definition is null) { errors.Add("A named lookup source is missing: " + name + "."); continue; }
                try { namedLookups.Add(name, new NativeArrayFormula(definition.Value, resultSheet, date1904, unicodePositions).ParseLookup()); }
                catch (FormatException error) { errors.Add("The named lookup source is invalid: " + error.Message); }
            }
        }
        var sheets = new Dictionary<string, Dictionary<(int Row, int Column), XElement>>(StringComparer.OrdinalIgnoreCase);
        var sheetNumbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in workbook.Descendants(s + "sheet"))
        {
            var relation = relations.Single(e => (string?)e.Attribute("Id") == (string?)sheet.Attribute(r + "id")
                && (string?)e.Attribute("Type") == r.NamespaceName + "/worksheet" && e.Attribute("TargetMode") is null);
            var cells = new Dictionary<(int Row, int Column), XElement>();
            var rowNumber = 0;
            foreach (var row in Read(Target(bookPart, relation)).Descendants(s + "row"))
            {
                rowNumber = (int?)row.Attribute("r") ?? rowNumber + 1;
                var column = 0;
                foreach (var cell in row.Elements(s + "c"))
                {
                    var position = (string?)cell.Attribute("r") is { } address ? Position(address) : (rowNumber, column + 1);
                    column = position.Item2;
                    cells.Add(position, cell);
                }
            }
            var name = (string?)sheet.Attribute("name") ?? "";
            sheetNumbers.Add(name, sheets.Count + 1);
            sheets.Add(name, cells);
        }
        foreach (var result in calculations.GetProperty("cases").EnumerateArray())
        {
            var address = result.GetProperty("cell").GetString() ?? "";
            var position = Position(address);
            if (!sheets[resultSheet].TryGetValue(position, out var cell) || cell.Element(s + "f") is not { } formula)
            { errors.Add(address + ": live calculation is missing."); continue; }
            try
            {
                if (calculations.TryGetProperty("array", out var array) && array.GetBoolean()
                    && ((string?)formula.Attribute("t") != "array" || (string?)formula.Attribute("ref") != address))
                { errors.Add(address + ": single-cell array calculation binding differs."); }
                var reader = new NativeArrayFormula(ContentExpectations.DecodeXstring(formula.Value), resultSheet, date1904, unicodePositions, namedLookups);
                var expression = reader.Parse();
                if (reader.References.Any(a => !data.Any(d => Covers(d, a))))
                { errors.Add(address + ": calculation references data outside authored regions."); continue; }
                if (!ReferencesMatch(reader, result.GetProperty("ranges")))
                { errors.Add(address + ": live operand ranges differ."); continue; }
                AssertValue(reader.Calculate(expression, (area, row, column) => Value(area.Sheet, area.Top + row, area.Left + column),
                    ContainsFormula, (position, sheetNumbers)),
                    result, address);
                if (!result.TryGetProperty("probes", out var probes)) { continue; }
                foreach (var probe in probes.EnumerateArray())
                {
                    var changes = probe.GetProperty("changes").EnumerateArray().ToDictionary(change =>
                        (Sheet: (change.GetProperty("sheet").GetString() ?? "").ToUpperInvariant(), Cell: Position(change.GetProperty("cell").GetString() ?? "")),
                        change => (Value: Scalar(change), HasFormula: change.TryGetProperty("hasFormula", out var formulaFlag) && formulaFlag.GetBoolean()));
                    AssertValue(reader.Calculate(expression, (area, row, column) => changes.TryGetValue((area.Sheet.ToUpperInvariant(), (area.Top + row, area.Left + column)), out var changed)
                            ? changed.Value : Value(area.Sheet, area.Top + row, area.Left + column),
                        area => changes.TryGetValue((area.Sheet.ToUpperInvariant(), (area.Top, area.Left)), out var changed)
                            ? changed.HasFormula : ContainsFormula(area), (position, sheetNumbers)), probe, address + " operand-edit probe");
                }
            }
            catch (Exception error) when (error is FormatException or OverflowException)
            { errors.Add(address + ": calculation is outside the independent native grammar: " + error.Message); }
        }
        return errors;

        bool ContainsFormula(NativeArrayFormula.Area area) => sheets.TryGetValue(area.Sheet, out var sheet)
            && sheet.TryGetValue((area.Top, area.Left), out var value) && value.Element(s + "f") is not null;

        FormulaScalar Value(string sheet, int row, int column)
        {
            if (!sheets.TryGetValue(sheet, out var values)) { return FormulaScalar.Failure("#REF!"); }
            if (!values.TryGetValue((row, column), out var value)) { return default; }
            var text = value.Element(s + "v")?.Value;
            if (text is null && value.Element(s + "f") is { } function)
            { return FormulaScalar.Failure(function.Value.Trim().Equals("NA()", StringComparison.OrdinalIgnoreCase) ? "#N/A" : "#CACHE!"); }
            return (string?)value.Attribute("t") switch
            {
                "inlineStr" => FormulaScalar.String(ContentExpectations.DecodeXstring(string.Concat(value.Descendants(s + "t").Select(t => t.Value)))),
                "str" => FormulaScalar.String(ContentExpectations.DecodeXstring(text ?? "")),
                "b" => FormulaScalar.Boolean(text == "1"),
                "e" => FormulaScalar.Failure(text ?? "#VALUE!"),
                null or "n" => text is null ? default : FormulaScalar.Numeric(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
                _ => throw new FormatException("Unexpected operand storage type.")
            };
        }

        void AssertValue(FormulaScalar actual, JsonElement expected, string address)
        {
            var value = Scalar(expected);
            if (actual.Number is { } number && value.Number is { } wanted && calculations.TryGetProperty("maxUlps", out var tolerance))
            {
                var ulps = tolerance.GetInt32(); if (ulps is < 0 or > 4) { throw new FormatException("The authored numeric tolerance exceeds four ULPs."); }
                var lower = wanted; var upper = wanted;
                for (var index = 0; index < ulps; index++) { lower = Math.BitDecrement(lower); upper = Math.BitIncrement(upper); }
                if (number >= lower && number <= upper) { return; }
            }
            if (actual != value) { errors.Add(address + ": recalculated value differs from independent source intent."); }
        }
        XDocument Read(string part)
        { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing calculation part: " + part)).Open(); return XDocument.Load(stream); }
        XElement[] Links(string part)
        {
            var slash = part.LastIndexOf('/');
            return Read(part.Length == 0 ? "_rels/.rels" : part[..(slash + 1)] + "_rels/" + part[(slash + 1)..] + ".rels").Root?.Elements(p + "Relationship").ToArray() ?? [];
        }
        static string Target(string part, XElement link)
            => Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + part), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
    }

    internal static bool ReferencesMatch(NativeArrayFormula reader, JsonElement ranges)
        => ranges.EnumerateArray().Select(Area).Select(Normalize).ToHashSet()
            .SetEquals(reader.References.Select(Normalize));

    internal static FormulaScalar Scalar(JsonElement value)
    {
        var text = value.TryGetProperty("value", out var item) ? item.GetString() ?? "" : "";
        return value.GetProperty("type").GetString() switch
        {
            "number" => FormulaScalar.Numeric(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
            "string" => FormulaScalar.String(text),
            "boolean" => FormulaScalar.Boolean(bool.Parse(text)),
            "error" => FormulaScalar.Failure(text),
            "blank" => default,
            _ => throw new FormatException("Unknown calculation intent type.")
        };
    }

    private static NativeArrayFormula.Area Area(JsonElement value)
    {
        var bounds = value.GetProperty("bounds").EnumerateArray().Select(n => n.GetInt32()).ToArray();
        if (bounds.Length != 4 || bounds[0] < 1 || bounds[1] < 1 || bounds[2] < bounds[0] || bounds[3] < bounds[1]) { throw new FormatException(); }
        return new(value.GetProperty("sheet").GetString() ?? "", bounds[0], bounds[1], bounds[2], bounds[3]);
    }
    private static NativeArrayFormula.Area Normalize(NativeArrayFormula.Area value) => value with { Sheet = value.Sheet.ToUpperInvariant() };
    private static bool Covers(NativeArrayFormula.Area outer, NativeArrayFormula.Area inner)
        => outer.Sheet.Equals(inner.Sheet, StringComparison.OrdinalIgnoreCase) && outer.Top <= inner.Top && outer.Left <= inner.Left && outer.Bottom >= inner.Bottom && outer.Right >= inner.Right;
    private static (int Row, int Column) Position(string value)
    {
        var position = 0; var column = 0;
        while (position < value.Length && char.IsAsciiLetter(value[position])) { column = checked(column * 26 + char.ToUpperInvariant(value[position++]) - 'A' + 1); }
        return (int.Parse(value.AsSpan(position), CultureInfo.InvariantCulture), column);
    }
}

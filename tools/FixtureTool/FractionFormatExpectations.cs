using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Decode the live native picture independently of the ODF style compiler.
public static class FractionFormatExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var stylePart = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (stylePart is null) { return errors; }
        var selected = Read(main).Descendants(s + "sheet").Where(n => (string?)n.Attribute("name") == intent.GetProperty("sheet").GetString()).ToArray();
        if (selected.Length != 1 || (string?)selected[0].Attribute(r + "id") is not { } id) { errors.Add("The fraction worksheet is missing or ambiguous."); return errors; }
        var sheetPart = DocumentPackage.RelatedPart(zip, main, "worksheet", id, errors, true);
        if (sheetPart is null) { return errors; }
        var sheet = Read(sheetPart); var styles = Read(stylePart);
        var formats = styles.Root?.Element(s + "cellXfs")?.Elements(s + "xf").ToArray() ?? [];
        var parents = styles.Root?.Element(s + "cellStyleXfs")?.Elements(s + "xf").ToArray() ?? [];
        foreach (var item in intent.GetProperty("fractionFormats").EnumerateObject())
        {
            var cells = sheet.Descendants(s + "c").Where(n => (string?)n.Attribute("r") == item.Name).ToArray();
            if (cells.Length != 1 || Index(cells[0], "s") is not { } index || index >= formats.Length)
            { errors.Add(item.Name + ": the fraction cell or format binding is invalid."); continue; }
            var format = formats[index];
            if ((string?)format.Attribute("applyNumberFormat") is "0" or "false")
            {
                if (Index(format, "xfId") is not { } parent || parent >= parents.Length) { errors.Add(item.Name + ": the parent format binding is invalid."); continue; }
                format = parents[parent];
            }
            var formatId = (string?)format.Attribute("numFmtId") ?? "0";
            var definitions = styles.Descendants(s + "numFmt").Where(n => (string?)n.Attribute("numFmtId") == formatId).ToArray();
            var code = definitions.Length == 1 ? (string?)definitions[0].Attribute("formatCode") : formatId switch { "12" => "# ?/?", "13" => "# ??/??", _ => null };
            if (!TryRead(code, out var picture)) { errors.Add(item.Name + ": the live format is not a qualified fraction picture."); continue; }
            var expected = item.Value;
            if (picture.IntegerDigits != (expected.GetProperty("integerDigits").ValueKind == JsonValueKind.Null ? null : expected.GetProperty("integerDigits").GetInt32())
                || picture.Grouping != expected.GetProperty("grouping").GetBoolean() || picture.NumeratorDigits != expected.GetProperty("numeratorDigits").GetInt32()
                || (expected.TryGetProperty("denominator", out var fixedValue) ? picture.Denominator != fixedValue.GetInt32()
                    : picture.Denominator is not null || picture.Maximum != expected.GetProperty("maximumDenominator").GetString() || picture.DenominatorDigits != expected.GetProperty("denominatorDigits").GetInt32()))
            { errors.Add(item.Name + ": fraction type, denominator, padding or grouping differs."); }
        }
        return errors;
        XDocument Read(string name) { using var input = (zip.GetEntry(name) ?? throw new InvalidDataException()).Open(); return XDocument.Load(input); }
        static int? Index(XElement node, string name) => int.TryParse((string?)node.Attribute(name) ?? "0", NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : null;
    }

    private readonly record struct Picture(int? IntegerDigits, bool Grouping, int NumeratorDigits, int DenominatorDigits, string? Maximum, int? Denominator);
    private static bool TryRead(string? source, out Picture picture)
    {
        picture = default;
        if (source is null) { return false; }
        if (source.StartsWith("[$-409]", StringComparison.OrdinalIgnoreCase)) { source = source[7..]; }
        var code = new StringBuilder(); var quote = false;
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            if (c == '"') { quote = !quote; continue; }
            if (c == '\\' && !quote) { if (++i == source.Length || source[i] != ' ') { return false; } c = ' '; }
            if (quote && c != ' ' || c is not ('0' or '#' or '?' or ',' or '/' or ' ') && !char.IsAsciiDigit(c)) { return false; }
            code.Append(c);
        }
        if (quote) { return false; }
        var text = code.ToString(); var slash = text.IndexOf('/');
        if (slash < 1 || slash != text.LastIndexOf('/')) { return false; }
        var first = text[..slash]; var denominator = text[(slash + 1)..]; var space = first.IndexOf(' '); int? integers = null; var grouping = false;
        if (space >= 0)
        {
            var whole = first.AsSpan(0, space);
            if (whole.IsEmpty || whole.IndexOfAnyExcept('0', '#', ',') >= 0 || whole[^1] == ',' || whole.IndexOf(",,".AsSpan()) >= 0) { return false; }
            integers = whole.Count('0'); grouping = whole.Contains(','); first = first[(space + 1)..];
        }
        if (first.Length == 0 || first.AsSpan().IndexOfAnyExcept('#', '?') >= 0 || first.Contains("?#", StringComparison.Ordinal) || denominator.Length == 0) { return false; }
        var numerator = first.Count(c => c == '?');
        if (denominator[0] is >= '1' and <= '9' && denominator.All(char.IsAsciiDigit))
        {
            if (!int.TryParse(denominator, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value > 32768) { return false; }
            picture = new(integers, grouping, numerator, 0, null, value); return true;
        }
        if (denominator.Length > 30 || denominator.AsSpan().IndexOfAnyExcept('#', '?') >= 0 || denominator.Contains("?#", StringComparison.Ordinal)) { return false; }
        picture = new(integers, grouping, numerator, denominator.Count(c => c == '?'), new string('9', denominator.Length), null); return true;
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Decode the live native picture independently of the ODF style compiler.
public static class NumberFormatExpectations
{
    public static IReadOnlyList<string> Fractions(string path, JsonElement intent)
        => Check(path, intent, "fractionFormats", (code, expected) =>
        {
            if (!TryRead(code, out var picture)) { return false; }
            return picture.IntegerDigits == (expected.GetProperty("integerDigits").ValueKind == JsonValueKind.Null ? null : expected.GetProperty("integerDigits").GetInt32())
                && picture.Grouping == expected.GetProperty("grouping").GetBoolean() && picture.NumeratorDigits == expected.GetProperty("numeratorDigits").GetInt32()
                && (expected.TryGetProperty("denominator", out var fixedValue) ? picture.Denominator == fixedValue.GetInt32()
                    : picture.Denominator is null && picture.Maximum == expected.GetProperty("maximumDenominator").GetString() && picture.DenominatorDigits == expected.GetProperty("denominatorDigits").GetInt32());
        });

    public static IReadOnlyList<string> Locales(string path, JsonElement intent)
        => Check(path, intent, "numberLocales", (code, expected) => TryLocale(code, out var locale) && locale == expected.GetUInt32());

    public static IReadOnlyList<string> Dates(string path, JsonElement intent)
        => Check(path, intent, "dateFormats", (code, expected) => TryDate(code, out var actual)
            && TryDate(expected.GetString(), out var wanted) && actual.SequenceEqual(wanted));

    private static IReadOnlyList<string> Check(string path, JsonElement intent, string property, Func<string?, JsonElement, bool> matches)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var stylePart = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (stylePart is null) { return errors; }
        var workbook = Read(main);
        if (property == "dateFormats" && (string?)workbook.Root?.Element(s + "workbookPr")?.Attribute("date1904") is not (null or "0" or "false"))
        { errors.Add("Unexpected 1904 date system."); }
        var selected = workbook.Descendants(s + "sheet").Where(n => (string?)n.Attribute("name") == intent.GetProperty("sheet").GetString()).ToArray();
        if (selected.Length != 1 || (string?)selected[0].Attribute(r + "id") is not { } id) { errors.Add("The number-format worksheet is missing or ambiguous."); return errors; }
        var sheetPart = DocumentPackage.RelatedPart(zip, main, "worksheet", id, errors, true);
        if (sheetPart is null) { return errors; }
        var sheet = Read(sheetPart); var styles = Read(stylePart);
        foreach (var item in intent.GetProperty(property).EnumerateObject())
        {
            var cells = sheet.Descendants(s + "c").Where(n => (string?)n.Attribute("r") == item.Name).ToArray();
            if (cells.Length != 1 || NativeCellFormat.Resolve(styles, sheet, cells[0], item.Name, errors) is not { } format)
            { errors.Add(item.Name + ": the number-format cell or style binding is invalid."); continue; }
            var code = NativeCellFormat.NumberCode(styles, format, errors);
            if (!matches(code, item.Value))
            { errors.Add(item.Name + (property == "dateFormats" ? ": date number format differs." : ": live " + property + " differs.")); }
        }
        return errors;
        XDocument Read(string name) { using var input = (zip.GetEntry(name) ?? throw new InvalidDataException()).Open(); return XDocument.Load(input); }
    }

    // Qualified date fields and a single leading locale. Literal text is separate from fields.
    private static bool TryDate(string? code, out List<(char Field, string Text)> tokens)
    {
        var result = new List<(char Field, string Text)>();
        tokens = result;
        if (code is null) { return false; }
        var startOfPicture = 0;
        var eraFields = false;
        if (code.StartsWith("[$-", StringComparison.Ordinal))
        {
            startOfPicture = code.IndexOf(']') + 1;
            if (startOfPicture == 0 || !TryLocale(code[..startOfPicture], out var locale)) { return false; }
            result.Add(('L', locale.ToString(CultureInfo.InvariantCulture)));
            eraFields = locale is 0x0411 or 0x0404;
        }
        var literal = new StringBuilder();
        var quoted = false;
        var fields = false;
        for (var index = startOfPicture; index < code.Length; index++)
        {
            var c = code[index];
            if (c == '"') { quoted = !quoted; continue; }
            if (quoted) { literal.Append(c); continue; }
            if (c == '\\')
            {
                if (++index == code.Length) { return false; }
                literal.Append(code[index]); continue;
            }
            var field = char.ToLowerInvariant(c);
            if (field is 'y' or 'm' or 'd' || eraFields && (field is 'e' or 'g'))
            {
                FlushLiteral();
                var start = index;
                while (index + 1 < code.Length && char.ToLowerInvariant(code[index + 1]) == field) { index++; }
                var count = index - start + 1;
                var maximum = field == 'e' ? 2 : field == 'g' ? 3 : 4;
                if (count > maximum) { return false; }
                tokens.Add((field, new string(field, count))); fields = true;
            }
            else if (c is '-' or '/' or ':' or '.' or ',' or ' ' or '(' or ')') { literal.Append(c); }
            else { return false; }
        }
        FlushLiteral();
        return fields && !quoted;

        void FlushLiteral()
        {
            if (literal.Length == 0) { return; }
            result.Add(('\0', literal.ToString())); literal.Clear();
        }
    }

    // A quoted or escaped locale-looking label does not declare a number-format locale.
    private static bool TryLocale(string? code, out uint locale)
    {
        locale = 0;
        if (code is null) { return false; }
        var quoted = false;
        var found = false;
        for (var index = 0; index < code.Length; index++)
        {
            var c = code[index];
            if (c == '"') { quoted = !quoted; continue; }
            if (quoted) { continue; }
            if (c is '\\' or '_' or '*') { if (++index == code.Length) { return false; } continue; }
            if (c != '[') { continue; }
            var end = code.IndexOf(']', index + 1);
            if (end < 0) { return false; }
            var field = code.AsSpan(index + 1, end - index - 1);
            if (field.StartsWith("$", StringComparison.Ordinal))
            {
                var separator = field.LastIndexOf('-');
                if (separator >= 1)
                {
                    var hex = field[(separator + 1)..];
                    if (found || hex.Length is < 3 or > 8 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out locale)) { return false; }
                    found = true;
                }
            }
            index = end;
        }
        return found && !quoted;
    }

    private readonly record struct Picture(int? IntegerDigits, bool Grouping, int NumeratorDigits, int DenominatorDigits, string? Maximum, int? Denominator);
    private static bool TryRead(string? source, out Picture picture)
    {
        picture = default;
        if (source is null) { return false; }
        if (source.StartsWith("[$-", StringComparison.Ordinal) && TryLocale(source, out _)) { source = source[(source.IndexOf(']') + 1)..]; }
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

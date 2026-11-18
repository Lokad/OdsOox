using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdsNumberStyleReader(SpreadsheetNumberFormats formats, ConversionContext context)
{
    public const string Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private const string Style = OdsStyleReader.Style;
    private const string JapaneseLocale = "411";

    public async Task ReadAsync(XmlPart xml, StyleScope scope)
    {
        var kind = xml.Reader.LocalName switch
        {
            "number-style" => (NumberFormatKind?)NumberFormatKind.Number, "date-style" => NumberFormatKind.Date,
            "time-style" => NumberFormatKind.Time, "percentage-style" => NumberFormatKind.Percentage,
            "currency-style" => NumberFormatKind.Currency, "text-style" => NumberFormatKind.Text, _ => null
        };
        if (kind is null)
        {
            var fallbackName = xml.Reader.GetAttribute("name", Style);
            context.Unsupported("This number-style family has no preservation mapping.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            if (!string.IsNullOrEmpty(fallbackName)) { formats.Add(new(scope, fallbackName), "General", NumberFormatKind.Number); }
            return;
        }
        var name = xml.Reader.GetAttribute("name", Style);
        if (string.IsNullOrEmpty(name)) { context.Invalid("A number style requires a name."); }
        var language = xml.Reader.GetAttribute("language", Number);
        var country = xml.Reader.GetAttribute("country", Number);
        var locale = Locale(language, country);
        if (Boolean(xml.Reader.GetAttribute("automatic-order", Number), false)) { context.Unsupported("Automatic locale-dependent format ordering is not implemented."); }
        var truncate = Boolean(xml.Reader.GetAttribute("truncate-on-overflow", Number), true);
        var formatSource = xml.Reader.GetAttribute("format-source", Number);
        if (formatSource is not (null or "fixed")) { context.Unsupported("Language-selected short/long date and time fields are not implemented."); }
        xml.CheckAttributes((Style, "name"), (Number, "language"), (Number, "country"), (Number, "automatic-order"), (Number, "truncate-on-overflow"), (Number, "format-source"));
        var tokens = new List<(string Code, char Field)>();
        var characters = 0;
        var percent = false;
        var numericFields = 0;
        var omittedFields = false;
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Reader.NodeType == XmlNodeType.Element && xml.Reader.NamespaceURI == Number)
                {
                    var element = xml.Reader.LocalName;
                    if (element is "text" or "currency-symbol")
                    {
                        if (element == "currency-symbol" && kind != NumberFormatKind.Currency) { context.Unsupported("A currency symbol outside a currency style has no preservation mapping."); }
                        if (element == "currency-symbol")
                        {
                            Locale(xml.Reader.GetAttribute("language", Number), xml.Reader.GetAttribute("country", Number));
                            xml.CheckAttributes((Number, "language"), (Number, "country"));
                        }
                        else { xml.CheckAttributes(); }
                        var text = await ReadTextAsync(xml).ConfigureAwait(false);
                        if (element == "currency-symbol" && text.Length == 0) { context.Unsupported("A locale-selected implicit currency symbol has no preservation mapping."); }
                        var start = 0;
                        for (var index = 0; index < text.Length; index++)
                        {
                            if (kind != NumberFormatKind.Percentage || text[index] != '%' || percent) { continue; }
                            Literal(text[start..index]); Add("%", '\0'); percent = true; start = index + 1;
                        }
                        Literal(text[start..]);
                    }
                    else if (element is "number" or "scientific-number" or "fraction")
                    {
                        if (kind is NumberFormatKind.Date or NumberFormatKind.Time or NumberFormatKind.Text
                            || element == "fraction" && kind != NumberFormatKind.Number) { context.Unsupported("A numeric field in this style family has no preservation mapping."); }
                        if (++numericFields > 1)
                        {
                            context.Unsupported("Multiple numeric fields in one format are not implemented; only the first is retained.");
                            await xml.SkipElementAsync().ConfigureAwait(false);
                            continue;
                        }
                        if (element == "fraction")
                        {
                            Add(ReadFraction(xml), '\0');
                            await EmptyAsync(xml).ConfigureAwait(false);
                            continue;
                        }
                        var decimals = Integer(xml.Reader.GetAttribute("decimal-places", Number), -1, 30);
                        var minimumDecimals = Integer(xml.Reader.GetAttribute("min-decimal-places", Number), decimals, 30);
                        var minimumIntegers = Integer(xml.Reader.GetAttribute("min-integer-digits", Number), 1, 30);
                        var grouping = Boolean(xml.Reader.GetAttribute("grouping", Number), false);
                        var factor = xml.Reader.GetAttribute("display-factor", Number);
                        if (factor is not null && (!decimal.TryParse(factor, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedFactor) || parsedFactor != 1))
                        {
                            context.Unsupported("Numeric display scaling other than one is not implemented.");
                        }
                        string code;
                        if (decimals < 0)
                        {
                            if (grouping || minimumIntegers != 1 || minimumDecimals >= 0) { context.Unsupported("A default-decimal format combined with other digit constraints is not implemented."); }
                            code = "General";
                            if (kind is NumberFormatKind.Currency or NumberFormatKind.Percentage || element == "scientific-number")
                            {
                                context.Unsupported("Currency, percentage and scientific formats require explicit decimal places; two places are used in lossy mode.");
                                code = "0.00";
                            }
                        }
                        else
                        {
                            if (minimumDecimals > decimals) { context.Invalid("Minimum decimal places exceed the displayed decimal places."); }
                            code = Digits(minimumIntegers, grouping);
                            if (decimals != 0) { code += "." + new string('0', minimumDecimals) + new string('#', decimals - minimumDecimals); }
                        }
                        if (element == "scientific-number")
                        {
                            var exponent = Integer(xml.Reader.GetAttribute("min-exponent-digits", Number), 1, 30);
                            if (exponent == 0) { context.Invalid("A scientific exponent requires at least one digit."); }
                            var interval = Integer(xml.Reader.GetAttribute("exponent-interval", Number), 1, 30);
                            if (interval != 1) { context.Unsupported("Engineering exponent intervals are not implemented."); }
                            var sign = Boolean(xml.Reader.GetAttribute("forced-exponent-sign", Number), true);
                            code += (sign ? "E+" : "E-") + new string('0', exponent);
                            xml.CheckAttributes((Number, "decimal-places"), (Number, "min-decimal-places"), (Number, "min-integer-digits"), (Number, "grouping"), (Number, "display-factor"), (Number, "min-exponent-digits"), (Number, "forced-exponent-sign"), (Number, "exponent-interval"));
                        }
                        else { xml.CheckAttributes((Number, "decimal-places"), (Number, "min-decimal-places"), (Number, "min-integer-digits"), (Number, "grouping"), (Number, "display-factor")); }
                        Add(code, '\0');
                        await EmptyAsync(xml).ConfigureAwait(false);
                    }
                    else if (element is "year" or "era" or "month" or "day" or "day-of-week" or "hours" or "minutes" or "seconds" or "am-pm")
                    {
                        if (kind is not (NumberFormatKind.Date or NumberFormatKind.Time)) { context.Unsupported("Date/time fields in this style family have no preservation mapping."); }
                        var longStyle = xml.Reader.GetAttribute("style", Number) switch
                        {
                            null or "short" => false, "long" => true, _ => InvalidStyle()
                        };
                        var calendar = xml.Reader.GetAttribute("calendar", Number);
                        var japaneseEra = calendar == "gengou" && locale == JapaneseLocale && kind == NumberFormatKind.Date;
                        if (element == "era" && !japaneseEra)
                        {
                            context.Unsupported("An era field requires the explicit Japanese calendar and a ja-JP date style; the field is omitted.");
                            omittedFields = true;
                            await xml.SkipElementAsync().ConfigureAwait(false);
                            continue;
                        }
                        if (!japaneseEra && calendar is not (null or "gregorian"))
                        { context.Unsupported("This calendar has no native mapping in the chosen style; Gregorian fields are used."); }
                        var textual = Boolean(xml.Reader.GetAttribute("textual", Number), false);
                        var decimals = Integer(xml.Reader.GetAttribute("decimal-places", Number), 0, 7);
                        var code = element switch
                        {
                            "year" when japaneseEra => longStyle ? "ee" : "e",
                            "year" => longStyle ? "yyyy" : "yy", "era" => longStyle ? "ggg" : "g",
                            "month" => textual ? longStyle ? "mmmm" : "mmm" : longStyle ? "mm" : "m",
                            "day" => longStyle ? "dd" : "d", "day-of-week" => longStyle ? "dddd" : "ddd",
                            "hours" => longStyle ? "hh" : "h", "minutes" => longStyle ? "mm" : "m",
                            "seconds" => (longStyle ? "ss" : "s") + (decimals == 0 ? "" : "." + new string('0', decimals)), _ => "AM/PM"
                        };
                        var field = element switch { "hours" => 'h', "minutes" => 'm', "seconds" => 's', "month" => 'M', "year" or "era" => 'y', "day" or "day-of-week" => 'd', _ => 'a' };
                        Add(code, field);
                        if (element == "seconds") { xml.CheckAttributes((Number, "style"), (Number, "decimal-places")); }
                        else if (element == "month") { xml.CheckAttributes((Number, "style"), (Number, "textual"), (Number, "calendar")); }
                        else if (element is "year" or "era" or "day" or "day-of-week") { xml.CheckAttributes((Number, "style"), (Number, "calendar")); }
                        else if (element == "am-pm") { xml.CheckAttributes(); }
                        else { xml.CheckAttributes((Number, "style")); }
                        await EmptyAsync(xml).ConfigureAwait(false);
                    }
                    else if (element == "text-content" && kind == NumberFormatKind.Text)
                    {
                        xml.CheckAttributes(); Add("@", 't'); await EmptyAsync(xml).ConfigureAwait(false);
                    }
                    else
                    {
                        context.Unsupported("This number-format field has no preservation mapping.");
                        omittedFields = true;
                        await xml.SkipElementAsync().ConfigureAwait(false);
                    }
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported("Conditional, colored or extended number-format properties are not implemented.");
                    omittedFields = true;
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside a number-format field."); }
            }
        }
        if (kind == NumberFormatKind.Percentage && numericFields != 0 && !percent) { context.Unsupported("A percentage style must contain a percent symbol to preserve numeric scaling in XLSX."); }
        var elapsed = !truncate && kind == NumberFormatKind.Time
            ? tokens.Any(t => t.Field == 'h') ? 'h' : tokens.Any(t => t.Field == 'm') ? 'm' : 's' : '\0';
        if (elapsed != '\0' && tokens.Any(t => t.Field == 'a')) { context.Unsupported("Elapsed time combined with AM/PM has no preservation mapping."); }
        var result = new StringBuilder();
        if (locale is not null && tokens.Count != 0) { result.Append("[$-").Append(locale).Append(']'); }
        var nextFields = new char[tokens.Count];
        var next = '\0';
        for (var index = tokens.Count - 1; index >= 0; index--)
        {
            nextFields[index] = next;
            if (tokens[index].Field != '\0') { next = tokens[index].Field; }
        }
        var previous = '\0';
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token.Field == elapsed && elapsed != '\0')
            {
                var decimals = token.Code.IndexOf('.');
                var length = decimals < 0 ? token.Code.Length : decimals;
                result.Append('[').Append(token.Code.AsSpan(0, length)).Append(']').Append(token.Code.AsSpan(length));
            }
            else if (token.Field == 'm' && previous != 'h' && nextFields[index] != 's'
                || token.Field == 'M' && token.Code.Length <= 2 && (previous == 'h' || nextFields[index] == 's'))
            {
                context.Unsupported("A minute/month field has an ambiguous context in the XLSX format language.");
                result.Append(token.Code);
            }
            else { result.Append(token.Code); }
            if (token.Field != '\0') { previous = token.Field; }
        }
        if (result.Length > 255) { Limit(); }
        var outputKind = kind.Value;
        if (kind == NumberFormatKind.Date && !tokens.Any(t => t.Field is 'y' or 'M' or 'd')) { outputKind = NumberFormatKind.Time; }
        if (elapsed != '\0') { outputKind = NumberFormatKind.ElapsedTime; }
        if (numericFields == 0 && tokens.All(t => t.Field == '\0')) { outputKind = omittedFields ? NumberFormatKind.Number : NumberFormatKind.Literal; }
        formats.Add(new(scope, name), result.Length == 0 ? omittedFields ? "General" : ";;;" : result.ToString(), outputKind);

        void Add(string code, char field)
        {
            if (code.Length == 0) { return; }
            characters = checked(characters + code.Length);
            if (characters > 255) { Limit(); }
            tokens.Add((code, field));
        }
        void Literal(string text)
        {
            if (text.Length == 0) { return; }
            var literal = new StringBuilder("\"");
            foreach (var character in text)
            {
                if (character < ' ') { context.Unsupported("Control characters in number-format literals are replaced by spaces."); literal.Append(' '); }
                else if (character is '"' or '\\') { literal.Append('"').Append('\\').Append(character).Append('"'); }
                else { literal.Append(character); }
            }
            literal.Append('"');
            Add(literal.ToString(), '\0');
        }
    }

    private string ReadFraction(XmlPart xml)
    {
        var integers = xml.Reader.GetAttribute("min-integer-digits", Number);
        var minimumIntegers = Integer(integers, 0, 30);
        var numerator = Integer(xml.Reader.GetAttribute("min-numerator-digits", Number), 1, 30);
        var denominator = Integer(xml.Reader.GetAttribute("min-denominator-digits", Number), 0, 30);
        var grouping = Boolean(xml.Reader.GetAttribute("grouping", Number), false);
        var fixedValue = xml.Reader.GetAttribute("denominator-value", Number);
        var maximumValue = xml.Reader.GetAttribute("max-denominator-value", Number);
        var fixedDigits = fixedValue is null ? ReadOnlySpan<char>.Empty : Positive(fixedValue);
        var maximumDigits = maximumValue is null ? ReadOnlySpan<char>.Empty : Positive(maximumValue);
        xml.CheckAttributes((Number, "min-integer-digits"), (Number, "min-numerator-digits"), (Number, "min-denominator-digits"),
            (Number, "grouping"), (Number, "denominator-value"), (Number, "max-denominator-value"));
        string divisor;
        if (fixedValue is not null)
        {
            // Larger literals can open with a silently changed divisor in Excel.
            if (!int.TryParse(fixedDigits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value > 32768)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A fixed fraction denominator exceeds the supported native bound of 32768."); }
            if (denominator > fixedDigits.Length)
            { context.Unsupported("Padding a fixed fraction denominator has no qualified native picture; the unpadded denominator is retained."); }
            divisor = fixedDigits.ToString();
        }
        else
        {
            if (maximumValue is null || maximumDigits.IndexOfAnyExcept('9') >= 0)
            { context.Unsupported("Variable fractions require an explicit maximum denominator of 9, 99, 999 or another all-nine integer; this fraction uses General in lossy mode."); return "General"; }
            if (maximumDigits.Length > 30) { Limit(); }
            if (denominator > maximumDigits.Length)
            { context.Unsupported("Fraction denominator padding wider than its maximum has no qualified native picture; this fraction uses General in lossy mode."); return "General"; }
            divisor = new string('#', maximumDigits.Length - denominator) + new string('?', denominator);
        }
        return (integers is null ? "" : Digits(minimumIntegers, grouping) + " ")
            + (numerator == 0 ? "#" : new string('?', numerator)) + "/" + divisor;

        ReadOnlySpan<char> Positive(string source)
        {
            var token = source.AsSpan().Trim(" \t\r\n");
            if (!token.IsEmpty && token[0] == '+') { token = token[1..]; }
            if (token.IsEmpty || token.IndexOfAnyExceptInRange('0', '9') >= 0)
            { context.Invalid("A fraction denominator requires a positive integer."); }
            token = token.TrimStart('0');
            if (token.IsEmpty) { context.Invalid("A fraction denominator must be positive."); }
            return token;
        }
    }

    private static string Digits(int minimum, bool grouping)
    {
        if (!grouping) { return minimum == 0 ? "#" : new string('0', minimum); }
        if (minimum <= 3) { return "#," + new string('#', 3 - minimum) + new string('0', minimum); }
        var result = new StringBuilder("#,");
        for (var index = 0; index < minimum; index++)
        {
            if (index != 0 && (minimum - index) % 3 == 0) { result.Append(','); }
            result.Append('0');
        }
        return result.ToString();
    }

    private string? Locale(string? language, string? country)
    {
        if (language is null && country is null) { return null; }
        // MS-LCID language and region identities, independent of host culture or ICU.
        var tag = (language, country) switch
        {
            (null or "en", null or "US") => "409",
            ("en", "GB") => "809",
            ("en", "AU") => "C09",
            ("en", "CA") => "1009",
            ("fr", "BE") => "80C",
            ("fr", "CA") => "C0C",
            ("fr", "CD") => "240C",
            ("fr", "CH") => "100C",
            ("fr", "CI") => "300C",
            ("fr", "CM") => "2C0C",
            ("fr", "FR") => "40C",
            ("fr", "HT") => "3C0C",
            ("fr", "LU") => "140C",
            ("fr", "MA") => "380C",
            ("fr", "MC") => "180C",
            ("fr", "ML") => "340C",
            ("fr", "RE") => "200C",
            ("fr", "SN") => "280C",
            ("de", "AT") => "C07",
            ("de", "CH") => "807",
            ("de", "DE") => "407",
            ("de", "LI") => "1407",
            ("de", "LU") => "1007",
            ("es", "ES") => "C0A",
            ("es", "MX") => "80A",
            ("it", "IT") => "410",
            ("it", "CH") => "810",
            ("ja", "JP") => JapaneseLocale,
            ("ko", "KR") => "412",
            ("nl", "BE") => "813",
            ("nl", "NL") => "413",
            ("pt", "BR") => "416",
            ("pt", "PT") => "816",
            ("da", "DK") => "406",
            ("fi", "FI") => "40B",
            ("fo", "FO") => "438",
            ("is", "IS") => "40F",
            ("nb", "NO") => "414",
            ("nn", "NO") => "814",
            ("sv", "FI") => "81D",
            ("sv", "SE") => "41D",
            ("zh", "CN") => "804",
            ("zh", "HK") => "C04",
            ("zh", "MO") => "1404",
            ("zh", "SG") => "1004",
            ("zh", "TW") => "404",
            _ => null
        };
        if (tag is not null) { return tag; }
        context.Unsupported("This number-format language and country combination has no preservation mapping; en-US formatting is retained in lossy mode.");
        return "409";
    }

    private bool InvalidStyle() { context.Invalid("A number-field style must be short or long."); return false; }
    private bool Boolean(string? value, bool fallback)
    {
        if (value is null) { return fallback; }
        if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var result)) { context.Invalid("A number-format boolean is invalid."); }
        return result;
    }
    private int Integer(string? value, int fallback, int maximum)
    {
        if (value is null) { return fallback; }
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < 0) { context.Invalid("A number-format digit count is invalid."); }
        if (number > maximum) { Limit(); }
        return number;
    }
    private async Task<string> ReadTextAsync(XmlPart xml)
    {
        var text = new StringBuilder();
        if (xml.Reader.IsEmptyElement) { return ""; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return text.ToString(); }
            if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                int count;
                while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                {
                    if (count > 255 - text.Length) { Limit(); }
                    text.Append(xml.TextChunk(count));
                }
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("Number-format literal text cannot contain elements."); }
        }
        return text.ToString();
    }
    private async Task EmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("Embedded number-format fields have no preservation mapping.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a number-format field."); }
        }
    }
    private void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The number format exceeds a supported XLSX digit or 255-character bound.");
}

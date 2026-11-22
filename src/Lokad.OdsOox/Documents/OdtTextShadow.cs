using System.Globalization;

namespace Lokad.OdsOox;

internal readonly record struct WordTextShadow(string Color, int Distance, int Direction, int Blur);

internal readonly record struct OdtTextShadow(bool Active, string? Color, long Distance, long Direction, long Blur,
    bool Multiple, bool Relative, bool ProfileColor)
{
    private const long MaximumNativeCoordinate = 2147483646;
    private const string Space = " \t\r\n";
    private const NumberStyles DecimalStyle = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign;

    public static OdtTextShadow Read(string value, ConversionContext context)
    {
        var source = value.AsSpan().Trim(Space);
        if (source is "none") { return default; }
        var first = ReadLayer(ref source, context);
        if (source.IsEmpty) { return first; }
        do
        {
            source = source[1..].TrimStart(Space);
            ReadLayer(ref source, context);
        } while (!source.IsEmpty);
        return first with { Multiple = true };
    }

    public WordTextShadow? Resolve(WordRunFormat format, ConversionContext context)
    {
        if (!Active) { return null; }
        if (Multiple) { context.Unsupported("Word supports one text shadow per run. Only the first authored shadow is considered."); }
        if (Relative)
        {
            context.Unsupported("Font-relative or device-dependent text shadow lengths have no live Word mapping. The shadow is omitted.");
            return null;
        }
        if (ProfileColor && Color is null)
        {
            context.Unsupported("System text shadow colors have no fixed Word mapping. The shadow is omitted.");
            return null;
        }
        if (ProfileColor) { context.Unsupported("Word text shadows cannot use an ICC profile. The authored sRGB fallback is retained."); }
        var color = Color ?? format.Color ?? "000000";
        if (Color is null && format.AutomaticColor == true)
        {
            context.Unsupported("A Word text shadow cannot follow automatic foreground color. The shadow uses fixed black.");
            color = "000000";
        }
        if (Distance > MaximumNativeCoordinate || Blur > MaximumNativeCoordinate)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The text shadow offset or blur exceeds the native Word range."); }
        return new(color, (int)Distance, (int)Direction, (int)Blur);
    }

    private static OdtTextShadow ReadLayer(ref ReadOnlySpan<char> source, ConversionContext context)
    {
        Span<decimal> lengths = stackalloc decimal[3];
        var count = 0;
        var startColor = false;
        var endColor = false;
        var relative = false;
        var profileColor = false;
        string? color = null;
        while (!source.IsEmpty && source[0] != ',')
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var end = source.IndexOfAny(" \t\r\n,(");
            if (end < 0) { end = source.Length; }
            if (end < source.Length && source[end] == '(')
            {
                var close = source[(end + 1)..].IndexOf(')');
                if (close < 0) { context.Invalid("A text shadow color function is incomplete."); }
                end += close + 2;
                if (end < source.Length && !Space.Contains(source[end]) && source[end] != ',')
                { context.Invalid("Text shadow values must be separated by whitespace."); }
            }
            var token = source[..end];
            source = source[end..].TrimStart(Space);
            if (!token.IsEmpty && (char.IsAsciiDigit(token[0]) || token[0] is '+' or '-' or '.'))
            {
                if (endColor || count == lengths.Length) { context.Invalid("A text shadow requires two offsets and an optional blur radius."); }
                lengths[count] = ReadLength(token, count == 2, ref relative, context);
                count++;
            }
            else
            {
                if (startColor || endColor || count == 1) { context.Invalid("A text shadow color must precede or follow its lengths."); }
                color = ReadColor(token, context, out profileColor);
                startColor = count == 0;
                endColor = count != 0;
            }
        }
        if (count < 2) { context.Invalid("A text shadow requires two offsets and an optional blur radius."); }
        var (distance, direction) = DrawingShadow.PolarOffset(lengths[0], lengths[1]);
        var blur = count == 3 ? (long)decimal.Round(lengths[2], 0, MidpointRounding.AwayFromZero) : 0;
        return new(true, color, distance, direction, blur, false, relative, profileColor);
    }

    private static decimal ReadLength(ReadOnlySpan<char> token, bool blur, ref bool relative, ConversionContext context)
    {
        if (OdfDrawingLength.TryReadValue(token, context, out var emus, "A text shadow length"))
        {
            if (blur && token[0] == '-' && token[..^2].IndexOfAnyInRange('1', '9') >= 0)
            { context.Invalid("A text shadow blur radius must be nonnegative."); }
            return emus;
        }
        var otherUnit = token.Length > 2 && token[^2..] is "em" or "ex" or "px";
        var numeric = otherUnit ? token[..^2] : token;
        if (OdfLexical.SignedDecimal(numeric, context.CancellationToken) != DecimalSyntax.Valid
            || !otherUnit && numeric.IndexOfAnyExcept("+-0.") >= 0)
        { context.Invalid("A text shadow length is malformed or lacks a unit."); }
        var nonzero = numeric.IndexOfAnyInRange('1', '9') >= 0;
        if (blur && nonzero && numeric[0] == '-') { context.Invalid("A text shadow blur radius must be nonnegative."); }
        relative |= otherUnit && nonzero;
        return 0;
    }

    private static string? ReadColor(ReadOnlySpan<char> token, ConversionContext context, out bool profileColor)
    {
        profileColor = false;
        if (OdfLexical.TryRgbColor(token, out var rgb)) { return rgb; }
        if (token.Length == 4 && token[0] == '#' && token[1..].IndexOfAnyExcept("0123456789abcdefABCDEF") < 0)
        {
            Span<char> expanded = stackalloc char[6];
            for (var i = 0; i < 3; i++) { expanded[2 * i] = expanded[2 * i + 1] = char.ToUpperInvariant(token[i + 1]); }
            return expanded.ToString();
        }
        var function = token.IndexOf('(');
        if (function > 0)
        {
            var arguments = token[(function + 1)..^1].Trim(Space);
            if (token[..function] is "rgb") { return RgbFunction(arguments, context); }
            if (token[..function] is "rgb-icc")
            {
                profileColor = true;
                return ProfileFallback(arguments, context);
            }
            if (token[..function] is "system-color")
            {
                if (arguments.IsEmpty || arguments.IndexOfAny(" \t\r\n,()") >= 0) { context.Invalid("A system text shadow color requires one name."); }
                profileColor = true;
                return null;
            }
        }
        var named = (token.Length <= 7 ? token.ToString().ToLowerInvariant() : null) switch
        {
            "black" => "000000", "silver" => "C0C0C0", "gray" => "808080", "white" => "FFFFFF",
            "maroon" => "800000", "red" => "FF0000", "purple" => "800080", "fuchsia" => "FF00FF",
            "green" => "008000", "lime" => "00FF00", "olive" => "808000", "yellow" => "FFFF00",
            "navy" => "000080", "blue" => "0000FF", "teal" => "008080", "aqua" => "00FFFF",
            "orange" => "FFA500", _ => null
        };
        if (named is null) { context.Invalid("A text shadow color is malformed or unknown."); }
        return named;
    }

    private static string ProfileFallback(ReadOnlySpan<char> arguments, ConversionContext context)
    {
        var separator = 0;
        for (var i = 0; i < 3; i++)
        {
            var delimiter = arguments[separator..].IndexOf(',');
            if (delimiter < 0) { context.Invalid("An ICC text shadow color requires an RGB fallback and a profile."); }
            separator += delimiter + 1;
        }
        var profile = arguments[separator..];
        var firstComponent = profile.IndexOf(',');
        if (firstComponent < 0 || profile[..firstComponent].Trim(Space).IsEmpty)
        { context.Invalid("An ICC text shadow color requires a profile name and components."); }
        var components = profile[(firstComponent + 1)..];
        foreach (var range in components.Split(','))
        {
            var item = components[range].Trim(Space);
            if (OdfLexical.SignedDecimal(item, context.CancellationToken) != DecimalSyntax.Valid)
            { context.Invalid("An ICC text shadow color component is invalid."); }
        }
        return RgbFunction(arguments[..(separator - 1)], context);
    }

    private static string RgbFunction(ReadOnlySpan<char> arguments, ConversionContext context)
    {
        var rgb = 0;
        bool? percentages = null;
        for (var i = 0; i < 3; i++)
        {
            var delimiter = arguments.IndexOf(',');
            if ((delimiter >= 0) != (i < 2)) { context.Invalid("A text shadow RGB function requires three components."); }
            var item = (delimiter < 0 ? arguments : arguments[..delimiter]).Trim(Space);
            var percent = !item.IsEmpty && item[^1] == '%';
            if (percentages is not null && percentages != percent) { context.Invalid("Text shadow RGB component units disagree."); }
            percentages = percent;
            if (percent) { item = item[..^1]; }
            if (!decimal.TryParse(item, DecimalStyle, CultureInfo.InvariantCulture, out var value)
                || OdfLexical.SignedDecimal(item, context.CancellationToken) != DecimalSyntax.Valid)
            { context.Invalid("A text shadow RGB component is invalid."); }
            var scaled = percent ? Math.Clamp(value, 0, 100) * 2.55m : Math.Clamp(value, 0, 255);
            rgb = (rgb << 8) | (int)decimal.Round(scaled, 0, MidpointRounding.AwayFromZero);
            if (delimiter >= 0) { arguments = arguments[(delimiter + 1)..]; }
        }
        return rgb.ToString("X6", CultureInfo.InvariantCulture);
    }
}

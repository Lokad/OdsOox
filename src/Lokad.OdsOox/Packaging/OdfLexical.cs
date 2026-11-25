using System.Globalization;

namespace Lokad.OdsOox;

internal enum OdfLengthUnit { Unknown, Point, Pica, Inch, Centimeter, Millimeter }
internal enum DecimalSyntax { Valid, MissingDigits, Invalid }
internal enum OdfWritingMode
{
    Invalid, LeftToRight, RightToLeft, ContainingLayout,
    VerticalRightToLeft, VerticalLeftToRight, SidewaysRightToLeft, SidewaysLeftToRight
}

// Exact source tokens only. Callers own whitespace normalization, diagnostics, defaults,
// numeric representation, native bounds and rounding.
internal static class OdfLexical
{
    public static bool TryWritingMode(ReadOnlySpan<char> value, out OdfWritingMode mode)
    {
        mode = value switch
        {
            "lr-tb" or "lr" => OdfWritingMode.LeftToRight,
            "rl-tb" or "rl" => OdfWritingMode.RightToLeft,
            "page" => OdfWritingMode.ContainingLayout,
            "tb-rl" or "tb" => OdfWritingMode.VerticalRightToLeft,
            "tb-lr" => OdfWritingMode.VerticalLeftToRight,
            "sideways-rl" => OdfWritingMode.SidewaysRightToLeft,
            "sideways-lr" => OdfWritingMode.SidewaysLeftToRight,
            _ => OdfWritingMode.Invalid
        };
        return mode != OdfWritingMode.Invalid;
    }

    public static bool IsVertical(OdfWritingMode mode) => mode is OdfWritingMode.VerticalRightToLeft or OdfWritingMode.VerticalLeftToRight
        or OdfWritingMode.SidewaysRightToLeft or OdfWritingMode.SidewaysLeftToRight;

    public static bool TryBoolean(ReadOnlySpan<char> value, out bool result)
    {
        result = value is "true" or "1";
        return result || value is "false" or "0";
    }

    public static bool TryDouble(ReadOnlySpan<char> value, out double result)
    {
        switch (value)
        {
            case "INF": result = double.PositiveInfinity; return true;
            case "-INF": result = double.NegativeInfinity; return true;
            case "NaN": result = double.NaN; return true;
            default: result = 0; break;
        }
        return value.IndexOfAnyExcept("0123456789+-.eE") < 0
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
    }

    public static bool TryAngle(ReadOnlySpan<char> value, out double number, out double fullTurn)
    {
        fullTurn = 360;
        if (value.EndsWith("grad", StringComparison.Ordinal)) { fullTurn = 400; value = value[..^4]; }
        else if (value.EndsWith("rad", StringComparison.Ordinal)) { fullTurn = Math.Tau; value = value[..^3]; }
        else if (value.EndsWith("deg", StringComparison.Ordinal)) { value = value[..^3]; }
        return TryDouble(value, out number) && double.IsFinite(number);
    }

    // XML Schema language lexical form. Callers decide which locale identities they can preserve.
    public static bool IsLanguageTag(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty || value[0] == '-' || value[^1] == '-') { return false; }
        var first = true;
        var count = 0;
        foreach (var c in value)
        {
            if (c == '-')
            {
                if (count == 0) { return false; }
                count = 0;
                first = false;
            }
            else if (++count > 8 || (first ? !char.IsAsciiLetter(c) : !char.IsAsciiLetterOrDigit(c))) { return false; }
        }
        return true;
    }

    public static bool TryRgbColor(ReadOnlySpan<char> value, out string rgb)
    {
        rgb = "";
        if (value.Length != 7 || value[0] != '#' || value[1..].IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0) { return false; }
        rgb = value[1..].ToString().ToUpperInvariant();
        return true;
    }

    // Identify the two-character absolute suffix without trimming or parsing its number.
    public static OdfLengthUnit LengthUnit(ReadOnlySpan<char> value) => value.Length < 2 ? OdfLengthUnit.Unknown : value[^2..] switch
    {
        "pt" => OdfLengthUnit.Point, "pc" => OdfLengthUnit.Pica, "in" => OdfLengthUnit.Inch,
        "cm" => OdfLengthUnit.Centimeter, "mm" => OdfLengthUnit.Millimeter, _ => OdfLengthUnit.Unknown
    };

    public static bool IsLength(ReadOnlySpan<char> value, CancellationToken cancellationToken)
        => value.Length >= 3 && value[0] != '+'
            && (LengthUnit(value) != OdfLengthUnit.Unknown || value.EndsWith("px", StringComparison.Ordinal))
            && SignedDecimal(value[..^2], cancellationToken) == DecimalSyntax.Valid;

    // [+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+), without exponents, grouping or whitespace.
    public static DecimalSyntax SignedDecimal(ReadOnlySpan<char> value, CancellationToken cancellationToken)
    {
        var digits = false;
        var point = false;
        for (var i = 0; i < value.Length; i++)
        {
            if ((i & 4095) == 0) { cancellationToken.ThrowIfCancellationRequested(); }
            if (i == 0 && value[i] is '+' or '-') { continue; }
            if (value[i] == '.' && !point) { point = true; continue; }
            if (!char.IsAsciiDigit(value[i])) { return DecimalSyntax.Invalid; }
            digits = true;
        }
        return digits ? DecimalSyntax.Valid : DecimalSyntax.MissingDigits;
    }
}

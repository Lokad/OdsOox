using System.Globalization;

namespace Lokad.OdsOox;

internal static class OdfDrawingLength
{
    private const long MaxCoordinate = 27273042316900;
    private const long MinCoordinate = -27273042329600;
    private const string ImageLength = "An image length";

    public static long? Read(string value, bool negative, ConversionContext context)
    {
        if (TryReadValue(value, context, out var result))
        {
            if (result < MinCoordinate || result > MaxCoordinate) { Limit(context, ImageLength); }
            return Round(result, negative, context);
        }
        context.Unsupported("Relative or unknown image lengths have no qualified mapping; intrinsic sizes or zero offsets are used.");
        return null;
    }

    public static bool TryReadValue(string value, ConversionContext context, out decimal result)
        => TryReadValue(value, context, out result, ImageLength);

    // Geometry derived from several lengths must be rounded after the derivation.
    public static bool TryReadValue(string? value, ConversionContext context, out decimal result, string subject)
        => TryReadValue(value.AsSpan(), context, out result, subject);

    public static bool TryReadValue(ReadOnlySpan<char> value, ConversionContext context, out decimal result, string subject, bool allowPixels = false)
        => TryReadValue(value, context, out result, out _, subject, allowPixels);

    public static bool TryReadValue(ReadOnlySpan<char> value, ConversionContext context, out decimal result,
        out decimal number, string subject, bool allowPixels = false)
    {
        var text = value.Trim();
        var factor = OdfLexical.LengthUnit(text) switch
        {
            OdfLengthUnit.Inch => 914400m, OdfLengthUnit.Centimeter => 360000m, OdfLengthUnit.Millimeter => 36000m,
            OdfLengthUnit.Point => 12700m, OdfLengthUnit.Pica => 152400m,
            _ => allowPixels && text.EndsWith("px", StringComparison.Ordinal) ? 9525m : 0m
        };
        result = 0;
        number = 0;
        if (factor == 0) { return false; }
        var lexical = text[..^2];
        var syntax = OdfLexical.SignedDecimal(lexical, context.CancellationToken);
        if (syntax == DecimalSyntax.Invalid) { context.Invalid(subject + " is malformed."); }
        if (syntax == DecimalSyntax.MissingDigits) { context.Invalid(subject + " requires a number."); }
        if (!decimal.TryParse(lexical, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number)
            // A center can lie beyond the coordinate bound while its top-left and
            // diameter still fit. Twice the range covers every representable ellipse.
            || number < 2m * MinCoordinate / factor || number > 2m * MaxCoordinate / factor)
        { Limit(context, subject); }
        result = number * factor;
        return true;
    }

    public static long Round(decimal value, bool negative, ConversionContext context)
    {
        if (!negative && value < 0) { context.Invalid("An image size must not be negative."); }
        if (value < MinCoordinate || value > MaxCoordinate)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "An image length exceeds the native coordinate range."); }
        return (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);
    }

    private static void Limit(ConversionContext context, string subject)
        => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, subject + " exceeds the native coordinate range.");
}

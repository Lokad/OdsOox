using System.Globalization;

namespace Lokad.OdsOox;

internal static class OdsDrawingLength
{
    private const long MaxCoordinate = 27273042316900;
    private const long MinCoordinate = -27273042329600;

    public static long? Read(string value, bool negative, ConversionContext context)
    {
        var text = value.AsSpan().Trim();
        var factor = OdfLexical.LengthUnit(text) switch
        {
            OdfLengthUnit.Inch => 914400m, OdfLengthUnit.Centimeter => 360000m, OdfLengthUnit.Millimeter => 36000m,
            OdfLengthUnit.Point => 12700m, OdfLengthUnit.Pica => 152400m, _ => 0m
        };
        if (factor == 0) { context.Unsupported("Relative or unknown image lengths have no qualified mapping; intrinsic sizes or zero offsets are used."); return null; }
        var lexical = text[..^2];
        var syntax = OdfLexical.SignedDecimal(lexical, context.CancellationToken);
        if (syntax == DecimalSyntax.Invalid) { context.Invalid("An image length is malformed."); }
        if (syntax == DecimalSyntax.MissingDigits) { context.Invalid("An image length requires a number."); }
        if (!decimal.TryParse(lexical, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            || number < MinCoordinate / factor || number > MaxCoordinate / factor)
        { Limit(); }
        return Round(number * factor, negative, context);

        void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "An image length exceeds the native coordinate range.");
    }

    public static long Round(decimal value, bool negative, ConversionContext context)
    {
        if (!negative && value < 0) { context.Invalid("An image size must not be negative."); }
        if (value < MinCoordinate || value > MaxCoordinate)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "An image length exceeds the native coordinate range."); }
        return (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);
    }
}

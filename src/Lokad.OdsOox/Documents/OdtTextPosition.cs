using System.Globalization;

namespace Lokad.OdsOox;

internal enum TextPositionKind { Percentage, Super, Sub }

// Keep the source group unresolved until the current run's script and font size
// are known. Scaling a style during inheritance would scale its children twice.
internal readonly record struct OdtTextPosition(TextPositionKind Kind, decimal Percentage, decimal? Height)
{
    public bool Automatic => Kind != TextPositionKind.Percentage && Height is null;
    // ODF leaves automatic placement and omitted heights to the consumer. Use
    // native automatic alignment where possible; otherwise choose the customary
    // 33% rise / 8% drop and 58% reduced height for nonzero numeric placement.
    private decimal Offset => Kind switch { TextPositionKind.Super => 33m, TextPositionKind.Sub => -8m, _ => Percentage };
    private decimal Scale => Height ?? (Percentage == 0 ? 100m : 58m);
    public bool UsesFontBasis => !Automatic && Offset != 0;
    public bool NeedsFont => !Automatic && (Offset != 0 || Scale != 100m);
    public string Alignment => Kind == TextPositionKind.Super ? "superscript" : "subscript";

    public static OdtTextPosition Parse(string value, ConversionContext context)
    {
        var text = value.AsSpan().Trim(" \t\r\n");
        var split = text.IndexOfAny(" \t\r\n");
        var first = split < 0 ? text : text[..split];
        var second = split < 0 ? ReadOnlySpan<char>.Empty : text[split..].Trim(" \t\r\n");
        if (first.IsEmpty || second.IndexOfAny(" \t\r\n") >= 0) { context.Invalid("Text position requires a position and at most one height percentage."); }
        var kind = first is "super" ? TextPositionKind.Super : first is "sub" ? TextPositionKind.Sub : TextPositionKind.Percentage;
        var percentage = kind == TextPositionKind.Percentage ? Percent(first) : 0m;
        decimal? height = second.IsEmpty ? null : Percent(second);
        if (height is <= 0) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The positioned text height must be positive."); }
        return new(kind, percentage, height);

        decimal Percent(ReadOnlySpan<char> token)
        {
            if (token.Length < 2 || token[^1] != '%' || OdfLexical.SignedDecimal(token[..^1], context.CancellationToken) != DecimalSyntax.Valid)
            { context.Invalid("A text-position component is not a percentage."); }
            if (!decimal.TryParse(token[..^1], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The text-position percentage exceeds native representation bounds."); }
            return number;
        }
    }

    public int ResolveOffset(OdtFontSize basis, ConversionContext context)
    {
        if (Math.Abs(Offset) > (DocxWriter.MaximumBaselineHalfPoints + 1m) * 100m / basis.Value)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The text baseline offset exceeds 22 inches."); }
        return DocxWriter.ValidateBaseline((long)decimal.Round(basis.Value * (Offset / 100m), 0, MidpointRounding.AwayFromZero), context);
    }

    public OdtFontSize ResolveHeight(OdtFontSize basis, ConversionContext context)
    {
        if (Scale > 327600m / basis.Value)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The positioned font height exceeds the native font-size profile."); }
        var value = basis.Value * (Scale / 100m);
        if (value < 2m || value > 3276m)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The positioned font height exceeds the native font-size profile."); }
        return new(value, FontSizeKind.Absolute);
    }
}

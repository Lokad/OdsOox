using System.Numerics;

namespace Lokad.OdsOox;

// ODF orders the components from the content outwards.
internal sealed record OdtDoubleBorderWidths(OdtBorderWidth Inner, OdtBorderWidth Gap, OdtBorderWidth Outer, bool Absolute)
{
    public const string UnmatchedDiagnostic = "The double-border components have no matching native Word preset. An equal double border keeps the combined width within native bounds.";
    public const string PixelDiagnostic = "Pixel-based double-border components require loss permission. The generic border width remains in use.";
    public const string GenericWidthDiagnostic = "The double-border component width is rounded to the supported Word range of 0.25 to 12 points.";

    private const decimal EmusPerEighthPoint = 1587.5m;
    private const int EmusPerTwip = 635;
    private static readonly BigInteger EighthPoint = 15875 * BigInteger.Pow(10, 27);
    private static readonly BigInteger ThreeQuarterPoint = 6 * EighthPoint;
    private static readonly BigInteger OneAndAHalfPoints = 12 * EighthPoint;
    private static readonly OdtDoubleBorderWidths Pixels = new(default, default, default, false);

    private decimal Emus => Inner.Emus + Gap.Emus + Outer.Emus;
    public bool Exact => Inner.Exact && Gap.Exact && Outer.Exact;
    public BigInteger ScaledEmus => Inner.ScaledEmus + Gap.ScaledEmus + Outer.ScaledEmus;
    public decimal UnroundedTwips => Emus / EmusPerTwip;
    public long Twips => (long)decimal.Round(UnroundedTwips, 0, MidpointRounding.AwayFromZero);

    public static OdtDoubleBorderWidths Read(string value, ConversionContext context)
    {
        var tokens = value.Split((char[]?)null, 4, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length != 3) { context.Invalid("Double-border widths require three positive lengths."); }
        Span<OdtBorderWidth> widths = stackalloc OdtBorderWidth[3];
        var absolute = true;
        for (var index = 0; index < widths.Length; index++)
        {
            var token = tokens[index].AsSpan();
            if (token.Length < 3 || token[0] == '-' || token[..^2].IndexOfAnyInRange('1', '9') < 0)
            { context.Invalid("Double-border widths require three positive lengths."); }
            if (OdfDrawingLength.TryReadValue(token, context, out _, out var number, "A double-border component width"))
            {
                widths[index] = new(number, OdfLexical.LengthUnit(token), OdtBorderWidth.IsExact(token[..^2], number));
                continue;
            }
            if (!token.EndsWith("px", StringComparison.Ordinal) ||
                OdfLexical.SignedDecimal(token[..^2], context.CancellationToken) != DecimalSyntax.Valid)
            { context.Invalid("A double-border component length is malformed."); }
            absolute = false;
        }
        return absolute ? new(widths[0], widths[1], widths[2], true) : Pixels;
    }

    public (string Style, int Size, bool Exact) Native(bool reverse)
    {
        if (Exact)
        {
            var inner = Inner.ScaledEmus; var gap = Gap.ScaledEmus; var outer = Outer.ScaledEmus;
            if (reverse) { (inner, outer) = (outer, inner); }
            if (inner == outer && inner == gap && ExactSize(inner) is { } equal) { return ("double", equal, true); }
            var preset = Preset(inner, gap, outer, true) ?? Preset(outer, gap, inner, false);
            if (preset is { } native) { return (native.Style, native.Size, true); }
        }
        var approximation = decimal.Round(Emus / (3 * EmusPerEighthPoint), 0, MidpointRounding.AwayFromZero);
        return ("double", (int)Math.Clamp(approximation, 2, 96), false);
    }

    private static (string Style, int Size)? Preset(BigInteger thin, BigInteger gap, BigInteger thick, bool outward)
    {
        if (thin == ThreeQuarterPoint && gap == ThreeQuarterPoint && ExactSize(thick) is { } small)
        { return (outward ? "thinThickSmallGap" : "thickThinSmallGap", small); }
        if (thin == gap && thick == 2 * thin && ExactSize(thick) is { } medium)
        { return (outward ? "thinThickMediumGap" : "thickThinMediumGap", medium); }
        if (thin == ThreeQuarterPoint && thick == OneAndAHalfPoints && ExactSize(gap) is { } large)
        { return (outward ? "thinThickLargeGap" : "thickThinLargeGap", large); }
        return null;
    }

    private static int? ExactSize(BigInteger width)
    {
        var units = BigInteger.DivRem(width, EighthPoint, out var remainder);
        return units >= 2 && units <= 96 && remainder.IsZero ? (int)units : null;
    }
}

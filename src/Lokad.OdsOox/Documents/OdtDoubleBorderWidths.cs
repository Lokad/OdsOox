namespace Lokad.OdsOox;

// ODF orders the components from the content outwards.
internal readonly record struct OdtDoubleBorderWidths(decimal Inner, decimal Gap, decimal Outer, bool Absolute)
{
    private const decimal EmusPerEighthPoint = 1587.5m;
    private const decimal ThreeQuarterPoint = 6 * EmusPerEighthPoint;
    private const decimal OneAndAHalfPoints = 12 * EmusPerEighthPoint;
    private const int EmusPerTwip = 635;

    public long Twips => (long)decimal.Round((Inner + Gap + Outer) / EmusPerTwip, 0, MidpointRounding.AwayFromZero);

    public static OdtDoubleBorderWidths Read(string value, ConversionContext context)
    {
        var tokens = value.Split((char[]?)null, 4, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length != 3) { context.Invalid("Double-border widths require three positive lengths."); }
        Span<decimal> widths = stackalloc decimal[3];
        var absolute = true;
        for (var index = 0; index < widths.Length; index++)
        {
            var token = tokens[index].AsSpan();
            if (token.Length < 3 || token[0] == '-' || token[..^2].IndexOfAnyInRange('1', '9') < 0)
            { context.Invalid("Double-border widths require three positive lengths."); }
            if (OdfDrawingLength.TryReadValue(token, context, out widths[index], "A double-border component width")) { continue; }
            if (!token.EndsWith("px", StringComparison.Ordinal) ||
                OdfLexical.SignedDecimal(token[..^2], context.CancellationToken) != DecimalSyntax.Valid)
            { context.Invalid("A double-border component length is malformed."); }
            absolute = false;
        }
        return new(widths[0], widths[1], widths[2], absolute);
    }

    public (string Style, int Size, bool Exact) Native()
    {
        if (Inner == Outer && Inner == Gap && ExactSize(Inner) is { } equal) { return ("double", equal, true); }
        var outward = Preset(Inner, Gap, Outer, true);
        if (outward is { } native) { return (native.Style, native.Size, true); }
        var inward = Preset(Outer, Gap, Inner, false);
        if (inward is { } reversed) { return (reversed.Style, reversed.Size, true); }
        var approximation = decimal.Round((Inner + Gap + Outer) / (3 * EmusPerEighthPoint), 0, MidpointRounding.AwayFromZero);
        return ("double", (int)Math.Clamp(approximation, 2, 96), false);
    }

    private static (string Style, int Size)? Preset(decimal thin, decimal gap, decimal thick, bool outward)
    {
        if (thin == ThreeQuarterPoint && gap == ThreeQuarterPoint && ExactSize(thick) is { } small)
        { return (outward ? "thinThickSmallGap" : "thickThinSmallGap", small); }
        if (thin == gap && thick == 2 * thin && ExactSize(thick) is { } medium)
        { return (outward ? "thinThickMediumGap" : "thickThinMediumGap", medium); }
        if (thin == ThreeQuarterPoint && thick == OneAndAHalfPoints && ExactSize(gap) is { } large)
        { return (outward ? "thinThickLargeGap" : "thickThinLargeGap", large); }
        return null;
    }

    private static int? ExactSize(decimal width)
    {
        var units = width / EmusPerEighthPoint;
        return units is >= 2 and <= 96 && decimal.Truncate(units) == units ? (int)units : null;
    }
}

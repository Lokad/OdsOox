namespace Lokad.OdsOox;

internal enum FontSizeKind { Absolute, Percentage, Offset }

// Absolute values and offsets retain fractional half-points until native output.
// Relative expressions exist only in unprepared common-style patches.
internal readonly record struct OdtFontSize(decimal Value, FontSizeKind Kind)
{
    public bool Relative => Kind != FontSizeKind.Absolute;
    public int HalfPoints => Kind == FontSizeKind.Absolute
        ? (int)decimal.Round(Value, 0, MidpointRounding.AwayFromZero)
        : throw new InvalidOperationException("An unresolved font size reached native output.");

    public OdtFontSize? Resolve(OdtFontSize? parent, ConversionContext context)
    {
        if (!Relative) { return this; }
        var basis = parent?.Value ?? 24m;
        // Bound multiplication before evaluating it. Native rounding happens only
        // on output, after every parent-dependent operation has completed.
        if (Kind == FontSizeKind.Percentage && Value > 327600m / basis)
        { context.Unsupported("The resolved font size exceeds the DOCX profile."); return null; }
        return Absolute(Kind == FontSizeKind.Percentage ? basis * (Value / 100m) : basis + Value, context);
    }

    public static OdtFontSize? Absolute(decimal halfPoints, ConversionContext context)
    {
        if (halfPoints < 2 || halfPoints > 3276)
        { context.Unsupported("This font size exceeds the DOCX profile."); return null; }
        return new(halfPoints, FontSizeKind.Absolute);
    }
}

namespace Lokad.OdsOox;

internal readonly record struct WordTextShadow(string Color, int Distance, int Direction, int Blur);

internal readonly record struct OdtTextShadow(bool Active, string? Color, long Distance, long Direction, long Blur,
    bool Multiple, bool Relative, bool ProfileColor)
{
    private const long MaximumNativeCoordinate = 2147483646;

    public static OdtTextShadow Read(string value, ConversionContext context)
    {
        var source = OdfShadow.Read(value, "text shadow", context);
        if (!source.Active) { return default; }
        var (distance, direction) = DrawingShadow.PolarOffset(source.X, source.Y);
        var blur = (long)decimal.Round(source.Blur, 0, MidpointRounding.AwayFromZero);
        return new(true, source.Color, distance, direction, blur, source.Multiple, source.Relative, source.ProfileColor);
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
}

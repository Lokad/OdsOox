namespace Lokad.OdsOox;

// One state per authored candidate, retained by its style's existing reservation.
// The original warning depends on whether a qualifying picture actually reaches XML.
internal sealed class RasterWatermark(string part, string source, string fallback)
{
    private long uses;
    private long approximations;

    public void ObserveUse() => uses++;
    public void RecordEmission(ref bool emitted)
    {
        if (emitted) { return; }
        emitted = true;
        approximations++;
    }

    public void Report(ConversionContext context)
    {
        var message = approximations == 0 ? fallback : approximations < uses
            ? "Exact raster watermark behavior has no native mapping. Lossy conversion approximates the watermark on qualified pictures using brightness and contrast, and omits the effect on other uses of this style."
            : "Exact raster watermark behavior has no native mapping. Lossy conversion approximates the watermark using brightness and contrast.";
        var original = (context.Part, context.Sheet, context.Cell);
        context.Part = part;
        context.Sheet = null;
        context.Cell = null;
        try { context.Unsupported(message + source); }
        finally { (context.Part, context.Sheet, context.Cell) = original; }
    }
}

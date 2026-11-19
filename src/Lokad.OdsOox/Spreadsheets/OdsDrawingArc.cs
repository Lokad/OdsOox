namespace Lokad.OdsOox;

// Clockwise ellipse parameters in native 1/60000-degree units, with reversed
// endpoints to retain ODF's counterclockwise contour. Polar angles depend on size.
internal readonly record struct DrawingArc(int Start, int End);

internal static class OdsDrawingArc
{
    public static DrawingArc? Read(string kind, string? start, string? end, ConversionContext context)
    {
        var first = start is null ? (double?)null : Angle(start);
        var last = end is null ? (double?)null : Angle(end);
        if (kind == "full") { return null; }
        if (first is null || last is null)
        { context.Unsupported("Partial circle or ellipse geometry requires explicit start and end angles; the whole shape is omitted."); return null; }
        var nativeStart = Round(last.Value); var nativeEnd = Round(first.Value);
        if (nativeStart == nativeEnd && first != last)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Distinct arc endpoints collapse at native angular precision."); }
        return new(nativeStart, nativeEnd);

        double Angle(string source)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!OdfLexical.TryAngle(source.AsSpan().Trim(" \t\r\n"), out var number, out var period))
            { context.Invalid("A circle or ellipse angle is malformed."); }
            // Reduce before scaling to keep every finite source angle in range.
            var clockwise = -(number % period) / period * 21600000;
            return clockwise < 0 ? clockwise + 21600000 : clockwise;
        }
        static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero) % 21600000;
    }
}

using System.Globalization;

namespace Lokad.OdsOox;

internal sealed record OdtPictureContour(string Points, long X, long Y, long Width, long Height,
    decimal ContourWidth, decimal ContourHeight, bool PixelWidth, bool PixelHeight, bool Recreate)
{
    private const int WordGrid = 21600;
    private const decimal GridUpperBound = (WordGrid + 0.5m) / WordGrid;
    private const string Draw = OdtGraphicStyleReader.Draw;
    private const string Svg = OdtGraphicStyleReader.Svg;
    private const string Whitespace = " \t\r\n";

    public static OdtPictureContour Read(XmlPart xml, ConversionContext context)
    {
        var reader = xml.Reader;
        var points = reader.GetAttribute("points", Draw);
        if (points is null) { context.Invalid("A picture contour requires polygon points."); }
        var view = reader.GetAttribute("viewBox", Svg).AsSpan().Trim(Whitespace);
        var x = Integer(OdfDrawingCoordinates.Take(ref view), context);
        var y = Integer(OdfDrawingCoordinates.Take(ref view), context);
        var width = Integer(OdfDrawingCoordinates.Take(ref view), context);
        var height = Integer(OdfDrawingCoordinates.Take(ref view), context);
        if (!view.IsEmpty || width <= 0 || height <= 0) { context.Invalid("A picture contour view box requires two positive extents."); }
        var contourWidth = ReadSize(reader.GetAttribute("width", Svg), context, out var pixelWidth);
        var contourHeight = ReadSize(reader.GetAttribute("height", Svg), context, out var pixelHeight);
        var recreate = false;
        if (reader.GetAttribute("recreate-on-edit", Draw) is { } value && !OdfLexical.TryBoolean(value.AsSpan().Trim(Whitespace), out recreate))
        { context.Invalid("A picture contour recreation flag is invalid."); }
        xml.CheckAttributes((Draw, "points"), (Draw, "recreate-on-edit"), (Svg, "viewBox"), (Svg, "width"), (Svg, "height"));
        return new(points, x, y, width, height, contourWidth, contourHeight, pixelWidth, pixelHeight, recreate);
    }

    public IReadOnlyList<WordWrapPoint>? Resolve(ImageMetrics metrics, bool eligible, Action<long> admit, ConversionContext context)
    {
        var supported = eligible && !Recreate && PixelWidth == PixelHeight && (PixelWidth || metrics.HasPhysicalDensity);
        var imageWidth = supported ? PixelWidth ? metrics.Width : PhysicalCanvas(metrics.Width, metrics.DpiX) : 0;
        var imageHeight = supported ? PixelHeight ? metrics.Height : PhysicalCanvas(metrics.Height, metrics.DpiY) : 0;
        supported &= imageWidth > 0 && imageHeight > 0;
        var horizontal = supported ? ContourWidth / imageWidth : 0;
        var vertical = supported ? ContourHeight / imageHeight : 0;
        var coordinates = Points.AsSpan().Trim(Whitespace);
        var polygon = new List<WordWrapPoint>();
        var count = 0;
        long area = 0;
        while (!coordinates.IsEmpty)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var item = OdfDrawingCoordinates.Take(ref coordinates);
            var comma = item.IndexOf(',');
            if (comma < 0) { context.Invalid("A contour point requires comma-separated coordinates."); }
            var x = Integer(item[..comma], context);
            var y = Integer(item[(comma + 1)..], context);
            count++;
            if (!supported) { continue; }
            var dx = (decimal)x - X;
            var dy = (decimal)y - Y;
            if (dx < 0 || dx > Width || dy < 0 || dy > Height)
            { supported = false; continue; }
            var fx = dx / Width * horizontal;
            var fy = dy / Height * vertical;
            // Only points representable within the original bitmap are mapped.
            if (fx >= GridUpperBound || fy >= GridUpperBound)
            { supported = false; continue; }
            var point = new WordWrapPoint(Round(fx), Round(fy));
            if (polygon.Count > 0 && polygon[^1] == point)
            { supported = false; continue; }
            Append(point);
        }
        if (count < 3) { context.Invalid("A picture contour requires at least three points."); }
        if (!supported || polygon.Count < 3) { return null; }
        if (polygon[^1] != polygon[0]) { Append(polygon[0]); }
        return polygon.Count >= 4 && area != 0 ? polygon : null;

        void Append(WordWrapPoint point)
        {
            if (polygon.Count == polygon.Capacity)
            {
                var capacity = Math.Max(4, checked(polygon.Capacity * 2));
                admit(capacity * 16L);
                polygon.Capacity = capacity;
            }
            if (polygon.Count > 0)
            {
                var previous = polygon[^1];
                area += (long)previous.X * point.Y - (long)previous.Y * point.X;
            }
            polygon.Add(point);
        }
        static int Round(decimal fraction) => (int)decimal.Round(fraction * WordGrid, 0, MidpointRounding.AwayFromZero);
    }

    private static decimal ReadSize(string? text, ConversionContext context, out bool pixels)
    {
        var token = text.AsSpan().Trim(Whitespace);
        pixels = token.EndsWith("px", StringComparison.Ordinal);
        const string subject = "A picture contour dimension";
        decimal size;
        if (pixels)
        {
            var number = token[..^2];
            if (OdfLexical.SignedDecimal(number, context.CancellationToken) != DecimalSyntax.Valid) { context.Invalid(subject + " is malformed."); }
            if (!decimal.TryParse(number, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out size)
                || size > long.MaxValue)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, subject + " exceeds the supported range."); }
        }
        else if (!OdfDrawingLength.TryReadValue(token, context, out size, subject))
        { context.Invalid(subject + " requires a physical or pixel length."); }
        if (size <= 0) { context.Invalid(subject + " must be positive."); }
        return pixels ? size : RoundPhysical(size / 360m);
    }

    private static long Integer(ReadOnlySpan<char> token, ConversionContext context)
        => OdfDrawingCoordinates.Integer(token, "A picture contour coordinate is malformed.", "A picture contour coordinate exceeds the supported range.", context);

    // Physical contours in Writer use the preferred image's hundredth-millimetre canvas.
    private static decimal PhysicalCanvas(uint pixels, decimal dpi)
        => RoundPhysical(pixels * 2540m / dpi);

    private static decimal RoundPhysical(decimal value)
        => decimal.Round(value, 0, MidpointRounding.AwayFromZero);
}

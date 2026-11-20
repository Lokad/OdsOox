namespace Lokad.OdsOox;

internal readonly record struct ImageCrop(int Left, int Top, int Right, int Bottom);

internal readonly record struct OdfImageCrop(decimal Left, decimal Top, decimal Right, decimal Bottom)
{
    public bool IsEmpty => this == default;

    public static OdfImageCrop Read(string value, ConversionContext context)
    {
        const string whitespace = " \t\r\n";
        var text = value.AsSpan().Trim(whitespace);
        if (text is "auto") { return default; }
        if (!text.StartsWith("rect(", StringComparison.Ordinal) || text[^1] != ')')
        { context.Invalid("An image crop requires auto or a rect of four edges."); }

        text = text[5..^1];
        Span<Range> edges = stackalloc Range[5];
        var count = text.Contains(',')
            ? text.Split(edges, ',', StringSplitOptions.TrimEntries)
            : text.SplitAny(edges, whitespace, StringSplitOptions.RemoveEmptyEntries);
        if (count != 4) { context.Invalid("An image crop rect requires four edges."); }
        return new(ReadEdge(text[edges[3]]), ReadEdge(text[edges[0]]), ReadEdge(text[edges[1]]), ReadEdge(text[edges[2]]));

        decimal ReadEdge(ReadOnlySpan<char> edge)
        {
            if (edge is "auto" or "0") { return 0; }
            if (OdfDrawingLength.TryReadValue(edge, context, out var length, "An image crop edge")) { return length; }
            context.Invalid("Each image crop edge requires auto or an absolute length.");
            return 0;
        }
    }

    public ImageCrop? Resolve(ImageContent image, ref decimal width, ref decimal height, ConversionContext context)
    {
        if (IsEmpty) { return null; }
        if (image.Svg is not null || image.Metrics is not { HasPhysicalDensity: true, HasExif: false })
        {
            context.Unsupported("Image cropping requires a raster with explicit physical density and no EXIF metadata. The picture is retained without its crop.");
            return null;
        }

        // ODF offsets use the original physical image size. DrawingML offsets
        // are signed fractions of the original raster regardless of frame size.
        var left = Percentage(Left, width);
        var right = Percentage(Right, width);
        var top = Percentage(Top, height);
        var bottom = Percentage(Bottom, height);
        if (!Visible(Left, Right, width) || !Visible(Top, Bottom, height)
            || !Visible(left, right, 100000) || !Visible(top, bottom, 100000))
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                "An image crop must retain a nonempty rectangle of the original picture in the native drawing.");
        }
        width -= Left + Right;
        height -= Top + Bottom;
        var result = new ImageCrop(left, top, right, bottom);
        return result == default ? null : result;

        static bool Visible(decimal before, decimal after, decimal extent)
            => Math.Max(0, before) + Math.Max(0, after) < extent;

        int Percentage(decimal inset, decimal extent)
        {
            var scaled = decimal.Round(inset * 100000m / extent, 0, MidpointRounding.AwayFromZero);
            if (scaled is < int.MinValue or > int.MaxValue)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                    "An image crop exceeds the native percentage range.");
            }
            return (int)scaled;
        }
    }
}

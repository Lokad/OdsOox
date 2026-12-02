using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record TextBoxContent(int Width, int Height, WordPrimitive Shape, FrameRelativePictures? Pictures);
internal readonly record struct TextBoxBlocks(bool Multiple, bool HasTable, bool HasLineBreak);
internal readonly record struct TextBoxWidth(int Available, bool CanFitText, bool ExpandForMultipleParagraphs);
internal enum TextBoxLineInheritance { None, Floating, InlinePairedMargins }

internal static class OdtTextBoxReader
{
    public static async Task<TextBoxContent?> ReadAsync(XmlPart xml, GraphicFormat format, int? width, int? height,
        TextBoxWidth widthPolicy, bool grouped, bool inline, WordTextBoxLink? link, bool repeated,
        bool canPlacePictures, TextBoxLineInheritance lineInheritance, FramePictureAnchor? detachedAnchor,
        Func<XmlPart, XmlWriter, WordStyleFormat, FrameRelativePictures?, TextBoxLineInheritance, Task<TextBoxBlocks>> writeStory,
        Action<long> admit, ConversionContext context)
    {
        const string Fo = OdtStyleReader.Fo;
        const string Draw = OdtGraphicStyleReader.Draw;
        const int Point = 12700;
        const int DefaultHorizontalInset = 91440;
        const int DefaultVerticalInset = 45720;
        var reader = xml.Reader;
        var chainNext = reader.GetAttribute("chain-next-name", Draw);
        var unlinked = link is null && !repeated && chainNext is null;
        var inheritsNamedLine = lineInheritance != TextBoxLineInheritance.None && unlinked && width is > 0 && height is > 0
            && reader.GetAttribute("min-height", Fo) is null && reader.GetAttribute("max-height", Fo) is null
            && reader.GetAttribute("min-width", Fo) is null && reader.GetAttribute("max-width", Fo) is null
            ? lineInheritance : TextBoxLineInheritance.None;
        // A Word run raise for this Writer top/baseline frame changes the surrounding text baseline.
        if (inheritsNamedLine == TextBoxLineInheritance.InlinePairedMargins && format.Vertical == "top")
        { format = format with { Vertical = "bottom" }; }
        if (format.ImageCrop is { IsEmpty: false }) { xml.Unsupported("Cropping a text frame has no qualified native mapping and is omitted."); }
        var minHeight = Length("min-height");
        var maxHeight = Length("max-height");
        var minWidth = Length("min-width");
        var maxWidth = Length("max-width");
        var sizing = minHeight is not null || height is null ? WordTextBoxSizing.FitHeight : WordTextBoxSizing.Fixed;
        var initialHeight = minHeight ?? height ?? 0;
        if (minHeight is { } minimum && maxHeight is { } maximum)
        {
            if (maximum < minimum) { context.Invalid("A text frame maximum height is below its minimum height."); }
            if (maximum == minimum) { sizing = WordTextBoxSizing.Fixed; }
        }
        if (maxHeight is not null && sizing == WordTextBoxSizing.FitHeight)
        { xml.Unsupported("A text frame height cap has no native fit-to-content mapping and is omitted."); }
        if (sizing == WordTextBoxSizing.FitHeight && minHeight > 0)
        { xml.Unsupported("A positive minimum text frame height is retained as the initial height without a persistent lower bound."); }

        if (minWidth is { } min && maxWidth is { } max && min > max)
        { context.Invalid("A text frame maximum width is below its minimum width."); }
        if (minWidth is > 0 && minWidth == maxWidth)
        { width = minWidth; minWidth = maxWidth = null; }
        var widthless = width is not > 0;
        var variableWidth = widthless || minWidth is not null || maxWidth is not null;
        var fitWidth = widthless && minWidth is null or 0 && maxWidth is null && format.Shape.Wrap == false
            && !grouped && link is null && widthPolicy.CanFitText;
        long padding = 0;
        int resolvedWidth;
        if (variableWidth)
        {
            padding = (format.Shape.Left ?? DefaultHorizontalInset) + (format.Shape.Right ?? DefaultHorizontalInset);
            if (fitWidth)
            {
                resolvedWidth = SeedExtent(0, padding);
            }
            else
            {
                xml.Unsupported("This automatic or bounded text frame width has no qualified native mapping. Lossy conversion retains an editable frame at a fixed width.");
                var fallback = width is > 0 ? width.Value : widthPolicy.Available + padding;
                resolvedWidth = (int)Math.Clamp(fallback, Math.Max(1, minWidth ?? 1), maxWidth is > 0 ? maxWidth.Value : int.MaxValue);
            }
        }
        else { resolvedWidth = width.GetValueOrDefault(); }
        if (grouped && sizing == WordTextBoxSizing.FitHeight)
        {
            xml.Unsupported("An automatically sized grouped text frame requires a fixed fallback height.");
            if (initialHeight == 0 && !variableWidth) { await xml.SkipElementAsync().ConfigureAwait(false); return null; }
            if (initialHeight == 0) { initialHeight = SeedHeight(); }
            sizing = WordTextBoxSizing.Fixed;
        }
        if (inline && sizing == WordTextBoxSizing.FitHeight && format.Vertical is not (null or "bottom"))
        {
            xml.Unsupported("An inline text frame with dynamic height requires bottom baseline alignment in the native format.");
            format = format with { Vertical = "bottom" };
        }
        // Word can discard insets and clip glyphs if an initial auto-fit extent is smaller than its padding.
        if (sizing == WordTextBoxSizing.FitHeight && (variableWidth || initialHeight == 0)) { initialHeight = SeedHeight(); }
        if (!variableWidth) { PreserveWidth(); }
        else if (!fitWidth) { SetWrap(true); }
        if (format.ImageOpacity is not (null or 100000) || format.FlipHorizontal == true || format.FlipVertical == true)
        { xml.Unsupported("Image opacity or mirrors on a text frame have no qualified mapping and are omitted."); }
        var radius = reader.GetAttribute("corner-radius", Draw) is { } rawRadius ? OdfDrawingLength.Read(rawRadius, false, context) : null;
        if (link is null && !repeated && chainNext is not null)
        { xml.Unsupported("This text frame chain has no qualified native binding; frame stories are retained independently."); }
        xml.CheckAttributes((Fo, "min-height"), (Fo, "max-height"), (Fo, "min-width"), (Fo, "max-width"),
            (Draw, "corner-radius"), (Draw, "chain-next-name"));

        format = ResolvePaint(format, xml, out var unresolvedDrawingStrokeInset);
        var shadow = format.Shadow.Resolve(context);
        if (link is { Sequence: > 0 })
        {
            await xml.SkipElementAsync().ConfigureAwait(false);
            return Frame(null, null);
        }
        FrameRelativePictures? pictures = null;
        var label = new XmlSnapshotBuffer(context, capacity => admit(checked(32768L + capacity * 2L + (pictures?.Bytes ?? 0))),
            "An editable text frame story exceeds managed buffer capacity.");
        admit(32768);
        if (canPlacePictures && !grouped && !inline && !variableWidth && sizing == WordTextBoxSizing.Fixed
            && initialHeight > 0 && format.Wrap == "run-through" && unlinked)
        {
            var known = format.PaddingKnown;
            var shape = format.Shape;
            var borders = format.Borders;
            var insets = new FrameSides<long>(
                ContentInset(shape.Left, known.Left, borders.Left), ContentInset(shape.Right, known.Right, borders.Right),
                ContentInset(shape.Top, known.Top, borders.Top), ContentInset(shape.Bottom, known.Bottom, borders.Bottom));
            pictures = new(resolvedWidth, initialHeight, insets, format.Behind == true, detachedAnchor,
                bytes => admit(checked(32768L + label.Capacity * 2L + bytes)));
        }
        try
        {
            await using var writer = XmlWriter.Create(label, new XmlWriterSettings
            {
                Async = true, Encoding = new UTF8Encoding(false), CloseOutput = false, ConformanceLevel = ConformanceLevel.Fragment,
                NewLineHandling = NewLineHandling.Entitize, OmitXmlDeclaration = true
            });
            try
            {
                var blocks = await writeStory(xml, writer, format.LabelStyle, pictures, inheritsNamedLine).ConfigureAwait(false);
                if (fitWidth)
                {
                    var expand = widthPolicy.ExpandForMultipleParagraphs && blocks.Multiple;
                    if (blocks.HasTable)
                    { xml.Unsupported("A table inside an automatic-width text frame has no qualified native sizing. Lossy conversion preserves the table in an editable frame at a fixed width."); }
                    else if (blocks.HasLineBreak && !expand)
                    { xml.Unsupported("Word can widen an automatic-width text frame containing a line break to the available width. Lossy conversion keeps the authored break in a fixed-width wrapping frame."); }
                    else if (widthPolicy.ExpandForMultipleParagraphs)
                    { xml.Unsupported("FrameAutowidthWithMorePara changes width as the paragraph count changes. Lossy conversion keeps the frame editable and sizes it for its current content."); }
                    if (blocks.HasTable || blocks.HasLineBreak || expand)
                    {
                        resolvedWidth = (int)Math.Clamp(widthPolicy.Available + padding, 1, int.MaxValue);
                        SetWrap(true);
                    }
                    else
                    {
                        sizing = sizing == WordTextBoxSizing.FitHeight ? WordTextBoxSizing.FitText : WordTextBoxSizing.FitWidth;
                    }
                }
                await writer.FlushAsync().ConfigureAwait(false);
            }
            catch { label.Abort(); throw; }
            return Frame(label, pictures is { Bytes: > 0 } ? pictures : null);
        }
        catch { pictures?.Dispose(); throw; }

        long? ContentInset(long? padding, bool? paddingKnown, FrameBorder? border)
            => unresolvedDrawingStrokeInset || paddingKnown == false ? null : (padding ?? 0) + (border is { } side ? side.Width : 0);

        TextBoxContent Frame(XmlSnapshotBuffer? content, FrameRelativePictures? members) => new(resolvedWidth, initialHeight,
            new WordPrimitive("rect", radius, format, shadow, false, false, content) { TextBoxSizing = sizing, TextBoxLink = link }, members);

        int SeedHeight() => SeedExtent(initialHeight, (format.Shape.Top ?? DefaultVerticalInset) + (format.Shape.Bottom ?? DefaultVerticalInset));

        void SetWrap(bool wrap) => format = format with { Shape = format.Shape with { Wrap = wrap } };

        int SeedExtent(int extent, long insets)
        {
            if (insets + Point > int.MaxValue)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The initial text frame extent cannot enclose its insets."); }
            return Math.Max(Math.Max(extent, (int)(insets + Point)), 24 * Point);
        }

        void PreserveWidth()
            => format = format.PreserveWordTextWidth(xml, sizing == WordTextBoxSizing.FitHeight
                ? "A fixed-width growing text frame uses native wrapping to keep its width."
                : "Nonwrapping text can resize a fixed text frame in Word. Lossy conversion retains the authored frame width and allows text to wrap.");

        int? Length(string attribute)
        {
            if (reader.GetAttribute(attribute, Fo) is not { } value) { return null; }
            if (OdfDrawingLength.Read(value, false, context) is not { } emu) { return null; }
            if (emu > int.MaxValue)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Text frame geometry exceeds the native coordinate range."); }
            return (int)emu;
        }
    }

    public static bool HasFixedBounds(XmlReader reader, string? width, string? height, ConversionContext context)
        => FixedAxis(reader, width, "min-width", "max-width", context) && FixedAxis(reader, height, "min-height", "max-height", context);

    private static bool FixedAxis(XmlReader reader, string? extent, string minimum, string maximum, ConversionContext context)
    {
        var lower = reader.GetAttribute(minimum, OdtStyleReader.Fo);
        var upper = reader.GetAttribute(maximum, OdtStyleReader.Fo);
        if (lower is null && upper is null) { return TryExtent(extent, context, out _); }
        return TryExtent(lower, context, out var min) && TryExtent(upper, context, out var max) && min == max;
    }

    private static bool TryExtent(string? source, ConversionContext context, out decimal units)
    {
        units = 0;
        if (source is null || !OdfDrawingLength.TryReadValue(source, context, out var raw) || raw is <= 0 or > int.MaxValue) { return false; }
        units = decimal.Round(raw, 0, MidpointRounding.AwayFromZero);
        return units > 0;
    }

    private static GraphicFormat ResolvePaint(GraphicFormat format, XmlPart xml, out bool unresolvedDrawingStrokeInset)
    {
        var paint = format.Shape;
        unresolvedDrawingStrokeInset = paint.Stroke is not (null or "none");
        if (paint.Fill is null && format.Background is { } background and not "transparent")
        { paint = paint with { Fill = "solid", FillColor = background }; }
        var borders = format.Borders;
        if (format.HasVisibleBorder)
        {
            if (borders.Left is { Color: not null } uniform && uniform == borders.Right && uniform == borders.Top && uniform == borders.Bottom)
            {
                if (unresolvedDrawingStrokeInset)
                { xml.Unsupported("A simultaneous text frame border and drawing stroke have no qualified combined mapping; the frame border is retained."); }
                paint = paint with { Stroke = "solid", StrokeWidth = uniform.Width, StrokeColor = uniform.Color };
                unresolvedDrawingStrokeInset = false;
            }
            else
            { xml.Unsupported("Unequal text frame borders have no native rectangular outline mapping and are omitted."); }
        }
        if (paint.Fill == "solid" && paint.FillColor is null || paint.Stroke == "solid" && paint.StrokeColor is null)
        { xml.Unsupported("A text frame uses an unspecified paint color; the unresolved paint is omitted."); }
        return format with { Shape = paint };
    }
}

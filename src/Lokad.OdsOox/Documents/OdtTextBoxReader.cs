using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record TextBoxContent(int Width, int Height, WordPrimitive Shape);

internal static class OdtTextBoxReader
{
    public static async Task<TextBoxContent?> ReadAsync(XmlPart xml, GraphicFormat format, int? width, int? height,
        bool grouped, bool inline, WordTextBoxLink? link, bool repeated, Func<XmlPart, XmlWriter, WordStyleFormat, Task> writeStory,
        Action<long> admit, ConversionContext context)
    {
        const string Fo = OdtStyleReader.Fo;
        const string Draw = OdtGraphicStyleReader.Draw;
        var reader = xml.Reader;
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
        if (minWidth is not null || maxWidth is not null)
        {
            if (minWidth is { } lower && maxWidth == lower) { width = lower; }
            else
            {
                xml.Unsupported("Variable or bounded text frame width has no qualified native mapping; an available physical width is retained.");
                width = minWidth is > 0 ? minWidth : width;
            }
        }
        if (width is not > 0)
        {
            xml.Unsupported("A text frame requires a positive physical width and is omitted.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            return null;
        }
        var resolvedWidth = width.Value;
        if (grouped && sizing == WordTextBoxSizing.FitHeight)
        {
            xml.Unsupported("An automatically sized grouped text frame requires a fixed fallback height.");
            if (initialHeight == 0) { await xml.SkipElementAsync().ConfigureAwait(false); return null; }
            sizing = WordTextBoxSizing.Fixed;
        }
        if (inline && sizing == WordTextBoxSizing.FitHeight && format.Vertical is not (null or "bottom"))
        {
            xml.Unsupported("An inline text frame with dynamic height requires bottom baseline alignment in the native format.");
            format = format with { Vertical = "bottom" };
        }
        format = format.PreserveWordTextWidth(xml, sizing == WordTextBoxSizing.FitHeight
            ? "A fixed-width growing text frame uses native wrapping to keep its width."
            : "Nonwrapping text can resize a fixed text frame in Word. Lossy conversion retains the authored frame width and allows text to wrap.");
        if (format.ImageOpacity is not (null or 100000) || format.FlipHorizontal == true || format.FlipVertical == true)
        { xml.Unsupported("Image opacity or mirrors on a text frame have no qualified mapping and are omitted."); }
        var radius = reader.GetAttribute("corner-radius", Draw) is { } rawRadius ? OdfDrawingLength.Read(rawRadius, false, context) : null;
        if (link is null && !repeated && reader.GetAttribute("chain-next-name", Draw) is not null)
        { xml.Unsupported("This text frame chain has no qualified native binding; frame stories are retained independently."); }
        xml.CheckAttributes((Fo, "min-height"), (Fo, "max-height"), (Fo, "min-width"), (Fo, "max-width"),
            (Draw, "corner-radius"), (Draw, "chain-next-name"));

        format = ResolvePaint(format, xml);
        var shadow = format.Shadow.Resolve(context);
        if (link is { Sequence: > 0 })
        {
            await xml.SkipElementAsync().ConfigureAwait(false);
            return Frame(null);
        }
        var label = new XmlSnapshotBuffer(context, (capacity) => admit(checked(32768L + capacity * 2L)),
            "An editable text frame story exceeds managed buffer capacity.");
        admit(32768);
        await using var writer = XmlWriter.Create(label, new XmlWriterSettings
        {
            Async = true, Encoding = new UTF8Encoding(false), CloseOutput = false, ConformanceLevel = ConformanceLevel.Fragment,
            NewLineHandling = NewLineHandling.Entitize, OmitXmlDeclaration = true
        });
        try
        {
            await writeStory(xml, writer, format.LabelStyle).ConfigureAwait(false);
            await writer.FlushAsync().ConfigureAwait(false);
        }
        catch { label.Abort(); throw; }
        return Frame(label);

        TextBoxContent Frame(XmlSnapshotBuffer? content) => new(resolvedWidth, initialHeight,
            new WordPrimitive("rect", radius, format, shadow, false, false, content) { TextBoxSizing = sizing, TextBoxLink = link });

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

    private static GraphicFormat ResolvePaint(GraphicFormat format, XmlPart xml)
    {
        var paint = format.Shape;
        if (paint.Fill is null && format.Background is { } background and not "transparent")
        { paint = paint with { Fill = "solid", FillColor = background }; }
        var borders = format.Borders;
        if (borders.Visible)
        {
            if (borders.Left is { Color: not null } uniform && uniform == borders.Right && uniform == borders.Top && uniform == borders.Bottom)
            {
                if (paint.Stroke is not (null or "none"))
                { xml.Unsupported("A simultaneous text frame border and drawing stroke have no qualified combined mapping; the frame border is retained."); }
                paint = paint with { Stroke = "solid", StrokeWidth = uniform.Width, StrokeColor = uniform.Color };
            }
            else
            { xml.Unsupported("Unequal text frame borders have no native rectangular outline mapping and are omitted."); }
        }
        if (paint.Fill == "solid" && paint.FillColor is null || paint.Stroke == "solid" && paint.StrokeColor is null)
        { xml.Unsupported("A text frame uses an unspecified paint color; the unresolved paint is omitted."); }
        return format with { Shape = paint };
    }
}

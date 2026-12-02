using System.Xml;

namespace Lokad.OdsOox;

internal sealed class ShapeUnderlinePlan(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Office = OdfPackage.Office;
    private const string Style = OdsStyleReader.Style;
    private const string Text = OdfPackage.Text;
    private const string Table = OdfPackage.Table;
    private const string Draw = OdsDrawingReader.Draw;
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private Dictionary<string, StyleUse>? spans;
    private Dictionary<(StyleFamily Family, string Name), StyleUse>? frameStyles;
    private IMemoryReservation? memory;
    private bool automaticStyles;
    private bool body;
    private string? styleName;
    private StyleFamily? styleFamily;
    private int shapePath;
    private StyleUse? enclosingSpan;
    private StyleUse? frameGraphic, frameDefault, frameParagraph;
    private bool textBox, paragraph, hasText, unsupportedFrame;
    public bool WaitingForFrameText { get; private set; }

    public bool Observe(XmlReader reader)
    {
        var (ns, local, depth) = (reader.NamespaceURI, reader.LocalName, reader.Depth);
        if (!body)
        {
            if (depth == 1)
            {
                automaticStyles = (ns, local) == (Office, "automatic-styles");
                body = (ns, local) == (Office, "body");
                if (body && spans is null && frameStyles is null) { return true; }
            }
            else if (automaticStyles && depth == 2)
            {
                var hasParent = reader.GetAttribute("parent-style-name", Style) is not null;
                styleFamily = (ns, local) != (Style, "style") ? null : reader.GetAttribute("family", Style) switch
                {
                    "text" when !hasParent => StyleFamily.Text,
                    "paragraph" when !hasParent => StyleFamily.Paragraph,
                    "graphic" => StyleFamily.Graphic,
                    _ => null
                };
                styleName = styleFamily is null ? null : reader.GetAttribute("name", Style);
            }
            else if (automaticStyles && depth == 3 && styleFamily is { } family && styleName is { } name
                && (ns, local) == (Style, "text-properties")
                && reader.GetAttribute("text-underline-width", Style) == "bold"
                && reader.GetAttribute("text-underline-style", Style) == "solid"
                && reader.GetAttribute("text-underline-type", Style) is null or "single"
                && reader.GetAttribute("text-underline-color", Style) is { } color)
            {
                Track(family, name, color);
            }
            if (!body) { return false; }
        }

        // Qualify the span during content planning so unsupported widths still report while reading styles.
        shapePath = Math.Min(shapePath, depth - 1);
        if (shapePath == depth - 1 && ((depth, ns, local) switch
            {
                (1, Office, "body") or (2, Office, "spreadsheet") or (3, Table, "table") or (4, Table, "shapes")
                    or (6, Draw, "text-box") or (7, Text, "p") => true,
                (5, Draw, "frame") => reader.GetAttribute("width", Svg) is not null && reader.GetAttribute("height", Svg) is not null
                    && reader.GetAttribute("transform", Draw) is null && reader.GetAttribute("end-cell-address", Table) is null,
                _ => false,
            }))
        { shapePath = depth; }

        if (frameStyles is not null) { ObserveFrame(reader, ns, local, depth); }
        if (spans is null) { return false; }
        if (depth <= 8) { enclosingSpan = null; }
        if (ns != Text) { return false; }
        if (depth > 8 && local is ("span" or "a") && enclosingSpan is { } outer) { outer.Shared = true; }
        if (reader.GetAttribute("style-name", Text) is not { } style || !spans.TryGetValue(style, out var entry)) { return false; }
        if (local == "span" && depth == 8 && shapePath == 7 && !reader.IsEmptyElement)
        {
            entry.Used = true;
            enclosingSpan = entry;
        }
        else { entry.Shared = true; }
        return false;
    }

    public bool IsDirectShapeSpan(string name) =>
        spans is not null && spans.TryGetValue(name, out var style) && style is { Used: true, Shared: false };

    public bool IsFrameTextStyle(StyleFamily family, string name) =>
        FrameStyle(family, name) is { Used: true, Shared: false };

    private void ObserveFrame(XmlReader reader, string ns, string local, int depth)
    {
        WaitingForFrameText = false;
        if (depth <= 5) { FinishFrame(); }
        var drawing = ns == Draw || (ns, local) == (Office, "annotation");
        var graphic = drawing ? FrameStyle(StyleFamily.Graphic, reader.GetAttribute("style-name", Draw)) : null;
        var insertion = drawing ? FrameStyle(StyleFamily.Paragraph, reader.GetAttribute("text-style-name", Draw)) : null;
        var bodyStyle = ns == Text ? FrameStyle(StyleFamily.Paragraph, reader.GetAttribute("style-name", Text)) : null;
        // The XLSX body default takes its font from the graphic style. Admit a matching source insertion style.
        if (shapePath == 5 && depth == 5 && graphic is not null && insertion is not null
            && string.Equals(graphic.Color, insertion.Color, StringComparison.OrdinalIgnoreCase))
        {
            frameGraphic = graphic; frameDefault = insertion;
            return;
        }
        if (graphic is not null) { graphic.Shared = true; }
        if (insertion is not null) { insertion.Shared = true; }
        if (frameGraphic is not null && !unsupportedFrame)
        {
            if (depth == 6 && shapePath == 6 && !textBox && !reader.IsEmptyElement) { textBox = true; return; }
            if (depth == 7 && shapePath == 7 && !paragraph && !reader.IsEmptyElement)
            {
                paragraph = true; frameParagraph = bodyStyle; WaitingForFrameText = true;
                return;
            }
            unsupportedFrame = true;
        }
        if (bodyStyle is not null) { bodyStyle.Shared = true; }
    }

    public void RecordFrameText(XmlReader reader)
    {
        if (WaitingForFrameText && reader.Depth == 8) { hasText = true; }
        WaitingForFrameText = false;
    }

    public void FinishFrame()
    {
        if (frameGraphic is null) { return; }
        var qualified = textBox && paragraph && hasText && !unsupportedFrame;
        Finish(frameGraphic); Finish(frameDefault); Finish(frameParagraph);
        frameGraphic = frameDefault = frameParagraph = null;
        textBox = paragraph = hasText = unsupportedFrame = false;

        void Finish(StyleUse? use)
        {
            if (use is null) { return; }
            if (qualified) { use.Used = true; }
            else { use.Shared = true; }
        }
    }

    private StyleUse? FrameStyle(StyleFamily family, string? name) =>
        name is not null && frameStyles is not null && frameStyles.TryGetValue((family, name), out var style) ? style : null;

    private void Track(StyleFamily family, string name, string color)
    {
        if (family == StyleFamily.Text)
        {
            if (spans?.ContainsKey(name) == true) { return; }
        }
        else if (FrameStyle(family, name) is not null || !IsColor(color)) { return; }
        var bytes = checked((memory?.Bytes ?? 0) + 512 + (name.Length + (family == StyleFamily.Text ? 0 : color.Length)) * 4L);
        if (memory is null) { memory = context.Reserve(budget, bytes); }
        else { context.Grow(memory, bytes); }
        if (family == StyleFamily.Text) { (spans ??= new(StringComparer.Ordinal)).Add(name, new()); }
        else { (frameStyles ??= []).Add((family, name), new() { Color = color }); }

        static bool IsColor(string color)
        {
            if (color == "font-color") { return true; }
            if (color.Length != 7 || color[0] != '#') { return false; }
            foreach (var digit in color.AsSpan(1)) { if (!char.IsAsciiHexDigit(digit)) { return false; } }
            return true;
        }
    }

    public void Dispose() => memory?.Dispose();

    private sealed class StyleUse
    {
        public string? Color { get; init; }
        public bool Used { get; set; }
        public bool Shared { get; set; }
    }
}

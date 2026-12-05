using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class ShapeUnderlinePlan(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Office = OdfPackage.Office;
    private const string Style = OdsStyleReader.Style;
    private const string Text = OdfPackage.Text;
    private const string Table = OdfPackage.Table;
    private const string Draw = OdsDrawingReader.Draw;
    private const string Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private readonly NamedShapeUnderlines named = new(budget, context);
    private Dictionary<string, StyleUse>? spans;
    private Dictionary<string, ParagraphUse>? paragraphs;
    private Dictionary<(StyleFamily Family, string Name), StyleUse>? frameStyles;
    private IMemoryReservation? memory;
    private bool automaticStyles;
    private bool body;
    private string? styleName;
    private StyleFamily? styleFamily;
    private int shapePath;
    private StyleUse? enclosingSpan;
    private StyleUse? frameGraphic, frameDefault, frameParagraph, frameNamed;
    private bool textBox, paragraph, hasText, unsupportedFrame;
    private ParagraphUse? labelParagraph;
    private bool waitingForUnderlineText, labelParagraphHasText, labelParagraphHasChildren, unsupportedLabelChildren;
    private int labelTextDepth;

    public bool WaitingForFrameText => waitingForUnderlineText || labelTextDepth != 0;

    public bool Observe(XmlReader reader)
    {
        var (ns, local, depth) = (reader.NamespaceURI, reader.LocalName, reader.Depth);
        if (!body)
        {
            named.ObserveContentStyles(reader);
            if (depth == 1)
            {
                automaticStyles = (ns, local) == (Office, "automatic-styles");
                body = (ns, local) == (Office, "body");
                if (body && spans is null && paragraphs is null && frameStyles is null && !named.HasAliases) { return true; }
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
                && (ns, local) == (Style, "text-properties"))
            {
                var underline = reader.GetAttribute("text-underline-width", Style) == "bold"
                    && reader.GetAttribute("text-underline-style", Style) == "solid"
                    && reader.GetAttribute("text-underline-type", Style) is null or "single"
                    ? reader.GetAttribute("text-underline-color", Style) : null;
                var spacing = family is StyleFamily.Text or StyleFamily.Paragraph
                    && reader.GetAttribute("letter-spacing", Fo) is not null;
                if (spacing && family == StyleFamily.Paragraph) { TrackParagraph(name); }
                if (underline is not null || spacing && family == StyleFamily.Text)
                { Track(family, name, underline, spacing); }
            }
            else if (automaticStyles && depth == 3 && styleFamily == StyleFamily.Paragraph && styleName is { } paragraphName
                && (ns, local) == (Style, "paragraph-properties")
                && (reader.GetAttribute("margin-left", Fo) is not null || reader.GetAttribute("margin-right", Fo) is not null
                    || reader.GetAttribute("text-indent", Fo) is not null || reader.GetAttribute("line-height", Fo) is not null
                    || reader.GetAttribute("margin-top", Fo) is not null || reader.GetAttribute("margin-bottom", Fo) is not null))
            { TrackParagraph(paragraphName); }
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

        if (frameStyles is not null || named.HasAliases) { ObserveFrame(reader, ns, local, depth); }
        labelTextDepth = 0;
        if (paragraphs is not null) { ObserveLabelParagraph(reader, ns, local, depth); }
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

    public bool IsDirectShapeUnderlineSpan(string name) => DirectShapeSpan(name)?.Underline == true;

    public bool IsDirectShapeSpacingSpan(string name) => DirectShapeSpan(name)?.Spacing == true;

    public bool IsDirectShapeSpacingParagraph(string name) => LabelStyle(name) is { Used: true, Shared: false, HasChildren: false };

    public bool IsDirectShapeLayoutParagraph(string name) => LabelStyle(name) is { Used: true, Shared: false, UnsupportedChildren: false };

    private StyleUse? DirectShapeSpan(string name) => spans is not null && spans.TryGetValue(name, out var style)
        && style is { Used: true, Shared: false } ? style : null;

    public bool IsFrameTextStyle(StyleFamily family, string name) =>
        FrameStyle(family, name) is { Used: true, Shared: false };

    public bool IsNamedGraphicStyle(string name) => named.IsQualified(name);

    public Task CheckNamedStylesAsync(OdfPackage package) => named.CheckAsync(package);

    public void CompleteContentPlan()
    {
        FinishFrame();
        FinishLabelParagraph();
        named.CompleteContent();
    }

    private void ObserveFrame(XmlReader reader, string ns, string local, int depth)
    {
        waitingForUnderlineText = false;
        if (depth <= 5) { FinishFrame(); }
        var drawing = ns == Draw || (ns, local) == (Office, "annotation");
        var graphicName = drawing ? reader.GetAttribute("style-name", Draw) : null;
        var paragraphName = drawing ? reader.GetAttribute("text-style-name", Draw) : null;
        var graphic = FrameStyle(StyleFamily.Graphic, graphicName);
        var insertion = FrameStyle(StyleFamily.Paragraph, paragraphName);
        var namedStyle = graphicName is not null ? named.ObserveUse(graphicName) : null;
        var bodyStyle = frameStyles is not null && ns == Text ? FrameStyle(StyleFamily.Paragraph, reader.GetAttribute("style-name", Text)) : null;
        // The XLSX body default takes its font from the graphic style. Admit a matching source insertion style.
        if (shapePath == 5 && depth == 5 && graphic is not null && insertion is not null
            && string.Equals(graphic.Color, insertion.Color, StringComparison.OrdinalIgnoreCase))
        {
            frameGraphic = graphic; frameDefault = insertion;
            return;
        }
        if (shapePath == 5 && depth == 5 && namedStyle is { Shared: false } && paragraphName is null)
        { frameNamed = namedStyle; return; }
        if (namedStyle is not null) { namedStyle.Shared = true; }
        if (graphic is not null) { graphic.Shared = true; }
        if (insertion is not null) { insertion.Shared = true; }
        if ((frameGraphic is not null || frameNamed is not null) && !unsupportedFrame)
        {
            if (depth == 6 && shapePath == 6 && !textBox && !reader.IsEmptyElement) { textBox = true; return; }
            if (depth == 7 && shapePath == 7 && !paragraph && !reader.IsEmptyElement
                && (frameNamed is null || reader.GetAttribute("style-name", Text) is null))
            {
                paragraph = true; frameParagraph = bodyStyle; waitingForUnderlineText = true;
                return;
            }
            unsupportedFrame = true;
        }
        if (bodyStyle is not null) { bodyStyle.Shared = true; }
    }

    public void RecordFrameText(XmlReader reader)
    {
        if (waitingForUnderlineText && reader.Depth == 8) { hasText = true; }
        if (reader.Depth == labelTextDepth) { labelParagraphHasText = true; }
        waitingForUnderlineText = false;
        labelTextDepth = 0;
    }

    private void ObserveLabelParagraph(XmlReader reader, string ns, string local, int depth)
    {
        if (depth <= 7) { FinishLabelParagraph(); }
        else if (labelParagraph is not null)
        {
            labelParagraphHasChildren = true;
            if (depth == 8 && (ns, local) == (Text, "span") && !reader.IsEmptyElement)
            { labelTextDepth = 9; }
            else { unsupportedLabelChildren = true; }
        }

        if ((ns == Draw || (ns, local) == (Office, "annotation"))
            && LabelStyle(reader.GetAttribute("text-style-name", Draw)) is { } insertion)
        { insertion.Shared = true; }
        if (ns != Text || local is not ("p" or "h")
            || LabelStyle(reader.GetAttribute("style-name", Text)) is not { } style) { return; }
        if (local == "p" && shapePath == 7 && depth == 7 && !reader.IsEmptyElement)
        { labelParagraph = style; labelTextDepth = 8; }
        else { style.Shared = true; }
    }

    private void FinishLabelParagraph()
    {
        if (labelParagraph is not { } style) { return; }
        style.Shared |= !labelParagraphHasText;
        style.Used |= labelParagraphHasText;
        style.HasChildren |= labelParagraphHasChildren;
        style.UnsupportedChildren |= unsupportedLabelChildren;
        labelParagraph = null;
        labelParagraphHasText = labelParagraphHasChildren = unsupportedLabelChildren = false;
    }

    private ParagraphUse? LabelStyle(string? name) =>
        name is not null && paragraphs is not null && paragraphs.TryGetValue(name, out var style) ? style : null;

    private void TrackParagraph(string name)
    {
        if (LabelStyle(name) is not null) { return; }
        ReserveStyle(name, 0);
        (paragraphs ??= new(StringComparer.Ordinal)).Add(name, new());
    }

    private void FinishFrame()
    {
        if (frameGraphic is null && frameNamed is null) { return; }
        var qualified = textBox && paragraph && hasText && !unsupportedFrame;
        Finish(frameGraphic); Finish(frameDefault); Finish(frameParagraph); Finish(frameNamed);
        frameGraphic = frameDefault = frameParagraph = frameNamed = null;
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

    private void Track(StyleFamily family, string name, string? color, bool spacing)
    {
        if (family == StyleFamily.Text)
        {
            if (spans?.ContainsKey(name) == true) { return; }
        }
        else if (FrameStyle(family, name) is not null || color is null || !IsUnderlineColor(color)) { return; }
        ReserveStyle(name, family == StyleFamily.Text ? 0 : color?.Length ?? 0);
        if (family == StyleFamily.Text)
        { (spans ??= new(StringComparer.Ordinal)).Add(name, new() { Underline = color is not null, Spacing = spacing }); }
        else { (frameStyles ??= []).Add((family, name), new() { Color = color }); }
    }

    private void ReserveStyle(string name, int attributeLength)
    {
        var bytes = checked((memory?.Bytes ?? 0) + 512 + (name.Length + attributeLength) * 4L);
        if (memory is null) { memory = context.Reserve(budget, bytes); }
        else { context.Grow(memory, bytes); }
    }

    private static bool IsUnderlineColor(string color)
    {
        if (color == "font-color") { return true; }
        if (color.Length != 7 || color[0] != '#') { return false; }
        foreach (var digit in color.AsSpan(1)) { if (!char.IsAsciiHexDigit(digit)) { return false; } }
        return true;
    }

    public void Dispose() { named.Dispose(); memory?.Dispose(); }

    private sealed class ParagraphUse
    {
        public bool Used { get; set; }
        public bool Shared { get; set; }
        public bool HasChildren { get; set; }
        public bool UnsupportedChildren { get; set; }
    }

    private sealed class StyleUse
    {
        public string? Color { get; init; }
        public bool Underline { get; init; }
        public bool Spacing { get; init; }
        public bool Used { get; set; }
        public bool Shared { get; set; }
        public bool Candidate { get; set; }
        public bool DeclarationSeen { get; set; }
        public bool TextPropertiesSeen { get; set; }
    }
}

using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtGraphicStyleReader(DocumentGraphicStyles styles, OdtStyleReader properties, ConversionContext context)
{
    private const string Style = OdtStyleReader.Style;
    private const string Fo = OdtStyleReader.Fo;
    public const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    public const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    internal const string UnsupportedGraphicProperty = "This graphic effect or layout property has no native preservation mapping and is omitted.";

    public async Task ReadAsync(XmlPart xml, TextStyleScope scope, bool document)
    {
        var isDefault = xml.Is(Style, "default-style");
        var name = isDefault ? "" : xml.Reader.GetAttribute("name", Style);
        if (name is null || name.Length == 0 && !isDefault) { context.Invalid("A graphic style name is missing."); }
        var parent = xml.Reader.GetAttribute("parent-style-name", Style);
        if (isDefault) { xml.CheckAttributes((Style, "family")); }
        else { xml.CheckAttributes((Style, "family"), (Style, "name"), (Style, "display-name"), (Style, "parent-style-name")); }
        var format = new GraphicFormat();
        string? watermarkSource = null;
        var activeRasterColor = false;
        var deferWatermark = context.AllowsLossy && scope == TextStyleScope.ContentAutomatic && !isDefault && parent is null;
        var seen = false;
        var paragraphSeen = false;
        var textSeen = false;
        var label = WordStyleFormat.Empty;
        var textHyphenation = default(WordHyphenation);
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Style, "graphic-properties"))
                {
                    if (seen) { context.Invalid("Graphic properties are duplicated."); }
                    seen = true;
                    (format, watermarkSource, activeRasterColor) = ReadProperties(xml, deferWatermark,
                        isDefault && document && scope == TextStyleScope.Named);
                    await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Is(Style, "paragraph-properties"))
                {
                    if (paragraphSeen) { context.Invalid("Graphic paragraph properties are duplicated."); }
                    paragraphSeen = true;
                    var paragraphScope = isDefault ? ParagraphPropertyScope.DefaultGraphic : ParagraphPropertyScope.Style;
                    var paragraph = await properties.ReadParagraphAsync(xml, paragraphScope).ConfigureAwait(false);
                    label = label with { Paragraph = paragraph.Format };
                }
                else if (xml.Is(Style, "text-properties"))
                {
                    if (textSeen) { context.Invalid("Graphic text properties are duplicated."); }
                    textSeen = true;
                    var (run, aliases, hyphenation) = properties.ReadText(xml, document, false, true,
                        defaultGraphic: isDefault && document && scope == TextStyleScope.Named, defaultParagraph: false);
                    textHyphenation = hyphenation;
                    label = label with { Run = properties.ResolveFonts(run, aliases, document) };
                    await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { xml.Unsupported("This graphic style group and its content have no image mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a graphic style."); }
            }
        }
        label = label with { Paragraph = label.Paragraph with { Hyphenation = label.Paragraph.Hyphenation.Overlay(textHyphenation) } };
        styles.Add(scope, name, parent, format with { LabelStyle = label }, isDefault, watermarkSource, activeRasterColor);
    }

    private (GraphicFormat Format, string? WatermarkSource, bool ActiveRasterColor) ReadProperties(XmlPart xml, bool deferWatermark, bool documentDefault)
    {
        var value = new GraphicFormat();
        long? padding = null;
        FrameBorder? uniformBorder = null;
        bool? paddingKnown = null;
        string? watermarkSource = null;
        var activeRasterColor = false;
        if (!xml.Reader.MoveToFirstAttribute()) { return (value, null, false); }
        do
        {
            var reader = xml.Reader;
            var ns = reader.NamespaceURI;
            var name = reader.LocalName;
            var text = reader.Value.Trim();
            if (ns == "http://www.w3.org/2000/xmlns/") { continue; }
            if (ns == Style && name == "horizontal-pos")
            { value = value with { Horizontal = Choice(text, "left", "center", "right", "from-left", "inside", "outside", "from-inside") }; }
            else if (ns == Style && name == "horizontal-rel")
            { value = value with { HorizontalRelative = Choice(text, "char", "page", "page-content", "page-start-margin", "page-end-margin", "frame", "frame-content", "frame-start-margin", "frame-end-margin", "paragraph", "paragraph-content", "paragraph-start-margin", "paragraph-end-margin") }; }
            else if (ns == Style && name == "vertical-pos")
            { value = value with { Vertical = Choice(text, "below", "bottom", "from-top", "middle", "top") }; }
            else if (ns == Style && name == "vertical-rel")
            { value = value with { VerticalRelative = Choice(text, "baseline", "char", "frame", "frame-content", "line", "page", "page-content", "paragraph", "paragraph-content", "text") }; }
            else if (ns == OdfPackage.Text && name == "anchor-type")
            { value = value with { Anchor = Choice(text, "page", "frame", "paragraph", "char", "as-char") }; }
            else if (ns == Style && name == "wrap")
            { value = value with { Wrap = Choice(text, "none", "left", "right", "parallel", "dynamic", "run-through", "biggest") }; }
            else if (documentDefault && ns == Style && name == "writing-mode" && text == "lr-tb")
            { /* The native default is horizontal. Drawing-specific modes remain separate. */ }
            else if (ns == Style && name == "number-wrapped-paragraphs" && text == "no-limit")
            { /* Native floating wrapping applies to all overlapping paragraphs. */ }
            else if (ns == Style && name == "wrap-contour")
            {
                if (!OdfLexical.TryBoolean(text, out var contour)) { context.Invalid("The graphic wrap-contour flag is invalid."); }
                value = value with { WrapContour = contour };
            }
            else if (ns == Style && name == "wrap-contour-mode")
            { value = value with { WrapContourOutside = Choice(text, "outside", "full") == "outside" }; }
            else if (ns == Style && name == "wrap-dynamic-threshold")
            {
                var token = reader.Value.AsSpan().Trim(" \t\r\n");
                if (token.StartsWith("-", StringComparison.Ordinal) || !OdfLexical.IsLength(token, context.CancellationToken))
                { context.Invalid("The dynamic wrap threshold is not a non-negative length."); }
                // Live floating dynamic wrap already requires loss permission in the drawing layout reader.
            }
            else if (ns == Draw && name is "start-line-spacing-horizontal" or "start-line-spacing-vertical"
                     or "end-line-spacing-horizontal" or "end-line-spacing-vertical")
            {
                if (!OdfLexical.IsLength(reader.Value.AsSpan().Trim(" \t\r\n"), context.CancellationToken))
                { context.Invalid("The connector spacing distance is invalid."); }
                value = value with { HasConnectorRoutingDistances = true };
            }
            else if (ns == Style && name == "run-through")
            {
                if (text is not ("background" or "foreground")) { context.Invalid("The graphic run-through value is invalid."); }
                value = value with { Behind = text == "background" };
            }
            else if (ns == Style && name == "flow-with-text")
            {
                if (text is not ("true" or "false" or "1" or "0")) { context.Invalid("The graphic flow-with-text value is invalid."); }
                value = value with { FlowWithText = text is "true" or "1" };
            }
            else if (ns == Style && name == "mirror")
            {
                if (text is "none" or "horizontal" or "vertical" or "horizontal vertical" or "vertical horizontal")
                { value = value with { FlipHorizontal = text.Contains("horizontal", StringComparison.Ordinal), FlipVertical = text.Contains("vertical", StringComparison.Ordinal) }; }
                else { Unsupported(); }
            }
            else if (ns == Draw && name == "image-opacity") { value = value with { ImageOpacity = OdfOpacity.Read(reader.Value, context) }; }
            else if (ns == Draw && OdfRasterColorDefaults.IsColorProperty(name))
            {
                if (!OdfRasterColorDefaults.IsNeutral(name, reader.Value, context.CancellationToken))
                {
                    activeRasterColor = true;
                    if (deferWatermark && name == "color-mode" && text == "watermark"
                        && OdfRasterColorDefaults.HasNeutralWatermarkCompanions(reader, context.CancellationToken))
                    { watermarkSource = xml.DescribeUnsupported(""); }
                    else { Unsupported(); }
                }
            }
            else if (ns == Fo && name == "clip") { value = value with { ImageCrop = OdfImageCrop.Read(reader.Value, context) }; }
            else if (ns == Draw && value.Shadow.TryRead(name, reader.Value, context, out var shadow))
            { value = value with { Shadow = shadow }; }
            else if (ns == Draw && name is "fill" or "stroke")
            {
                if (text is not ("none" or "solid")) { Unsupported(); }
                value = value with { Shape = name == "fill" ? value.Shape with { Fill = text } : value.Shape with { Stroke = text } };
            }
            else if (ns == Draw && name == "fill-color" || ns == Svg && name == "stroke-color")
            {
                if (!OdfLexical.TryRgbColor(text, out var rgb)) { context.Invalid("A graphic RGB color is invalid."); }
                value = value with { Shape = name == "fill-color" ? value.Shape with { FillColor = rgb } : value.Shape with { StrokeColor = rgb } };
            }
            else if (ns == Draw && name == "opacity")
            { value = value with { Shape = value.Shape with { FillOpacity = OdfOpacity.Read(text, context) } }; }
            else if (ns == Svg && name == "stroke-width")
            {
                var width = OdfDrawingLength.Read(text, false, context);
                if (width > 20116800) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The shape line exceeds the native width bound."); }
                value = value with { Shape = value.Shape with { StrokeWidth = width } };
            }
            else if (ns == Draw && name == "stroke-linejoin")
            {
                var join = Choice(text, "miter", "round", "bevel", "middle", "none");
                if (join is "middle" or "none") { Unsupported(); }
                value = value with { Shape = value.Shape with { StrokeJoin = join } };
            }
            else if (ns == Svg && name == "stroke-linecap")
            { value = value with { Shape = value.Shape with { StrokeCap = Choice(text, "butt", "round", "square") } }; }
            else if (ns == Draw && name == "textarea-vertical-align")
            { value = value with { Shape = value.Shape with { Vertical = Choice(text, "top", "middle", "bottom", "justify") } }; }
            else if (ns == Draw && name == "textarea-horizontal-align")
            {
                var alignment = Choice(text, "left", "center", "right", "justify");
                if (alignment is "right" or "justify") { Unsupported(); }
                value = value with { CenterLabel = alignment == "center" };
            }
            else if (ns == Fo && name == "wrap-option")
            { value = value with { Shape = value.Shape with { Wrap = Choice(text, "wrap", "no-wrap") == "wrap" } }; }
            else if (ns == Fo && name is "padding" or "padding-left" or "padding-right" or "padding-top" or "padding-bottom")
            {
                var length = properties.Length(text, 12700, false);
                if (name == "padding") { padding = length; paddingKnown = length.HasValue; }
                else
                {
                    var shape = value.Shape;
                    var known = value.PaddingKnown;
                    value = name switch
                    {
                        "padding-left" => value with { Shape = shape with { Left = length }, PaddingKnown = known with { Left = length.HasValue } },
                        "padding-right" => value with { Shape = shape with { Right = length }, PaddingKnown = known with { Right = length.HasValue } },
                        "padding-top" => value with { Shape = shape with { Top = length }, PaddingKnown = known with { Top = length.HasValue } },
                        _ => value with { Shape = shape with { Bottom = length }, PaddingKnown = known with { Bottom = length.HasValue } }
                    };
                }
            }
            else if (ns == Fo && name is "margin-left" or "margin-right" or "margin-top" or "margin-bottom")
            {
                var length = properties.Length(text, 12700, false);
                var known = value.MarginKnown;
                value = name switch
                {
                    "margin-left" => value with { Left = length, MarginKnown = known with { Left = length.HasValue } },
                    "margin-right" => value with { Right = length, MarginKnown = known with { Right = length.HasValue } },
                    "margin-top" => value with { Top = length, MarginKnown = known with { Top = length.HasValue } },
                    _ => value with { Bottom = length, MarginKnown = known with { Bottom = length.HasValue } }
                };
            }
            else if (ns == Fo && name == "background-color")
            {
                if (text == "transparent") { value = value with { Background = text }; }
                else if (OdfLexical.TryRgbColor(text, out var rgb)) { value = value with { Background = rgb }; }
                else { context.Invalid("A frame background color is invalid."); }
            }
            else if (ns == Fo && name is "border" or "border-left" or "border-right" or "border-top" or "border-bottom")
            {
                var border = ReadBorder(text);
                if (name == "border") { uniformBorder = border; }
                else
                {
                    var sides = value.Borders;
                    value = value with { Borders = name switch
                    {
                        "border-left" => sides with { Left = border }, "border-right" => sides with { Right = border },
                        "border-top" => sides with { Top = border }, _ => sides with { Bottom = border }
                    } };
                }
            }
            else if (ns == Style && name == "print-content" && text is "true" or "1") { }
            else { Unsupported(); }
        } while (xml.Reader.MoveToNextAttribute());
        xml.Reader.MoveToElement();
        if (padding is { } size)
        {
            var shape = value.Shape;
            value = value with { Shape = shape with { Left = shape.Left ?? size, Right = shape.Right ?? size, Top = shape.Top ?? size, Bottom = shape.Bottom ?? size } };
        }
        if (uniformBorder is { } borderDefault)
        { value = value with { Borders = new FrameSides<FrameBorder>(borderDefault, borderDefault, borderDefault, borderDefault).Overlay(value.Borders) }; }
        if (paddingKnown is { } uniformKnown)
        { value = value with { PaddingKnown = new FrameSides<bool>(uniformKnown, uniformKnown, uniformKnown, uniformKnown).Overlay(value.PaddingKnown) }; }
        return (value, watermarkSource, activeRasterColor);
        FrameBorder ReadBorder(string text)
        {
            if (text == "none") { return new(0, null); }
            var words = text.Split((char[]?)null, 4, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length != 3) { context.Invalid("A text frame border is invalid."); }
            if (!OdfLexical.TryRgbColor(words[2], out var color)) { context.Invalid("A text frame border color is invalid."); }
            if (words[1] != "solid") { Unsupported(); return default; }
            var width = OdfDrawingLength.Read(words[0], false, context);
            if (width > 20116800) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The frame border exceeds the native width bound."); }
            return width is { } length ? new(length, color) : default;
        }
        void Unsupported() => xml.Unsupported(UnsupportedGraphicProperty);
        string Choice(string candidate, params ReadOnlySpan<string> choices)
        {
            foreach (var option in choices) { if (candidate == option) { return candidate; } }
            context.Invalid("The graphic property enumeration value is invalid.");
            return "";
        }
    }
}

using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtGraphicStyleReader(DocumentGraphicStyles styles, OdtStyleReader properties, ConversionContext context)
{
    private const string Style = OdtStyleReader.Style;
    private const string Fo = OdtStyleReader.Fo;
    public const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    public const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    public async Task ReadAsync(XmlPart xml, TextStyleScope scope)
    {
        var isDefault = xml.Is(Style, "default-style");
        var name = isDefault ? "" : xml.Reader.GetAttribute("name", Style);
        if (name is null || name.Length == 0 && !isDefault) { context.Invalid("A graphic style name is missing."); }
        var parent = xml.Reader.GetAttribute("parent-style-name", Style);
        if (isDefault) { xml.CheckAttributes((Style, "family")); }
        else { xml.CheckAttributes((Style, "family"), (Style, "name"), (Style, "display-name"), (Style, "parent-style-name")); }
        var format = new GraphicFormat();
        var seen = false;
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
                    format = ReadProperties(xml);
                    await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { xml.Unsupported("This graphic style group and its content have no image mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a graphic style."); }
            }
        }
        styles.Add(scope, name, parent, format, isDefault);
    }

    private GraphicFormat ReadProperties(XmlPart xml)
    {
        var value = new GraphicFormat();
        if (!xml.Reader.MoveToFirstAttribute()) { return value; }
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
            else if (ns == Draw && value.Shadow.TryRead(name, reader.Value, context, out var shadow))
            { value = value with { Shadow = shadow }; }
            else if (ns == Fo && name is "margin-left" or "margin-right" or "margin-top" or "margin-bottom")
            {
                var length = properties.Length(text, 12700, false);
                value = name switch
                {
                    "margin-left" => value with { Left = length }, "margin-right" => value with { Right = length },
                    "margin-top" => value with { Top = length }, _ => value with { Bottom = length }
                };
            }
            else if (ns == Draw && name is "fill" or "stroke" && text == "none" || ns == Draw && name == "opacity" && text == "100%"
                || ns == Fo && name is "border" or "border-left" or "border-right" or "border-top" or "border-bottom" && text == "none"
                || ns == Style && name == "wrap-contour" && text is "false" or "0"
                || ns == Style && name == "print-content" && text is "true" or "1") { }
            else { Unsupported(); }
        } while (xml.Reader.MoveToNextAttribute());
        xml.Reader.MoveToElement();
        return value;
        void Unsupported() => xml.Unsupported("This graphic effect or layout property has no native preservation mapping and is omitted.");
        string Choice(string candidate, params ReadOnlySpan<string> choices)
        {
            foreach (var option in choices) { if (candidate == option) { return candidate; } }
            context.Invalid("The graphic property enumeration value is invalid.");
            return "";
        }
    }
}

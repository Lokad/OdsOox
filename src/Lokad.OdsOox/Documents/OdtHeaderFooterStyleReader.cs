using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtHeaderFooterStyleReader(OdtStyleReader properties, OdtListStyleReader values, ConversionContext context)
{
    public async Task<HeaderFooterPatch> ReadAsync(XmlPart xml, bool footer)
    {
        xml.CheckAttributes();
        var depth = xml.Reader.Depth; var seen = false;
        var layout = new HeaderFooterPatch();
        if (xml.Reader.IsEmptyElement) { return layout; }
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Is(OdtStyleReader.Style, "header-footer-properties"))
            {
                if (seen) { context.Invalid("Header/footer properties are duplicated."); } seen = true;
                int? top = null; int? bottom = null; int? left = null; int? right = null; int? all = null;
                int? height = null; int? minimum = null; bool? dynamic = null;
                if (xml.Reader.MoveToFirstAttribute())
                {
                    do
                    {
                        var r = xml.Reader; var value = r.Value.Trim(); var name = r.LocalName;
                        if (r.NamespaceURI == "http://www.w3.org/2000/xmlns/") { continue; }
                        if (r.NamespaceURI == OdtStyleReader.Fo && name is "margin" or "margin-left" or "margin-right" or "margin-top" or "margin-bottom" or "min-height"
                            || r.NamespaceURI == "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0" && name == "height")
                        {
                            var length = properties.Length(value, 20, true) ?? 0;
                            if (length < 0) { context.Unsupported("Negative header/footer dimensions have no mapping and become zero."); length = 0; }
                            if (length > 31680) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Header/footer dimensions exceed the native page range."); }
                            switch (name)
                            {
                                case "margin": all = length; break;
                                case "margin-left": left = length; break; case "margin-right": right = length; break;
                                case "margin-top": top = length; break; case "margin-bottom": bottom = length; break;
                                case "min-height": minimum = length; break; case "height": height = length; break;
                            }
                        }
                        else if (r.NamespaceURI == OdtStyleReader.Style && name == "dynamic-spacing") { dynamic = values.Boolean(value); }
                        else if (r.NamespaceURI == OdtStyleReader.Fo && name == "background-color" && value == "transparent"
                            || r.NamespaceURI == OdtStyleReader.Fo && name is "border" or "border-left" or "border-right" or "border-top" or "border-bottom" && value == "none"
                            || r.NamespaceURI == OdtStyleReader.Fo && name is "padding" or "padding-left" or "padding-right" or "padding-top" or "padding-bottom" && properties.Length(value, 20, false) == 0
                            || r.NamespaceURI == OdtStyleReader.Style && name == "shadow" && value == "none") { }
                        else { context.Unsupported("This header/footer layout property has no mapping and is omitted; content is retained."); }
                    } while (xml.Reader.MoveToNextAttribute());
                    xml.Reader.MoveToElement();
                }
                if (height is not null && minimum is not null) { context.Invalid("A header/footer cannot specify both fixed and minimum height."); }
                // Margins outside the header/footer toward the page edge are not folded into
                // the body gap. Nonzero outer margins need a separately qualified mapping.
                if ((footer ? bottom : top) is > 0 || all is > 0)
                { context.Unsupported("Outer header/footer margins have no qualified mapping and are omitted."); }
                layout = new()
                {
                    Height = height ?? minimum, Exact = height is not null ? true : minimum is not null ? false : null,
                    Gap = (footer ? top : bottom) ?? (all == 0 ? 0 : null),
                    Left = left ?? (all == 0 ? 0 : null), Right = right ?? (all == 0 ? 0 : null), Dynamic = dynamic
                };
                await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { context.Unsupported("This header/footer property group is omitted; header/footer content is retained."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected header/footer property text."); }
        }
        return layout;
    }
}

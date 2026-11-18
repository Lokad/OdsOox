using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtImageReader(PackageImages images, DocumentGraphicStyles styles, OdtStyleReader properties, bool stylesDocument, IMemoryBudget budget, ConversionContext context)
{
    public const string Draw = OdtGraphicStyleReader.Draw;
    private const string Svg = OdtGraphicStyleReader.Svg;
    public Task<ImageFrame?> ReadAsync(XmlPart xml, WordParagraphFormat paragraph, bool body) => ReadAsync(xml, paragraph, body, false);
    public Task<ImageFrame?> ReadGroupedAsync(XmlPart xml) => ReadAsync(xml, new(), false, true);

    private async Task<ImageFrame?> ReadAsync(XmlPart xml, WordParagraphFormat paragraph, bool body, bool grouped)
    {
        var memory = context.Reserve(budget, 64 * 1024);
        try
        {
            var reader = xml.Reader;
            var name = reader.GetAttribute("name", Draw);
            var format = styles.Find(reader.GetAttribute("style-name", Draw), stylesDocument);
            var anchor = reader.GetAttribute("anchor-type", OdfPackage.Text) ?? format.Anchor ?? "paragraph";
            var page = reader.GetAttribute("anchor-page-number", OdfPackage.Text);
            var firstPage = false;
            if (page is not null)
            {
                var digits = page.AsSpan().Trim();
                if (digits.StartsWith("+", StringComparison.Ordinal)) { digits = digits[1..]; }
                if (digits.IsEmpty || digits.IndexOfAnyExcept("0123456789") >= 0 || digits.IndexOfAnyExcept('0') < 0) { context.Invalid("The physical anchor page must be a positive integer."); }
                firstPage = digits.TrimStart('0').SequenceEqual("1");
            }
            var x = Length("x", true) ?? 0;
            var y = Length("y", true) ?? 0;
            var width = Length("width", false);
            var height = Length("height", false);
            var z = reader.GetAttribute("z-index", Draw);
            var zOrder = 0U;
            if (z is not null && !uint.TryParse(z.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out zOrder))
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The drawing order exceeds the native unsigned integer range."); }
            if (reader.GetAttribute("transform", Draw) is not null) { context.Unsupported("Drawing transforms have no qualified image mapping and are omitted."); }
            xml.CheckAttributes((Draw, "name"), (Draw, "style-name"), (Draw, "z-index"), (Draw, "transform"),
                (OdfPackage.Text, "anchor-type"), (OdfPackage.Text, "anchor-page-number"), (Svg, "width"), (Svg, "height"), (Svg, "x"), (Svg, "y"));
            var supported = true;
            if (anchor is not ("as-char" or "char" or "paragraph" or "page"))
            { context.Unsupported("This image anchor has no native mapping; its frame is omitted."); supported = false; }
            if (body && (anchor != "page" || !firstPage))
            { context.Unsupported("Body-level image frames require a first-page anchor in the implemented profile; the frame is omitted."); supported = false; }
            if (!body && page is not null)
            { context.Unsupported("An explicit physical page number inside a paragraph has no mapping; the frame is omitted."); supported = false; }
            if (body) { format = format with { FlowWithText = false }; }
            if (format.Shape.Stroke is not (null or "none") || format.Shape.Fill is not (null or "none") || format.Shape.FillOpacity is not (null or 100000)
                || (format.Shape.Left ?? 0) != 0 || (format.Shape.Right ?? 0) != 0 || (format.Shape.Top ?? 0) != 0 || (format.Shape.Bottom ?? 0) != 0)
            { context.Unsupported("Unmapped image frame paint or padding is omitted."); }
            long owned = (name?.Length ?? 0) * 8L;
            Admit(0);
            var representations = new ImageRepresentations();
            string? title = null;
            string? description = null;
            var depth = reader.Depth;
            if (!reader.IsEmptyElement)
            {
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                    if (xml.Is(Draw, "image"))
                    {
                        var href = reader.GetAttribute("href", DocumentLinks.Xlink);
                        var declared = reader.GetAttribute("mime-type", Draw);
                        if (href is null)
                        { context.Unsupported("Inline binary image data has no implemented package mapping; the image is omitted."); }
                        else
                        {
                            Admit(href.Length * 8L);
                            var candidate = images.Reference(href);
                            if (candidate is not null && declared is not null && declared != candidate.Media) { context.Invalid("An image element and its manifest disagree on media type."); }
                            if (reader.GetAttribute("type", DocumentLinks.Xlink) is not (null or "simple")
                                || reader.GetAttribute("show", DocumentLinks.Xlink) is not (null or "embed")
                                || reader.GetAttribute("actuate", DocumentLinks.Xlink) is not (null or "onLoad"))
                            { context.Unsupported("This embedded image link behavior is omitted."); candidate = null; }
                            representations.Add(candidate);
                        }
                        xml.CheckAttributes((DocumentLinks.Xlink, "href"), (DocumentLinks.Xlink, "type"), (DocumentLinks.Xlink, "show"), (DocumentLinks.Xlink, "actuate"), (Draw, "mime-type"));
                        if (!reader.IsEmptyElement)
                        {
                            var imageDepth = reader.Depth;
                            while (await xml.ReadAsync().ConfigureAwait(false))
                            {
                                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == imageDepth) { break; }
                                if (reader.NodeType == XmlNodeType.Element)
                                { context.Unsupported("Image-associated text or inline binary data has no mapping and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data inside an image element."); }
                            }
                        }
                    }
                    else if (xml.Is(Svg, "title") || xml.Is(Svg, "desc"))
                    {
                        var isTitle = reader.LocalName == "title";
                        if (isTitle ? title is not null : description is not null) { context.Invalid("Image alternative text metadata is duplicated."); }
                        var text = await MetadataAsync().ConfigureAwait(false);
                        if (isTitle) { title = text; } else { description = text; }
                    }
                    else if (reader.NodeType == XmlNodeType.Element)
                    { context.Unsupported("This frame child and its text/content have no image mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                    else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("An image frame contains unexpected character data."); }
                }
            }
            if (!supported || representations.Selected is not { } image)
            {
                if (supported) { context.Unsupported("The frame has no supported image payload and is omitted."); }
                memory.Dispose(); return null;
            }
            var metrics = image.Metrics;
            if ((width is null || height is null) && image.Raster is null)
            {
                context.Unsupported("An SVG frame without a raster alternative requires explicit width and height; this frame is omitted.");
                memory.Dispose(); return null;
            }
            if (width is null || height is null)
            { context.Unsupported("Missing or unrepresented frame dimensions have no qualified layout mapping; intrinsic image dimensions are used only with loss permission."); }
            var intrinsicX = metrics.Width * 914400m / metrics.DpiX;
            var intrinsicY = metrics.Height * 914400m / metrics.DpiY;
            var resolvedWidth = width ?? Coordinate(height is { } h ? h * intrinsicX / intrinsicY : intrinsicX);
            var resolvedHeight = height ?? Coordinate(width is { } w ? w * intrinsicY / intrinsicX : intrinsicY);
            var layout = grouped ? new OdtDrawingLayout(format, "margin", "paragraph", 0)
                : OdtDrawingLayout.Resolve(anchor, format, paragraph, resolvedHeight, y, "image", context);
            return new(memory)
            {
                Image = image, Id = images.NextDrawingId(), Name = name ?? "Picture", Title = title, Description = description,
                Format = layout.Format, Anchor = anchor, Width = resolvedWidth, Height = resolvedHeight, X = x, Y = y,
                Shadow = format.Shadow.Resolve(context),
                HorizontalRelative = layout.Horizontal, VerticalRelative = layout.Vertical, Baseline = layout.Baseline, ZOrder = zOrder
            };

            int? Length(string attribute, bool negative) => reader.GetAttribute(attribute, Svg) is { } value ? properties.Length(value, 12700, negative) : null;
            int Coordinate(decimal value) { if (value < 0 || value > int.MaxValue) { Limit(); } return (int)decimal.Round(value, 0, MidpointRounding.AwayFromZero); }
            void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The image geometry exceeds the implemented native coordinate range.");
            void Admit(long characters) => context.Grow(memory, checked(65536 + owned + characters));
            async Task<string> MetadataAsync()
            {
                xml.CheckAttributes();
                if (reader.IsEmptyElement) { return ""; }
                var text = new StringBuilder();
                var elementDepth = reader.Depth;
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == elementDepth) { break; }
                    if (reader.NodeType == XmlNodeType.Element)
                    { context.Unsupported("Image metadata markup and its content are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                    else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                    {
                        int count;
                        while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                        { Admit((text.Length + (long)count) * 8); text.Append(xml.TextChunk(count)); }
                    }
                }
                owned = checked(owned + text.Length * 8L);
                return text.ToString();
            }
        }
        catch { memory.Dispose(); throw; }
    }
}

using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtFrameReader(OdfPackage package, PackageImages images, DocumentGraphicStyles styles, OdtStyleReader properties, bool stylesDocument, bool insideTextBox,
    Func<XmlPart, XmlWriter, WordStyleFormat, FrameRelativePictures?, TextBoxLineInheritance, Task<TextBoxBlocks>>? writeTextBox, TextBoxWidth boxWidth,
    bool ordinaryInlineOwner,
    bool canPlaceTextBoxPictures, FrameRelativePictures? frameRelativePictures,
    TextFrameBindings? bindings, bool suppressIdentities, bool checkFloatingPictureClipping, bool noClippingWithWrapPolygon,
    IMemoryBudget budget, ConversionContext context)
{
    public const string Draw = OdtGraphicStyleReader.Draw;
    private const string Svg = OdtGraphicStyleReader.Svg;
    private static readonly (string Namespace, string Name)[] ImageAttributes =
        [(DocumentLinks.Xlink, "href"), (DocumentLinks.Xlink, "type"), (DocumentLinks.Xlink, "show"),
         (DocumentLinks.Xlink, "actuate"), (Draw, "mime-type")];

    public bool HasPossiblePictureClipping { get; private set; }

    public static async Task<bool> ReadHistoricalPictureAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        if (reader.IsEmptyElement || reader.GetAttribute("anchor-type", OdfPackage.Text) != "as-char"
            || reader.GetAttribute("width", Svg) is null || reader.GetAttribute("height", Svg) is null
            || xml.FirstUnsupportedAttribute((Draw, "name"), (Draw, "style-name"), (Draw, "z-index"),
                (OdfPackage.Text, "anchor-type"), (Svg, "width"), (Svg, "height")) is not null)
        { return false; }

        var depth = reader.Depth;
        var image = false;
        var canAddRasterFallback = false;
        var title = false;
        var description = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { return image; }
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { return false; }
            if (reader.NodeType != XmlNodeType.Element) { continue; }
            if (xml.Is(Draw, "image"))
            {
                if (reader.GetAttribute("href", DocumentLinks.Xlink) is not { } href) { return false; }

                var media = reader.GetAttribute("mime-type", Draw);
                var vector = !image && (media is null or "image/svg+xml")
                    && href.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
                var raster = (!image || canAddRasterFallback) && HistoricalRaster(href, media);
                if (!(vector || raster) || !EmbeddedImageLink(reader)
                    || xml.FirstUnsupportedAttribute(ImageAttributes) is not null
                    || !await ReadLeafAsync(false).ConfigureAwait(false))
                { return false; }
                image = true;
                canAddRasterFallback = vector;
            }
            else if (!title && xml.Is(Svg, "title"))
            {
                if (xml.FirstUnsupportedAttribute() is not null || !await ReadLeafAsync(true).ConfigureAwait(false)) { return false; }
                title = true;
            }
            else if (!description && xml.Is(Svg, "desc"))
            {
                if (xml.FirstUnsupportedAttribute() is not null || !await ReadLeafAsync(true).ConfigureAwait(false)) { return false; }
                description = true;
            }
            else { return false; }
        }
        return false;

        static bool HistoricalRaster(string href, string? media)
        {
            if (href.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) { return media is null or "image/png"; }
            return media is null or "image/jpeg"
                && (href.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || href.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase));
        }

        async Task<bool> ReadLeafAsync(bool text)
        {
            if (reader.IsEmptyElement) { return true; }
            var childDepth = reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == childDepth) { return true; }
                if (reader.NodeType == XmlNodeType.Element || !text && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                { return false; }
            }
            return false;
        }
    }

    private static bool EmbeddedImageLink(XmlReader reader)
        => reader.GetAttribute("type", DocumentLinks.Xlink) is null or "simple"
            && reader.GetAttribute("show", DocumentLinks.Xlink) is null or "embed"
            && reader.GetAttribute("actuate", DocumentLinks.Xlink) is null or "onLoad";
    public Task<WordDrawingFrame?> ReadAsync(XmlPart xml, WordParagraphFormat paragraph, int? pageLimit, WordParagraph? equationParagraph, bool textBoxBlock)
        => ReadAsync(xml, paragraph, pageLimit, false, equationParagraph, textBoxBlock);
    public Task<WordDrawingFrame?> ReadGroupedAsync(XmlPart xml) => ReadAsync(xml, new(), null, true, null, false);

    private async Task<WordDrawingFrame?> ReadAsync(XmlPart xml, WordParagraphFormat paragraph, int? pageLimit, bool grouped,
        WordParagraph? equationParagraph, bool textBoxBlock)
    {
        var memory = context.Reserve(budget, 64 * 1024);
        WordEquation? equation = null;
        TextBoxContent? textBox = null;
        try
        {
            var reader = xml.Reader;
            var name = reader.GetAttribute("name", Draw);
            var format = styles.Find(reader.GetAttribute("style-name", Draw), stylesDocument, out var watermark);
            var anchor = reader.GetAttribute("anchor-type", OdfPackage.Text) ?? format.Anchor ?? "paragraph";
            var inlineFallback = insideTextBox && !grouped && anchor is "char" or "paragraph" or "page" or "frame";
            // Writer can apply the graphic style's anchor over the element anchor.
            var observePictureClipping = checkFloatingPictureClipping && !grouped
                && (anchor != "as-char" || format.Anchor is not (null or "as-char"));
            var page = reader.GetAttribute("anchor-page-number", OdfPackage.Text);
            var physicalPage = OdtDrawingLayout.ReadPhysicalPage(page, context);
            var left = Length("x", true, 0);
            var top = Length("y", true, 0);
            var x = left ?? 0;
            var y = top ?? 0;
            var width = Length("width", false, null);
            var height = Length("height", false, null);
            var z = reader.GetAttribute("z-index", Draw);
            var zOrder = 0U;
            if (z is not null && !uint.TryParse(z.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out zOrder))
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The drawing order exceeds the native unsigned integer range."); }
            var transformText = reader.GetAttribute("transform", Draw);
            // Writer's default Graphics style can supply a paragraph anchor for a direct frame-anchored picture.
            var picturePosition = textBoxBlock && anchor == "frame" && format.Anchor is null or "frame" or "paragraph"
                && page is null && transformText is null && format.Shadow.Visible != true
                && format.Wrap == "run-through"
                ? frameRelativePictures?.Locate(format, left, top, width, height) : null;
            xml.CheckAttributes((Draw, "name"), (Draw, "style-name"), (Draw, "z-index"), (Draw, "transform"),
                (OdfPackage.Text, "anchor-type"), (OdfPackage.Text, "anchor-page-number"), (Svg, "width"), (Svg, "height"), (Svg, "x"), (Svg, "y"));
            var supported = true;
            if (!inlineFallback && anchor is not ("as-char" or "char" or "paragraph" or "page"))
            { context.Unsupported("This image anchor has no native mapping; its frame is omitted."); supported = false; }
            if (pageLimit is { } lastPage && (anchor != "page" || physicalPage is null || physicalPage > lastPage))
            {
                context.Unsupported(lastPage == 1
                    ? "Body-level image frames require a first-page anchor in the implemented profile; the frame is omitted."
                    : "A standalone frame requires a physical page anchor in the supported page range; the frame is omitted.");
                supported = false;
            }
            if (pageLimit is null && page is not null && !(inlineFallback && anchor == "page"))
            { context.Unsupported("An explicit physical page number inside a paragraph has no mapping; the frame is omitted."); supported = false; }
            if (pageLimit is not null) { format = format with { FlowWithText = false }; }
            long owned = (name?.Length ?? 0) * 8L + (transformText?.Length ?? 0) * 8L;
            Admit(0);
            var representations = new ImageRepresentations();
            var sawImage = false;
            var multipleImages = false;
            var sawTextBox = false;
            var sawEquation = false;
            OdtPictureContour? contour = null;
            string? title = null;
            string? description = null;
            var depth = reader.Depth;
            if (!reader.IsEmptyElement)
            {
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                    if (equationParagraph is not null && xml.Is(Draw, "object"))
                    {
                        if (equation is not null || textBox is not null)
                        {
                            xml.Unsupported("An additional object in an equation or text frame is omitted.");
                            await xml.SkipElementAsync().ConfigureAwait(false);
                            continue;
                        }
                        var result = await WordEquation.ReadObjectAsync(xml, package, budget, context).ConfigureAwait(false);
                        sawEquation |= result.Recognized;
                        equation = result.Equation;
                    }
                    else if (xml.Is(Draw, "image"))
                    {
                        multipleImages |= sawImage;
                        sawImage = true;
                        if (textBox is not null || equation is not null) { await xml.SkipElementAsync().ConfigureAwait(false); continue; }
                        var href = reader.GetAttribute("href", DocumentLinks.Xlink);
                        var declared = reader.GetAttribute("mime-type", Draw);
                        PackageImage? candidate = null;
                        if (href is null)
                        { context.Unsupported("Inline binary image data has no implemented package mapping; the image is omitted."); }
                        else
                        {
                            Admit(href.Length * 8L);
                            candidate = images.Reference(href);
                            if (candidate is not null && declared is not null && declared != candidate.Media) { context.Invalid("An image element and its manifest disagree on media type."); }
                            if (!EmbeddedImageLink(reader))
                            { context.Unsupported("This embedded image link behavior is omitted."); candidate = null; }
                            representations.Add(candidate);
                        }
                        // The static renderer uses the laid-out size. Animation and image
                        // placeholders can use the unclipped frame size instead.
                        if (observePictureClipping && (candidate is null || candidate.Metrics.HasAnimationControl))
                        { HasPossiblePictureClipping = true; }
                        xml.CheckAttributes(ImageAttributes);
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
                    else if (xml.Is(Draw, "text-box"))
                    {
                        if (equation is not null)
                        {
                            xml.Unsupported("A text box in the same frame as an equation is omitted.");
                            await xml.SkipElementAsync().ConfigureAwait(false);
                            continue;
                        }
                        sawTextBox = true;
                        if (!supported || textBox is not null || representations.Selected is not null)
                        { await xml.SkipElementAsync().ConfigureAwait(false); }
                        else if (writeTextBox is null)
                        {
                            xml.Unsupported("A nested text box has no native textbox-story mapping and is omitted.");
                            await xml.SkipElementAsync().ConfigureAwait(false);
                        }
                        else
                        {
                            RejectTransform();
                            var binding = grouped ? null : bindings?.Find(name);
                            var repeated = binding is not null && suppressIdentities;
                            if (repeated)
                            { xml.Unsupported("A repeated linked text frame retains its chain binding only on the first expanded copy."); }
                            var detachedAnchor = canPlaceTextBoxPictures
                                ? OdtDrawingLayout.DetachedPictureAnchor(anchor, format, paragraph, left, top) : null;
                            var lineInheritance = TextBoxLineInheritance.None;
                            if (canPlaceTextBoxPictures && !grouped && !suppressIdentities && depth == 4 && transformText is null)
                            {
                                if (detachedAnchor is { Horizontal: "column", Vertical: "paragraph" }
                                    && format is { Anchor: null or "paragraph", HorizontalRelative: "paragraph",
                                        VerticalRelative: "paragraph", Wrap: "run-through", Behind: not true })
                                { lineInheritance = TextBoxLineInheritance.Floating; }
                                else if (ordinaryInlineOwner && anchor == "as-char" && left == 0 && top == 0
                                    && paragraph.LineSpacing is null or { Rule: WordLineSpacingRule.Auto, Value: 240 }
                                    && format is { Anchor: null or "as-char" or "paragraph", Vertical: "bottom" or "top", VerticalRelative: "baseline",
                                        Left: null or 0, Right: null or 0, Top: null or 0, Bottom: null or 0 }
                                    && (format.Vertical == "bottom" || format is { Left: 0, Right: 0, Top: 0, Bottom: 0 }))
                                { lineInheritance = TextBoxLineInheritance.InlinePairedMargins; }
                            }
                            textBox = await OdtTextBoxReader.ReadAsync(xml, format, width, height, boxWidth, grouped, anchor == "as-char",
                                repeated ? null : binding, repeated, canPlaceTextBoxPictures, lineInheritance,
                                detachedAnchor, writeTextBox, Admit, context).ConfigureAwait(false);
                            if (textBox?.Shape.Label is { } buffer)
                            { owned = checked(owned + buffer.Capacity + (textBox.Pictures?.Bytes ?? 0)); }
                        }
                    }
                    else if (xml.Is(Draw, "contour-polygon") || xml.Is(Draw, "contour-path"))
                    {
                        if (contour is not null) { context.Invalid("A frame contour is duplicated."); }
                        contour = OdtPictureContour.Read(xml, xml.Is(Draw, "contour-path"), context);
                        owned = checked(owned + contour.Data.Length * 8L + 128);
                        Admit(0);
                        await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
                    }
                    else if (xml.Is(Svg, "title") || xml.Is(Svg, "desc"))
                    {
                        var isTitle = reader.LocalName == "title";
                        if (isTitle ? title is not null : description is not null) { context.Invalid("Image alternative text metadata is duplicated."); }
                        var metadata = await MetadataAsync().ConfigureAwait(false);
                        if (isTitle) { title = metadata; } else { description = metadata; }
                    }
                    else if (reader.NodeType == XmlNodeType.Element)
                    { context.Unsupported("This frame child and its text/content have no image mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                    else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("An image frame contains unexpected character data."); }
                }
            }
            var selected = representations.Selected;
            if (equation is null && textBox is null && selected is { Primary.IsSvg: false })
            { watermark?.ObserveUse(); }
            var usesContour = !grouped && OdtDrawingLayout.UsesContour(anchor, format);
            var canWritePolygon = usesContour && supported && equation is null && textBox is null
                && selected is { Primary: { IsSvg: false, Metrics: { HasExif: false, HasAnimationControl: false } } }
                && width is > 0 && height is > 0 && transformText is null && format.Wrap != "dynamic"
                && format.ImageCrop is not { IsEmpty: false } && format.FlipHorizontal != true && format.FlipVertical != true;
            var polygon = contour?.Resolve(selected?.Metrics ?? ImageMetrics.Unspecified, canWritePolygon, memory, owned, context);
            if ((contour is not null || usesContour) && polygon is null)
            {
                context.Unsupported(contour is { IsPath: true }
                    ? "This frame contour path has no qualified native picture-wrap mapping. Lossy conversion omits the contour."
                    : "This frame contour has no qualified native picture-wrap mapping. Lossy conversion omits the contour.");
            }
            if (equation is not null && equationParagraph is not null)
            {
                if (anchor != "as-char" || format.Anchor is not (null or "as-char") || !supported
                    || format with { WrapContour = null, WrapContourOutside = null, HasConnectorRoutingDistances = false } != new GraphicFormat { Anchor = format.Anchor }
                    || width.HasValue || height.HasValue || x != 0 || y != 0 || transformText is not null)
                { context.Unsupported("The equation's frame placement or formatting has no native mapping; the equation is kept inline using Word math layout."); }
                if (name is not null || title is not null || description is not null)
                { context.Unsupported("The equation's drawing name or alternative text has no native mapping and is omitted."); }
                if (representations.Selected is not null)
                { context.Unsupported("An image preceding the equation is omitted; the editable equation is retained."); }
                if (equation.HasTransparency) { properties.UseTextOpacity(); }
                await equationParagraph.EquationAsync(equation).ConfigureAwait(false);
                memory.Dispose();
                return null;
            }
            if (textBox is { } text)
            {
                if (text.Shape.TextBoxLink is not null && name is not null) { bindings?.Use(name); }
                var id = images.NextDrawingId();
                var textName = name ?? "Text Box";
                var textLayout = grouped ? new OdtDrawingLayout(text.Shape.Format, "margin", "paragraph", 0)
                    : OdtDrawingLayout.Resolve(anchor, text.Shape.Format, paragraph, text.Height, y, "text frame", context);
                var member = new WordDrawingMember(id, textName, title, description, new(x, y, text.Width, text.Height), text.Shape);
                if (text.Pictures is { Detached.Count: > 0 })
                {
                    var anchors = text.Shape.Format.Behind == true
                        ? "foreground pictures use separate anchors in front of body text"
                        : "background pictures use separate behind-text anchors";
                    context.Unsupported($"Fixed {anchors} in Word. Lossy conversion preserves their initial positions. Moving the text frame leaves the pictures in place.");
                }
                if (text.Pictures is { Grouped.Count: > 0 } pictures)
                {
                    context.Unsupported("Fixed frame-relative pictures use an editable group in Word. Lossy conversion retains their offsets within the frame and uses Word's group resizing and stacking.");
                    var box = new WordDrawingBox(0, 0, text.Width, text.Height);
                    member = new(images.NextDrawingId(), textName, title, description, box,
                        pictures.BuildGroup(member with { Box = box }, context));
                }
                var frame = new WordShapeFrame(memory, member, text.Pictures?.Grouped ?? [])
                {
                    Id = member.Id, Name = textName, Title = title, Description = description, Anchor = anchor, PhysicalPage = physicalPage,
                    Width = text.Width, Height = text.Height, X = x, Y = y, Format = textLayout.Format,
                    Shadow = text.Shape.Shadow, HorizontalRelative = textLayout.Horizontal, VerticalRelative = textLayout.Vertical,
                    Baseline = textLayout.Baseline, ZOrder = zOrder, DetachedPictures = text.Pictures?.Detached ?? []
                };
                textBox = null;
                return frame;
            }
            if (!supported || selected is not { } image)
            {
                if (!sawTextBox) { RejectTransform(); }
                if (supported && !sawTextBox && !sawEquation) { context.Unsupported("The frame has no supported image payload and is omitted."); }
                memory.Dispose(); return null;
            }
            if (textBoxBlock && picturePosition is null)
            {
                context.Unsupported("A standalone picture inside a text frame requires its own inline paragraph in Word. Lossy conversion retains the picture in that paragraph.");
            }
            else if (inlineFallback && picturePosition is null)
            {
                context.Unsupported("Word lays out pictures inside text frames inline. Lossy conversion retains the picture in the frame's text flow.");
            }
            var hasFramePaint = format.Shape.Stroke is not (null or "none") || format.Shape.Fill is not (null or "none") || format.Shape.FillOpacity is not (null or 100000)
                || format.Background is not (null or "transparent") || format.HasVisibleBorder
                || (format.Shape.Left ?? 0) != 0 || (format.Shape.Right ?? 0) != 0 || (format.Shape.Top ?? 0) != 0 || (format.Shape.Bottom ?? 0) != 0;
            if (hasFramePaint)
            { context.Unsupported("Unmapped image frame paint or padding is omitted."); }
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
            var crop = format.ImageCrop?.Resolve(image, ref intrinsicX, ref intrinsicY, context);
            var resolvedWidth = width ?? Coordinate(height is { } h ? h * intrinsicX / intrinsicY : intrinsicX);
            var resolvedHeight = height ?? Coordinate(width is { } w ? w * intrinsicY / intrinsicX : intrinsicY);
            var layout = grouped || inlineFallback ? new OdtDrawingLayout(format, "margin", "paragraph", 0)
                : OdtDrawingLayout.Resolve(anchor, format, paragraph, resolvedHeight, y, "image", context);
            if (picturePosition?.DetachedAnchor is { } origin)
            { layout = new(format with { Horizontal = "from-left", Vertical = "from-top" }, origin.Horizontal, origin.Vertical, 0); }
            var rotation = 0;
            if (transformText is not null)
            {
                if (grouped || anchor == "as-char" || width is not > 0 || height is not > 0
                    || (format.HorizontalRelative ?? anchor) != "page" || (format.VerticalRelative ?? anchor) != "page"
                    || format.Horizontal is not (null or "from-left") || format.Vertical is not (null or "from-top")
                    || format.Wrap != "run-through")
                { RejectTransform(); }
                else if (OdfPictureTransform.Read(transformText, context) is { } transform)
                {
                    var placement = transform.Place(x, y, resolvedWidth, resolvedHeight);
                    x = Position(placement.X);
                    y = Position(placement.Y);
                    rotation = placement.Rotation;
                }
            }
            var approximate = watermark is not null && canPlaceTextBoxPictures && !grouped && anchor == "paragraph"
                && !multipleImages && image.Primary.Metrics.IsSimpleOpaquePng && width is > 0 && height is > 0
                && format.ImageOpacity is null or 100000 && format.ImageCrop is not { IsEmpty: false }
                && transformText is null && format.FlipHorizontal != true && format.FlipVertical != true
                && !hasFramePaint && format.Shadow.Visible != true && contour is null;
            return new ImageFrame(memory)
            {
                Image = image, Crop = crop, Rotation = rotation, WrapPolygon = polygon, ClipToWrapPolygon = !noClippingWithWrapPolygon,
                Watermark = approximate ? watermark : null,
                Id = images.NextDrawingId(), Name = name ?? "Picture", Title = title, Description = description,
                Format = layout.Format, Anchor = inlineFallback && picturePosition is null ? "as-char" : anchor, PhysicalPage = physicalPage,
                Width = resolvedWidth, Height = resolvedHeight, X = picturePosition?.X ?? x, Y = picturePosition?.Y ?? y,
                Shadow = format.Shadow.Resolve(context),
                HorizontalRelative = layout.Horizontal, VerticalRelative = layout.Vertical, Baseline = layout.Baseline, ZOrder = zOrder
            };

            int? Length(string attribute, bool negative, int? missing)
                => reader.GetAttribute(attribute, Svg) is { } value ? properties.Length(value, 12700, negative) : missing;
            int Coordinate(decimal value) { if (value < 0 || value > int.MaxValue) { Limit(); } return (int)decimal.Round(value, 0, MidpointRounding.AwayFromZero); }
            int Position(decimal value)
            {
                if (value is < int.MinValue or > int.MaxValue) { Limit(); }
                return (int)decimal.Round(value, 0, MidpointRounding.AwayFromZero);
            }
            void RejectTransform()
            {
                if (transformText is not null)
                { context.Unsupported("Drawing transforms require an ungrouped fixed-size picture with physical page offsets and run-through wrapping. The transform is omitted."); }
            }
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
        finally
        {
            equation?.Dispose();
            textBox?.Pictures?.Dispose();
        }
    }
}

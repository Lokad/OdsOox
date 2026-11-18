using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdsDrawingReader(OdfPackage package, SheetNames sheets, PackageImages images, SpreadsheetStyles styles,
    IMemoryBudget budget, ConversionContext context, OdfWritingMode anchorDirection)
{
    public const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const string Xlink = "http://www.w3.org/1999/xlink";

    public static bool IsDrawingElement(XmlReader reader) => reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == Draw
        && reader.LocalName is "frame" or "rect" or "ellipse" or "circle" or "line" or "polygon" or "polyline" or "path" or "regular-polygon";

    public async Task ReadAsync(XmlPart xml, SheetDrawings pictures, string sheet, int column, int row, int columns, int rows)
    {
        using var memory = context.Reserve(budget, 65536);
        var r = xml.Reader;
        var source = r.LocalName;
        var shape = source != "frame";
        var line = source == "line";
        var partial = false;
        var circleKind = "full";
        if (source is "circle" or "ellipse" && r.GetAttribute("kind", Draw) is { } kindText)
        {
            var kind = kindText.AsSpan().Trim(" \t\r\n");
            if (kind is not ("full" or "section" or "cut" or "arc")) { context.Invalid("The circle or ellipse kind is invalid."); }
            partial = kind is not "full";
            circleKind = kind.ToString();
        }
        var sourceName = r.GetAttribute("name", Draw);
        var name = sourceName ?? (shape ? "Shape" : "Picture");
        var graphicStyle = r.GetAttribute("style-name", Draw);
        var style = styles.Layout(StyleFamily.Graphic, graphicStyle);
        var paragraphStyle = r.GetAttribute("text-style-name", Draw);
        var endText = r.GetAttribute("end-cell-address", OdfPackage.Table);
        long owned = checked(name.Length * 8L + (endText?.Length ?? 0) * 16L);
        context.Grow(memory, checked(65536 + owned));
        var x = Length("x", true) ?? 0; var y = Length("y", true) ?? 0;
        decimal? derivedWidth = null, derivedHeight = null;
        var radial = source is "circle" or "ellipse" && (r.GetAttribute("cx", Svg) is not null || r.GetAttribute("cy", Svg) is not null
            || r.GetAttribute(source == "circle" ? "r" : "rx", Svg) is not null || r.GetAttribute("ry", Svg) is not null);
        if (radial)
        {
            var supported = true;
            var cx = CenterLength("cx", true); var cy = CenterLength("cy", true);
            var rx = CenterLength(source == "circle" ? "r" : "rx", false); var ry = source == "circle" ? rx : CenterLength("ry", false);
            if (!supported)
            {
                context.Unsupported("A circle or ellipse center/radius length has no native mapping; the whole shape is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false); return;
            }
            x = OdfDrawingLength.Round(cx - rx, true, context); y = OdfDrawingLength.Round(cy - ry, true, context);
            derivedWidth = 2 * rx; derivedHeight = 2 * ry;

            decimal CenterLength(string attribute, bool negative)
            {
                var value = r.GetAttribute(attribute, Svg); if (value is null) { context.Invalid("Center/radius geometry requires both centers and all radii."); }
                if (!OdfDrawingLength.TryReadValue(value, context, out var result)) { supported = false; }
                if (!negative && result < 0) { context.Invalid("A circle or ellipse radius must not be negative."); }
                return result;
            }
        }
        var flipHorizontal = !shape && style.PictureFlipHorizontal == true; var flipVertical = !shape && style.PictureFlipVertical == true;
        if (line)
        {
            var x1 = Endpoint("x1"); var y1 = Endpoint("y1"); var x2 = Endpoint("x2"); var y2 = Endpoint("y2");
            x = Math.Min(x1, x2); y = Math.Min(y1, y2); derivedWidth = checked(Math.Max(x1, x2) - x); derivedHeight = checked(Math.Max(y1, y2) - y);
            flipHorizontal ^= x2 < x1; flipVertical ^= y2 < y1;
        }
        DrawingMarker? start = column == 0 ? null : new(column - 1, row - 1, x, y);
        DrawingMarker? end = null;
        if (endText is not null)
        {
            if (start is null) { context.Unsupported("A sheet-level image has an endpoint without a starting cell; its fixed extent is retained."); }
            else if (OdfCellAddress.ReadReference(endText.AsSpan(), sheet, context) is { } point)
            {
                var endX = r.GetAttribute("end-x", OdfPackage.Table);
                var endY = r.GetAttribute("end-y", OdfPackage.Table);
                if (endX is null || endY is null) { context.Invalid("A cell-resizing picture requires both endpoint offsets."); }
                end = new DrawingMarker(point.Column - 1, point.Row - 1, Measure(endX, true) ?? 0, Measure(endY, true) ?? 0)
                { AbsoluteColumn = point.AbsoluteColumn, AbsoluteRow = point.AbsoluteRow };
                if (end.Value.Column < start.Value.Column || end.Value.Row < start.Value.Row
                    || end.Value.Column == start.Value.Column && end.Value.X < x
                    || end.Value.Row == start.Value.Row && end.Value.Y < y)
                { context.Unsupported("Reversed image endpoints have no qualified native mapping; its fixed extent is retained."); end = null; }
            }
        }
        else if (r.GetAttribute("end-x", OdfPackage.Table) is not null || r.GetAttribute("end-y", OdfPackage.Table) is not null)
        { context.Invalid("Image endpoint offsets require an endpoint cell."); }
        // ODF 19.636/19.637: explicit cell endpoints supersede the shape size attributes.
        var width = end is null ? (derivedWidth is { } knownWidth ? OdfDrawingLength.Round(knownWidth, false, context) : Length("width", false)) : null;
        var height = end is null ? (derivedHeight is { } knownHeight ? OdfDrawingLength.Round(knownHeight, false, context) : Length("height", false)) : null;
        var arc = source is "circle" or "ellipse"
            ? OdsDrawingArc.Read(circleKind, r.GetAttribute("start-angle", Draw), r.GetAttribute("end-angle", Draw), context) : null;
        if (partial && arc is null)
        {
            await xml.SkipElementAsync().ConfigureAwait(false); return;
        }
        if (partial && (end is null && (width.GetValueOrDefault() == 0 || height.GetValueOrDefault() == 0)
            || end is { } last && start is { } first && (last.Column == first.Column && last.X == first.X || last.Row == first.Row && last.Y == first.Y)))
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Collapsed partial ellipse bounds have no qualified native contour."); }
        var radius = shape && r.GetAttribute("corner-radius", Draw) is { } corner ? Measure(corner, false) : null;
        var isPath = source is "polygon" or "polyline" or "path" or "regular-polygon";
        var path = isPath ? ReadPath() : null;
        if (isPath && path is null) { await xml.SkipElementAsync().ConfigureAwait(false); return; }
        if (path?.MixedClosure == true && style.Shape.Fill == "solid")
        {
            context.Unsupported("A filled path mixing open and closed contours has no qualified native mapping; the whole shape is omitted.");
            await xml.SkipElementAsync().ConfigureAwait(false); return;
        }
        var zText = r.GetAttribute("z-index", Draw); uint order = 0;
        if (zText is not null && !uint.TryParse(zText.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out order))
        { Limit("The image stacking order exceeds the native unsigned integer range."); }
        if (r.GetAttribute("transform", Draw) is not null) { context.Unsupported("Image matrix transforms have no qualified mapping and are omitted."); }
        if (r.GetAttribute("anchor-type", OdfPackage.Text) is { } anchor && anchor != (start is null ? "page" : "paragraph"))
        { context.Unsupported("This spreadsheet image anchor policy has no qualified mapping; its physical worksheet anchor is retained."); }
        if (r.GetAttribute("anchor-page-number", OdfPackage.Text) is not null)
        { context.Unsupported("A physical print-page image anchor has no native worksheet mapping; its sheet position is retained."); }
        List<(string Namespace, string Name)> attributes = [(Draw, "name"), (Draw, "style-name"), (Draw, "z-index"), (Draw, "transform"),
            (OdfPackage.Table, "end-cell-address"), (OdfPackage.Table, "end-x"), (OdfPackage.Table, "end-y"),
            (OdfPackage.Text, "anchor-type"), (OdfPackage.Text, "anchor-page-number")];
        if (line) { attributes.AddRange([(Svg, "x1"), (Svg, "y1"), (Svg, "x2"), (Svg, "y2")]); }
        else if (radial)
        {
            attributes.AddRange([(Svg, "cx"), (Svg, "cy")]);
            if (source == "circle") { attributes.Add((Svg, "r")); } else { attributes.AddRange([(Svg, "rx"), (Svg, "ry")]); }
        }
        else { attributes.AddRange([(Svg, "x"), (Svg, "y"), (Svg, "width"), (Svg, "height")]); }
        if (source is "circle" or "ellipse") { attributes.AddRange([(Draw, "kind"), (Draw, "start-angle"), (Draw, "end-angle")]); }
        attributes.Add((Draw, "text-style-name"));
        if (source == "rect") { attributes.Add((Draw, "corner-radius")); }
        if (source == "regular-polygon") { attributes.AddRange([(Draw, "corners"), (Draw, "concave"), (Draw, "sharpness")]); }
        else if (path is not null) { attributes.Add((Svg, "viewBox")); attributes.Add(source == "path" ? (Svg, "d") : (Draw, "points")); }
        xml.CheckAttributes(attributes.ToArray());
        string? title = null, description = null;
        if (shape)
        {
            using var scratch = new RowBuffer(budget, context);
            if (await ReadShapeAsync(scratch, false).ConfigureAwait(false) is { } content) { AddShape(content); }
            return;
        }
        var representations = new ImageRepresentations();
        var imagePayload = false;
        var objectSeen = false;
        SpreadsheetChartContent? chart = null;
        var depth = r.Depth;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (xml.Is(Draw, "image"))
                {
                    if (chart is not null)
                    {
                        xml.Unsupported("The chart's image replacement is omitted while the live chart is retained.");
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    if (!imagePayload)
                    {
                        if (style.Shape.Fill is not (null or "none") || style.Shape.Stroke is not (null or "none"))
                        { context.Unsupported("Graphic fill or stroke on an image frame has no qualified mapping; the original image is retained."); }
                        if (style.Shape.StrokeJoin is not null || style.Shape.StrokeCap is not null)
                        { context.Unsupported("Graphic stroke caps and joins on an image frame have no qualified mapping; the original image is retained."); }
                        if (paragraphStyle is not null) { context.Unsupported("An image frame has no native text-style selection; the original image is retained."); }
                    }
                    imagePayload = true;
                    var href = r.GetAttribute("href", Xlink); var media = r.GetAttribute("mime-type", Draw);
                    PackageImage? candidate = null;
                    if (href is null) { context.Unsupported("Inline image binary data has no implemented package mapping and is omitted."); }
                    else
                    {
                        context.Grow(memory, checked(65536 + owned + href.Length * 16L));
                        candidate = images.Reference(href);
                        if (candidate is not null && media is not null && media != candidate.Media) { context.Invalid("An image element and its manifest disagree on media type."); }
                    }
                    if (r.GetAttribute("type", Xlink) is not (null or "simple") || r.GetAttribute("show", Xlink) is not (null or "embed")
                        || r.GetAttribute("actuate", Xlink) is not (null or "onLoad"))
                    { context.Unsupported("This image link behavior is omitted."); candidate = null; }
                    representations.Add(candidate);
                    xml.CheckAttributes((Xlink, "href"), (Xlink, "type"), (Xlink, "show"), (Xlink, "actuate"), (Draw, "mime-type"));
                    if (!r.IsEmptyElement)
                    {
                        var imageDepth = r.Depth;
                        while (await xml.ReadAsync().ConfigureAwait(false))
                        {
                            if (r.NodeType == XmlNodeType.EndElement && r.Depth == imageDepth) { break; }
                            if (r.NodeType == XmlNodeType.Element)
                            { context.Unsupported("This image-associated content is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                            else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text inside an image payload reference."); }
                        }
                    }
                }
                else if (xml.Is(Draw, "object"))
                {
                    if (objectSeen || imagePayload)
                    {
                        xml.Unsupported("A chart object must precede its frame's image replacements.");
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    objectSeen = true;
                    var chartReader = new OdsChartReader(package, budget, memory, owned, context);
                    chart = await chartReader.ReadObjectAsync(xml, sheet).ConfigureAwait(false);
                    owned = checked(owned + chartReader.RetainedBytes);
                }
                else if (xml.Is(Draw, "text-box"))
                {
                    if (imagePayload || objectSeen) { context.Invalid("A drawing frame cannot combine a text box with images or objects."); }
                    xml.CheckAttributes();
                    using var scratch = new RowBuffer(budget, context);
                    var content = await ReadShapeAsync(scratch, true).ConfigureAwait(false);
                    // Keep borrowed paragraph storage admitted until late frame metadata has
                    // been read and the complete drawing is transferred to its sheet owner.
                    while (await xml.ReadAsync().ConfigureAwait(false))
                    {
                        if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                        if (xml.Is(Svg, "title") || xml.Is(Svg, "desc")) { await AlternativeAsync(false).ConfigureAwait(false); }
                        else if (xml.Is(Draw, "text-box") || xml.Is(Draw, "image"))
                        { context.Invalid("A drawing frame has multiple primary text/image payloads."); }
                        else if (r.NodeType == XmlNodeType.Element)
                        { context.Unsupported("This frame child and its content have no native text-box mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                        else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a text-box frame."); }
                    }
                    name = sourceName ?? "Text box";
                    if (content is not null) { AddShape(content); }
                    return;
                }
                else if (xml.Is(Svg, "title") || xml.Is(Svg, "desc"))
                {
                    await AlternativeAsync(false).ConfigureAwait(false);
                }
                else if (r.NodeType == XmlNodeType.Element)
                { context.Unsupported("This frame child and its content have no native image mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in an image frame."); }
            }
        }
        if (chart is not null)
        {
            if (end is null && (width is not > 0 || height is not > 0))
            { context.Unsupported("A chart frame needs positive extents or cell endpoints and is omitted."); return; }
            if (paragraphStyle is not null || flipHorizontal || flipVertical || style.PictureOpacity is not (null or 100000)
                || style.Shape.Fill is not (null or "none") || style.Shape.Stroke is not (null or "none") || style.Shape.Shadow.Resolve(context) is not null)
            { context.Unsupported("Unmapped chart frame effects are omitted."); }
            if (chart.Categories is { } categories) { sheets.RequireChartSource(categories.Sheet); }
            foreach (var series in chart.Series)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                sheets.RequireChartSource(series.Values.Sheet);
                if (series.Label is { } label) { sheets.RequireChartSource(label.Sheet); }
                if (series.XCoordinates is { } coordinates) { sheets.RequireChartSource(coordinates.Sheet); }
            }
            name = sourceName ?? "Chart";
            pictures.Add(new(chart, name, title, description, start, end, x, y, width ?? 0, height ?? 0, order, false, false), columns, rows);
            return;
        }
        if (representations.Selected is not { } image)
        {
            if (!objectSeen || imagePayload) { context.Unsupported("The frame contains no supported image payload and is omitted."); }
            return;
        }
        if (end is null && (width is null || height is null) && image.Raster is null)
        { context.Unsupported("An SVG frame without a raster alternative requires explicit dimensions or cell endpoints; this frame is omitted."); return; }
        if (end is null && (width is null || height is null))
        { context.Unsupported("Missing image dimensions have no qualified layout mapping; intrinsic/aspect dimensions are used only with loss permission."); }
        var metrics = image.Metrics;
        var intrinsicX = metrics.Width * 914400m / metrics.DpiX; var intrinsicY = metrics.Height * 914400m / metrics.DpiY;
        var resolvedWidth = end is not null ? 0 : width ?? Coordinate(height is { } h ? h * intrinsicX / intrinsicY : intrinsicX, false);
        var resolvedHeight = end is not null ? 0 : height ?? Coordinate(width is { } w ? w * intrinsicY / intrinsicX : intrinsicY, false);
        pictures.Add(new(new SpreadsheetImageContent(image, style.PictureOpacity ?? 100000) { Shadow = style.Shape.Shadow.Resolve(context) }, name, title, description, start, end, x, y, resolvedWidth, resolvedHeight, order,
            style.PictureFlipHorizontal == true, style.PictureFlipVertical == true), columns, rows);

        long? Length(string attribute, bool negative) => r.GetAttribute(attribute, Svg) is { } value ? Measure(value, negative) : null;
        long? Measure(string value, bool negative) => OdfDrawingLength.Read(value, negative, context);
        long Coordinate(decimal value, bool negative) => OdfDrawingLength.Round(value, negative, context);
        void Limit(string message) => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, message);
        long Endpoint(string attribute)
        {
            var raw = r.GetAttribute(attribute, Svg);
            if (raw is null) { context.Invalid("A line requires all four endpoint coordinates."); }
            return Measure(raw, true) ?? 0;
        }
        void AddShape(SpreadsheetShapeContent content) => pictures.Add(new(content, name, title, description, start, end, x, y,
            width ?? 0, height ?? 0, order, shape && flipHorizontal, shape && flipVertical), columns, rows);
        async Task<SpreadsheetShapeContent?> ReadShapeAsync(RowBuffer scratch, bool textBox)
        {
            List<DrawingParagraph> paragraphs = [];
            var baseParagraph = styles.Layout(StyleFamily.Paragraph, paragraphStyle);
            var defaults = styles.Layout(StyleFamily.Paragraph, null);
            var declared = styles.Declared(StyleFamily.Paragraph, paragraphStyle);
            var graphic = styles.Declared(StyleFamily.Graphic, graphicStyle);
            var defaultDirection = declared.Direction ?? graphic.Direction ?? defaults.Direction ?? style.Direction;
            var automaticDirection = declared.AutomaticDirection ?? graphic.AutomaticDirection ?? defaults.AutomaticDirection ?? style.AutomaticDirection;
            var automaticDirectionReported = false;
            var depth = r.Depth;
            if (!r.IsEmptyElement)
            {
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                    if (xml.Is(Svg, "title") || xml.Is(Svg, "desc"))
                    {
                        await AlternativeAsync(true).ConfigureAwait(false);
                    }
                    else if (xml.Is(OdfPackage.Text, "p"))
                    {
                        scratch.Retain(512);
                        var local = r.GetAttribute("style-name", OdfPackage.Text);
                        var paragraph = local is null ? baseParagraph : baseParagraph.Overlay(styles.Layout(StyleFamily.Paragraph, local));
                        xml.CheckAttributes((OdfPackage.Text, "style-name"));
                        var text = new CellTextBuilder(scratch, context, int.MaxValue); text.BeginParagraph();
                        var paragraphDepth = r.Depth;
                        if (!r.IsEmptyElement)
                        {
                            while (await xml.ReadAsync().ConfigureAwait(false))
                            {
                                if (r.NodeType == XmlNodeType.EndElement && r.Depth == paragraphDepth) { break; }
                                if (r.NodeType == XmlNodeType.EndElement) { text.Exit(r.Depth); }
                                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                                {
                                    int count;
                                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0) { text.AppendCharacters(xml.TextChunk(count)); }
                                }
                                else if (await OdsTextTokens.ReadAsync(xml, text, styles, context).ConfigureAwait(false)) { }
                                else if (r.NodeType == XmlNodeType.Element)
                                { context.Unsupported("This shape text element and its content are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                            }
                        }
                        text.EndParagraph();
                        var localDirection = styles.Declared(StyleFamily.Paragraph, local);
                        if (!automaticDirectionReported && (localDirection.AutomaticDirection ?? automaticDirection) == true)
                        {
                            context.Unsupported("Automatic paragraph-direction changes after editing have no qualified native mapping; the saved writing mode is retained.");
                            automaticDirectionReported = true;
                        }
                        paragraphs.Add(new(text.RetainText(), paragraph.Horizontal ?? style.Horizontal ?? ((localDirection.Direction ?? defaultDirection) is null ? "left" : "start"),
                            styles.HeaderFonts(FontSet.Initial, style.Font.Overlay(paragraph.Font)), text.RetainRuns()) { Direction = localDirection.Direction ?? defaultDirection });
                    }
                    else if (r.NodeType == XmlNodeType.Element)
                    { context.Unsupported("This drawing child and its content have no native shape mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                    else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a drawing shape."); }
                }
            }
            if (end is null && (width is null || height is null))
            { context.Unsupported("A drawing shape requires explicit dimensions or cell endpoints; the shape is omitted."); return null; }
            var format = style.Shape;
            if (textBox && (format.GrowHeight == true || format.GrowWidth == true))
            { context.Unsupported("Automatic text-box growth axes have no qualified native mapping; fixed frame geometry and all text are retained."); }
            if (!line && format.Fill is null || format.Stroke is null)
            { context.Unsupported("An unspecified shape paint policy has no qualified default; transparent fill and no stroke are used where absent."); }
            if (!line && format.Fill == "solid" && format.FillColor is null || format.Stroke == "solid" && format.StrokeColor is null)
            { context.Unsupported("A solid shape paint requires an explicit color; the incomplete paint is omitted."); }
            var shadow = format.Shadow.Resolve(context);
            var preset = source switch { "rect" or "frame" => "rect", "ellipse" or "circle" => "ellipse", "line" => "line", "regular-polygon" => "polygon", "polygon" or "polyline" or "path" => source, _ => throw new InvalidOperationException("Unexpected shape source.") };
            if (partial) { preset = circleKind switch { "arc" => "arc", "cut" => "chord", _ => "pie" }; }
            long? cornerRadius = null;
            if (source == "rect" && radius > 0)
            {
                preset = "roundRect"; cornerRadius = radius;
            }
            var direction = style.Direction;
            if (direction == OdfWritingMode.ContainingLayout) { direction = anchorDirection; }
            if (direction is null && paragraphs.Count != 0 && paragraphs[0].Direction is { } uniform && OdfLexical.IsVertical(uniform)
                && paragraphs.All(p => p.Direction == uniform)) { direction = uniform; }
            if (direction is null && paragraphs.Count == 0 && defaultDirection is { } caretMode && OdfLexical.IsVertical(caretMode)) { direction = caretMode; }
            var orientationReported = false;
            CheckOrientation(defaultDirection);
            foreach (var paragraph in paragraphs) { CheckOrientation(paragraph.Direction); }
            void CheckOrientation(OdfWritingMode? paragraphDirection)
            {
                if (!orientationReported && paragraphDirection is { } mode && mode != OdfWritingMode.ContainingLayout
                    && (OdfLexical.IsVertical(mode) || direction is { } bodyMode && OdfLexical.IsVertical(bodyMode)) && mode != direction)
                {
                    context.Unsupported("Mixed paragraph text orientations cannot share one native shape text body; the shape's text orientation and all label text are retained.");
                    orientationReported = true;
                }
            }
            if (paragraphs.Count == 0 && automaticDirection == true)
            { context.Unsupported("Automatic paragraph-direction changes after editing have no qualified native mapping; the saved writing mode is retained."); }
            var defaultRightToLeft = defaultDirection is null ? (bool?)null : defaultDirection == OdfWritingMode.RightToLeft
                || defaultDirection == OdfWritingMode.ContainingLayout && direction == OdfWritingMode.RightToLeft;
            for (var index = 0; index < paragraphs.Count; index++)
            { if (paragraphs[index].Direction == OdfWritingMode.ContainingLayout) { paragraphs[index] = paragraphs[index] with { Direction = direction ?? OdfWritingMode.LeftToRight }; } }
            return new SpreadsheetShapeContent(preset, cornerRadius, format, styles.HeaderFonts(FontSet.Initial, style.Font), paragraphs)
                {
                    Shadow = shadow, Path = path, Arc = arc, TextBox = textBox, Direction = direction, DefaultRightToLeft = defaultRightToLeft,
                    DefaultAlignment = paragraphs.Count == 0 && (defaultDirection is not null || textBox
                        && (declared.Horizontal ?? graphic.Horizontal ?? defaults.Horizontal ?? style.Horizontal) is not null)
                        ? declared.Horizontal ?? graphic.Horizontal ?? defaults.Horizontal ?? style.Horizontal ?? "start" : null
                };
        }
        async Task AlternativeAsync(bool drawing)
        {
            var isTitle = xml.Is(Svg, "title");
            if (isTitle ? title is not null : description is not null)
            { context.Invalid(drawing ? "Drawing alternative metadata is duplicated." : "Image alternative metadata is duplicated."); }
            var text = await MetadataAsync().ConfigureAwait(false);
            if (isTitle) { title = text; } else { description = text; }
        }
        SpreadsheetShapePath? ReadPath()
        {
            SpreadsheetShapePath? result;
            if (source == "regular-polygon")
            {
                result = OdsRegularPolygon.Read(r.GetAttribute("corners", Draw), r.GetAttribute("concave", Draw), r.GetAttribute("sharpness", Draw), memory, owned, context);
            }
            else
            {
                var box = r.GetAttribute("viewBox", Svg);
                var data = source == "path" ? r.GetAttribute("d", Svg) : r.GetAttribute("points", Draw);
                if (box is null || data is null) { context.Invalid("A drawing path requires a view box and coordinate sequence."); }
                result = new OdsDrawingPath(source, data, memory, owned, context).Read(box);
            }
            if (result is not null) { owned = checked(owned + 128L + result.Commands.Count * 8L + result.Points.Count * 16L); context.Grow(memory, checked(65536 + owned)); }
            return result;
        }
        async Task<string> MetadataAsync()
        {
            xml.CheckAttributes(); if (r.IsEmptyElement) { return ""; } var text = new StringBuilder(); var metadataDepth = r.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == metadataDepth) { break; }
                if (r.NodeType == XmlNodeType.Element)
                { context.Unsupported("Nested image alternative metadata and its content are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    { context.Grow(memory, checked(65536 + owned + (text.Length + (long)count) * 8L)); text.Append(xml.TextChunk(count)); }
                }
            }
            owned = checked(owned + text.Length * 8L); return text.ToString();
        }
    }
}

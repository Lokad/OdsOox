using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdsDrawingReader(PackageImages images, SpreadsheetStyles styles, IMemoryBudget budget, ConversionContext context)
{
    public const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const string Xlink = "http://www.w3.org/1999/xlink";

    public async Task ReadAsync(XmlPart xml, SheetDrawings pictures, string sheet, int column, int row, int columns, int rows)
    {
        using var memory = context.Reserve(budget, 65536);
        var r = xml.Reader;
        var source = r.LocalName;
        var shape = source != "frame";
        var line = source == "line";
        var name = r.GetAttribute("name", Draw) ?? (shape ? "Shape" : "Picture");
        var style = styles.Layout(StyleFamily.Graphic, r.GetAttribute("style-name", Draw));
        var paragraphStyle = shape ? r.GetAttribute("text-style-name", Draw) : null;
        var endText = r.GetAttribute("end-cell-address", OdfPackage.Table);
        long owned = checked(name.Length * 8L + (endText?.Length ?? 0) * 16L);
        context.Grow(memory, checked(65536 + owned));
        var x = Length("x", true) ?? 0; var y = Length("y", true) ?? 0;
        long? lineWidth = null, lineHeight = null;
        var flipHorizontal = !shape && style.PictureFlipHorizontal == true; var flipVertical = !shape && style.PictureFlipVertical == true;
        if (line)
        {
            var x1 = Endpoint("x1"); var y1 = Endpoint("y1"); var x2 = Endpoint("x2"); var y2 = Endpoint("y2");
            x = Math.Min(x1, x2); y = Math.Min(y1, y2); lineWidth = checked(Math.Max(x1, x2) - x); lineHeight = checked(Math.Max(y1, y2) - y);
            lineWidth = OdsDrawingLength.Round(lineWidth.Value, false, context); lineHeight = OdsDrawingLength.Round(lineHeight.Value, false, context);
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
        var width = end is null ? lineWidth ?? Length("width", false) : null;
        var height = end is null ? lineHeight ?? Length("height", false) : null;
        var radius = shape && r.GetAttribute("corner-radius", Draw) is { } corner ? Measure(corner, false) : null;
        var isPath = source is "polygon" or "polyline";
        var path = isPath ? ReadPath() : null;
        if (isPath && path is null) { await xml.SkipElementAsync().ConfigureAwait(false); return; }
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
        else { attributes.AddRange([(Svg, "x"), (Svg, "y"), (Svg, "width"), (Svg, "height")]); }
        if (shape) { attributes.Add((Draw, "text-style-name")); }
        if (source == "rect") { attributes.Add((Draw, "corner-radius")); }
        if (path is not null) { attributes.AddRange([(Draw, "points"), (Svg, "viewBox")]); }
        xml.CheckAttributes(attributes.ToArray());
        string? title = null, description = null;
        if (shape) { await ReadShapeAsync().ConfigureAwait(false); return; }
        if (style.Shape.Fill is not (null or "none") || style.Shape.Stroke is not (null or "none"))
        { context.Unsupported("Graphic fill or stroke on an image frame has no qualified mapping; the original image is retained."); }
        if (style.Shape.StrokeJoin is not null || style.Shape.StrokeCap is not null)
        { context.Unsupported("Graphic stroke caps and joins on an image frame have no qualified mapping; the original image is retained."); }
        var representations = new ImageRepresentations();
        var depth = r.Depth;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (xml.Is(Draw, "image"))
                {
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
                else if (xml.Is(Svg, "title") || xml.Is(Svg, "desc"))
                {
                    var isTitle = xml.Is(Svg, "title");
                    if (isTitle ? title is not null : description is not null) { context.Invalid("Image alternative metadata is duplicated."); }
                    var text = await MetadataAsync().ConfigureAwait(false);
                    if (isTitle) { title = text; } else { description = text; }
                }
                else if (r.NodeType == XmlNodeType.Element)
                { context.Unsupported("This frame child and its content have no native image mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in an image frame."); }
            }
        }
        if (representations.Selected is not { } image) { context.Unsupported("The frame contains no supported image payload and is omitted."); return; }
        if (end is null && (width is null || height is null) && image.Raster is null)
        { context.Unsupported("An SVG frame without a raster alternative requires explicit dimensions or cell endpoints; this frame is omitted."); return; }
        if (end is null && (width is null || height is null))
        { context.Unsupported("Missing image dimensions have no qualified layout mapping; intrinsic/aspect dimensions are used only with loss permission."); }
        var metrics = image.Metrics;
        var intrinsicX = metrics.Width * 914400m / metrics.DpiX; var intrinsicY = metrics.Height * 914400m / metrics.DpiY;
        var resolvedWidth = end is not null ? 0 : width ?? Coordinate(height is { } h ? h * intrinsicX / intrinsicY : intrinsicX, false);
        var resolvedHeight = end is not null ? 0 : height ?? Coordinate(width is { } w ? w * intrinsicY / intrinsicX : intrinsicY, false);
        pictures.Add(new(new SpreadsheetImageContent(image, style.PictureOpacity ?? 100000), name, title, description, start, end, x, y, resolvedWidth, resolvedHeight, order,
            style.PictureFlipHorizontal == true, style.PictureFlipVertical == true), columns, rows);

        long? Length(string attribute, bool negative) => r.GetAttribute(attribute, Svg) is { } value ? Measure(value, negative) : null;
        long? Measure(string value, bool negative) => OdsDrawingLength.Read(value, negative, context);
        long Coordinate(decimal value, bool negative) => OdsDrawingLength.Round(value, negative, context);
        void Limit(string message) => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, message);
        long Endpoint(string attribute)
        {
            var raw = r.GetAttribute(attribute, Svg);
            if (raw is null) { context.Invalid("A line requires all four endpoint coordinates."); }
            return Measure(raw, true) ?? 0;
        }
        async Task ReadShapeAsync()
        {
            using var scratch = new RowBuffer(budget, context);
            List<DrawingParagraph> paragraphs = [];
            var baseParagraph = styles.Layout(StyleFamily.Paragraph, paragraphStyle);
            var depth = r.Depth;
            if (!r.IsEmptyElement)
            {
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                    if (xml.Is(Svg, "title") || xml.Is(Svg, "desc"))
                    {
                        var isTitle = xml.Is(Svg, "title");
                        if (isTitle ? title is not null : description is not null) { context.Invalid("Drawing alternative metadata is duplicated."); }
                        var text = await MetadataAsync().ConfigureAwait(false);
                        if (isTitle) { title = text; } else { description = text; }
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
                        paragraphs.Add(new(text.RetainText(), paragraph.Horizontal ?? style.Horizontal ?? "left",
                            styles.HeaderFonts(FontSet.Initial, style.Font.Overlay(paragraph.Font)), text.RetainRuns()));
                    }
                    else if (r.NodeType == XmlNodeType.Element)
                    { context.Unsupported("This drawing child and its content have no native shape mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                    else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a drawing shape."); }
                }
            }
            if (end is null && (width is null || height is null))
            { context.Unsupported("A drawing shape requires explicit dimensions or cell endpoints; the shape is omitted."); return; }
            var format = style.Shape;
            if (!line && format.Fill is null || format.Stroke is null)
            { context.Unsupported("An unspecified shape paint policy has no qualified default; transparent fill and no stroke are used where absent."); }
            if (!line && format.Fill == "solid" && format.FillColor is null || format.Stroke == "solid" && format.StrokeColor is null)
            { context.Unsupported("A solid shape paint requires an explicit color; the incomplete paint is omitted."); }
            var preset = source switch { "rect" => "rect", "ellipse" => "ellipse", "line" => "line", "polygon" or "polyline" => source, _ => throw new InvalidOperationException("Unexpected shape source.") };
            long? cornerRadius = null;
            if (source == "rect" && radius > 0)
            {
                preset = "roundRect"; cornerRadius = radius;
            }
            pictures.Add(new(new SpreadsheetShapeContent(preset, cornerRadius, format, styles.HeaderFonts(FontSet.Initial, style.Font), paragraphs) { Path = path }, name, title, description, start, end, x, y,
                width ?? 0, height ?? 0, order, flipHorizontal, flipVertical), columns, rows);
        }
        SpreadsheetShapePath? ReadPath()
        {
            const string whitespace = " \t\r\n";
            const long maximum = 27273042316900;
            var box = r.GetAttribute("viewBox", Svg);
            var vertices = r.GetAttribute("points", Draw);
            if (box is null || vertices is null) { context.Invalid("A polygon or polyline requires a view box and point sequence."); }
            Span<long> bounds = stackalloc long[4];
            var remaining = box.AsSpan().Trim(whitespace);
            for (var index = 0; index < bounds.Length; index++) { bounds[index] = Integer(Take(ref remaining)); }
            if (!remaining.IsEmpty || bounds[2] < 0 || bounds[3] < 0)
            { context.Invalid("A drawing path view box requires four integers and nonnegative dimensions."); }
            if (bounds[2] > maximum || bounds[3] > maximum) { PathLimit(); }
            var points = new List<DrawingPathPoint>();
            remaining = vertices.AsSpan().Trim(whitespace);
            while (!remaining.IsEmpty)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var pair = Take(ref remaining); var comma = pair.IndexOf(',');
                if (comma < 0) { context.Invalid("A drawing path point requires two comma-separated integer coordinates."); }
                var px = Integer(pair[..comma]); var py = Integer(pair[(comma + 1)..]);
                // Decimal subtraction avoids overflow before the native range check.
                var localX = (decimal)px - bounds[0]; var localY = (decimal)py - bounds[1];
                if (localX < -27273042329600 || localX > maximum || localY < -27273042329600 || localY > maximum) { PathLimit(); }
                if (points.Count == points.Capacity)
                {
                    var capacity = points.Capacity == 0 ? 4 : checked(points.Capacity * 2);
                    context.Grow(memory, checked(65536 + owned + (points.Capacity + (long)capacity) * 16L));
                    points.Capacity = capacity;
                }
                points.Add(new((long)localX, (long)localY));
            }
            if (points.Count == 0) { context.Invalid("A drawing path point sequence must not be empty."); }
            owned = checked(owned + 128L + points.Capacity * 16L);
            context.Grow(memory, checked(65536 + owned));
            if (bounds[2] == 0 || bounds[3] == 0)
            { context.Unsupported("A drawing path with a zero-size view box has no qualified native mapping and is omitted."); return null; }
            return new(bounds[2], bounds[3], source == "polygon", points);

            static ReadOnlySpan<char> Take(ref ReadOnlySpan<char> text)
            {
                var end = text.IndexOfAny(whitespace);
                if (end < 0) { var result = text; text = []; return result; }
                var token = text[..end]; text = text[end..].TrimStart(whitespace); return token;
            }
            long Integer(ReadOnlySpan<char> text)
            {
                var digits = text.Length > 0 && text[0] is '+' or '-' ? text[1..] : text;
                if (digits.IsEmpty) { context.Invalid("A drawing path integer is malformed."); }
                for (var index = 0; index < digits.Length;)
                {
                    context.CancellationToken.ThrowIfCancellationRequested(); var count = Math.Min(4096, digits.Length - index);
                    if (digits.Slice(index, count).IndexOfAnyExceptInRange('0', '9') >= 0) { context.Invalid("A drawing path integer is malformed."); }
                    index += count;
                }
                if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)) { PathLimit(); }
                return value;
            }
            void PathLimit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A drawing path coordinate exceeds the native range.");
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

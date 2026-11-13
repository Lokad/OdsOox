using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdsPictureReader(PackageImages images, SpreadsheetStyles styles, IMemoryBudget budget, ConversionContext context)
{
    public const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const string Xlink = "http://www.w3.org/1999/xlink";
    private const long MaxCoordinate = 27273042316900;
    private const long MinCoordinate = -27273042329600;

    public async Task ReadAsync(XmlPart xml, SheetPictures pictures, string sheet, int column, int row, int columns, int rows)
    {
        using var memory = context.Reserve(budget, 65536);
        var r = xml.Reader;
        var name = r.GetAttribute("name", Draw) ?? "Picture";
        var style = styles.Layout(StyleFamily.Graphic, r.GetAttribute("style-name", Draw));
        var endText = r.GetAttribute("end-cell-address", OdfPackage.Table);
        long owned = checked(name.Length * 8L + (endText?.Length ?? 0) * 16L);
        context.Grow(memory, checked(65536 + owned));
        var x = Length("x", true) ?? 0; var y = Length("y", true) ?? 0;
        PictureMarker? start = column == 0 ? null : new(column - 1, row - 1, x, y);
        PictureMarker? end = null;
        if (endText is not null)
        {
            if (start is null) { context.Unsupported("A sheet-level image has an endpoint without a starting cell; its fixed extent is retained."); }
            else if (OdfCellAddress.ReadReference(endText.AsSpan(), sheet, context) is { } point)
            {
                var endX = r.GetAttribute("end-x", OdfPackage.Table);
                var endY = r.GetAttribute("end-y", OdfPackage.Table);
                if (endX is null || endY is null) { context.Invalid("A cell-resizing picture requires both endpoint offsets."); }
                end = new PictureMarker(point.Column - 1, point.Row - 1, Measure(endX, true) ?? 0, Measure(endY, true) ?? 0)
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
        var width = end is null ? Length("width", false) : null;
        var height = end is null ? Length("height", false) : null;
        var zText = r.GetAttribute("z-index", Draw); uint order = 0;
        if (zText is not null && !uint.TryParse(zText.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out order))
        { Limit("The image stacking order exceeds the native unsigned integer range."); }
        if (r.GetAttribute("transform", Draw) is not null) { context.Unsupported("Image matrix transforms have no qualified mapping and are omitted."); }
        if (r.GetAttribute("anchor-type", OdfPackage.Text) is { } anchor && anchor != (start is null ? "page" : "paragraph"))
        { context.Unsupported("This spreadsheet image anchor policy has no qualified mapping; its physical worksheet anchor is retained."); }
        if (r.GetAttribute("anchor-page-number", OdfPackage.Text) is not null)
        { context.Unsupported("A physical print-page image anchor has no native worksheet mapping; its sheet position is retained."); }
        xml.CheckAttributes((Draw, "name"), (Draw, "style-name"), (Draw, "z-index"), (Draw, "transform"),
            (Svg, "x"), (Svg, "y"), (Svg, "width"), (Svg, "height"),
            (OdfPackage.Table, "end-cell-address"), (OdfPackage.Table, "end-x"), (OdfPackage.Table, "end-y"),
            (OdfPackage.Text, "anchor-type"), (OdfPackage.Text, "anchor-page-number"));
        PackageImage? image = null; string? title = null, description = null; var imageCount = 0;
        var depth = r.Depth;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (xml.Is(Draw, "image"))
                {
                    if (++imageCount > 1) { context.Unsupported("Multiple image representations have no qualified selection rule; the first supported representation is retained."); }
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
                    image ??= candidate;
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
        if (image is null) { context.Unsupported("The frame contains no supported image payload and is omitted."); return; }
        if (end is null && (width is null || height is null))
        { context.Unsupported("Missing image dimensions have no qualified layout mapping; intrinsic/aspect dimensions are used only with loss permission."); }
        var metrics = image.Metrics;
        var intrinsicX = metrics.Width * 914400m / metrics.DpiX; var intrinsicY = metrics.Height * 914400m / metrics.DpiY;
        var resolvedWidth = end is not null ? 0 : width ?? Coordinate(height is { } h ? h * intrinsicX / intrinsicY : intrinsicX, false);
        var resolvedHeight = end is not null ? 0 : height ?? Coordinate(width is { } w ? w * intrinsicY / intrinsicX : intrinsicY, false);
        pictures.Add(new(image, name, title, description, start, end, x, y, resolvedWidth, resolvedHeight, order,
            style.PictureFlipHorizontal == true, style.PictureFlipVertical == true), columns, rows);

        long? Length(string attribute, bool negative) => r.GetAttribute(attribute, Svg) is { } value ? Measure(value, negative) : null;
        long? Measure(string value, bool negative)
        {
            var text = value.AsSpan().Trim(); var factor = text.Length < 2 ? 0m : text[^2..] switch
            { "in" => 914400m, "cm" => 360000m, "mm" => 36000m, "pt" => 12700m, "pc" => 152400m, _ => 0m };
            if (factor == 0) { context.Unsupported("Relative or unknown image lengths have no qualified mapping; intrinsic sizes or zero offsets are used."); return null; }
            var lexical = text[..^2]; var digits = 0; var dot = false;
            for (var i = 0; i < lexical.Length; i++)
            {
                if ((i & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
                if (i == 0 && lexical[i] is '+' or '-') { continue; }
                if (lexical[i] == '.' && !dot) { dot = true; continue; }
                if (!char.IsAsciiDigit(lexical[i])) { context.Invalid("An image length is malformed."); }
                digits++;
            }
            if (digits == 0) { context.Invalid("An image length requires a number."); }
            if (!decimal.TryParse(lexical, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                || number < MinCoordinate / factor || number > MaxCoordinate / factor)
            { Limit("An image length exceeds the native coordinate range."); }
            return Coordinate(number * factor, negative);
        }
        long Coordinate(decimal value, bool negative)
        {
            if (!negative && value < 0) { context.Invalid("An image size must not be negative."); }
            if (value < MinCoordinate || value > MaxCoordinate) { Limit("An image length exceeds the native coordinate range."); }
            return (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);
        }
        void Limit(string message) => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, message);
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

using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class XlsxDrawingWriter
{
    public const string Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    public static async Task WriteAsync(XmlWriter writer, DrawingPlacement placement, SpreadsheetStyles styles, ConversionContext context)
    {
        var picture = placement.Picture;
        var kind = placement.Start is null ? "absoluteAnchor" : placement.End is null ? "oneCellAnchor" : "twoCellAnchor";
        await Start(kind).ConfigureAwait(false);
        if (placement.Start is { } start) { await Marker("from", start).ConfigureAwait(false); }
        else
        {
            await Start("pos").ConfigureAwait(false);
            await Number("x", picture.X).ConfigureAwait(false); await Number("y", picture.Y).ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        if (placement.End is { } end) { await Marker("to", end).ConfigureAwait(false); }
        else
        {
            await Start("ext").ConfigureAwait(false);
            await Number("cx", picture.Width).ConfigureAwait(false); await Number("cy", picture.Height).ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        if (picture.Content is SpreadsheetShapeContent shape)
        { await XlsxShapeWriter.WriteAsync(writer, placement, shape, styles, context).ConfigureAwait(false); }
        else if (picture.Content is SpreadsheetChartContent)
        { await XlsxChartWriter.FrameAsync(writer, placement).ConfigureAwait(false); }
        else
        {
            var image = (SpreadsheetImageContent)picture.Content;
            await Start("pic").ConfigureAwait(false); await Start("nvPicPr").ConfigureAwait(false); await WriteIdentityAsync(writer, placement).ConfigureAwait(false);
            await Start("cNvPicPr").ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start("blipFill").ConfigureAwait(false);
            await ImageBlip.WriteAsync(writer, image.Image, image.Opacity).ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "stretch", A).ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "fillRect", A).ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start("spPr").ConfigureAwait(false);
            if (picture.FlipHorizontal || picture.FlipVertical)
            {
                await writer.WriteStartElementAsync("a", "xfrm", A).ConfigureAwait(false);
                if (picture.FlipHorizontal) { await Attr("flipH", "1").ConfigureAwait(false); }
                if (picture.FlipVertical) { await Attr("flipV", "1").ConfigureAwait(false); }
                await End().ConfigureAwait(false);
            }
            await writer.WriteStartElementAsync("a", "prstGeom", A).ConfigureAwait(false); await Attr("prst", "rect").ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "avLst", A).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
            await DrawingShadowWriter.WriteAsync(writer, image.Shadow, context).ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        await Start("clientData").ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        Task Start(string name) => writer.WriteStartElementAsync("xdr", name, Xdr);
        Task End() => writer.WriteEndElementAsync();
        Task Attr(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
        Task Number(string name, long value) => Attr(name, value.ToString(CultureInfo.InvariantCulture));
        async Task Marker(string name, DrawingMarker value)
        {
            await Start(name).ConfigureAwait(false);
            foreach (var (element, number) in new[] { ("col", (long)value.Column), ("colOff", value.X), ("row", value.Row), ("rowOff", value.Y) })
            {
                await Start(element).ConfigureAwait(false);
                await writer.WriteStringAsync(number.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); await End().ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
        }
    }

    public static async Task WriteIdentityAsync(XmlWriter writer, DrawingPlacement placement)
    {
        var drawing = placement.Picture;
        await writer.WriteStartElementAsync("xdr", "cNvPr", Xdr).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "id", null, placement.Id.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "name", null, drawing.Name).ConfigureAwait(false);
        if (drawing.Title is { } title) { await writer.WriteAttributeStringAsync(null, "title", null, title).ConfigureAwait(false); }
        if (drawing.Description is { } description) { await writer.WriteAttributeStringAsync(null, "descr", null, description).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}

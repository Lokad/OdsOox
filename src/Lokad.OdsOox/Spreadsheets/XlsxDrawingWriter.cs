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
        await WriteObjectAsync(placement, false).ConfigureAwait(false);
        if (picture.Content is SpreadsheetGroupContent)
        {
            var openGroups = 1;
            foreach (var (member, depth) in placement.Members())
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                while (openGroups > depth) { await End().ConfigureAwait(false); openGroups--; }
                await WriteObjectAsync(member, true).ConfigureAwait(false);
                if (member.Picture.Content is SpreadsheetGroupContent) { openGroups++; }
            }
            while (openGroups > 0) { await End().ConfigureAwait(false); openGroups--; }
        }
        await Start("clientData").ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);

        async Task WriteObjectAsync(DrawingPlacement item, bool grouped)
        {
            switch (item.Picture.Content)
            {
                case SpreadsheetShapeContent shape:
                    await XlsxShapeWriter.WriteAsync(writer, item, shape, styles, context, grouped).ConfigureAwait(false);
                    break;
                case SpreadsheetConnectorContent connector:
                    await WriteConnectorAsync(item, connector).ConfigureAwait(false);
                    break;
                case SpreadsheetChartContent:
                    await XlsxChartWriter.FrameAsync(writer, item, grouped).ConfigureAwait(false);
                    break;
                case SpreadsheetGroupContent:
                    await StartGroupAsync(item).ConfigureAwait(false);
                    break;
                case SpreadsheetImageContent image:
                    await WriteImageAsync(item, image, grouped).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidOperationException("Unknown worksheet drawing content.");
            }
        }

        async Task StartGroupAsync(DrawingPlacement item)
        {
            var drawing = item.Picture;
            await Start("grpSp").ConfigureAwait(false); await Start("nvGrpSpPr").ConfigureAwait(false);
            await WriteIdentityAsync(writer, item).ConfigureAwait(false);
            await Start("cNvGrpSpPr").ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start("grpSpPr").ConfigureAwait(false); await writer.WriteStartElementAsync("a", "xfrm", A).ConfigureAwait(false);
            await WriteBoundsAsync(writer, drawing, true).ConfigureAwait(false);
            await WriteBoundsAsync(writer, drawing, true, childSpace: true).ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }

        async Task WriteImageAsync(DrawingPlacement item, SpreadsheetImageContent image, bool grouped)
        {
            var drawing = item.Picture;
            await Start("pic").ConfigureAwait(false); await Start("nvPicPr").ConfigureAwait(false); await WriteIdentityAsync(writer, item).ConfigureAwait(false);
            await Start("cNvPicPr").ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start("blipFill").ConfigureAwait(false);
            await ImageBlip.WriteFillAsync(writer, image.Image, image.Opacity, image.Crop).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await Start("spPr").ConfigureAwait(false);
            if (grouped || image.Rotation != 0 || drawing.FlipHorizontal || drawing.FlipVertical)
            {
                await writer.WriteStartElementAsync("a", "xfrm", A).ConfigureAwait(false);
                if (image.Rotation != 0) { await Number("rot", image.Rotation).ConfigureAwait(false); }
                if (drawing.FlipHorizontal) { await Attr("flipH", "1").ConfigureAwait(false); }
                if (drawing.FlipVertical) { await Attr("flipV", "1").ConfigureAwait(false); }
                if (grouped || image.Rotation != 0) { await WriteBoundsAsync(writer, drawing, true).ConfigureAwait(false); }
                await End().ConfigureAwait(false);
            }
            await writer.WriteStartElementAsync("a", "prstGeom", A).ConfigureAwait(false); await Attr("prst", "rect").ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "avLst", A).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
            await DrawingShadowWriter.WriteAsync(writer, image.Shadow, context).ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }

        async Task WriteConnectorAsync(DrawingPlacement item, SpreadsheetConnectorContent connector)
        {
            await Start("cxnSp").ConfigureAwait(false); await Start("nvCxnSpPr").ConfigureAwait(false);
            await WriteIdentityAsync(writer, item).ConfigureAwait(false);
            await Start("cNvCxnSpPr").ConfigureAwait(false);
            await WriteSite("stCxn", item.StartSite).ConfigureAwait(false);
            await WriteSite("endCxn", item.EndSite).ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start("spPr").ConfigureAwait(false); await Drawing("xfrm").ConfigureAwait(false);
            var route = connector.Route;
            var drawing = item.Picture;
            if (route.QuarterTurn) { await Number("rot", 5400000).ConfigureAwait(false); }
            if (drawing.FlipHorizontal) { await Attr("flipH", "1").ConfigureAwait(false); }
            if (drawing.FlipVertical) { await Attr("flipV", "1").ConfigureAwait(false); }
            // The anchor locates the rotated bounds. The transform keeps the
            // preset's unrotated width and height for its relative guides.
            if (route.QuarterTurn) { drawing = drawing with { Width = drawing.Height, Height = drawing.Width }; }
            await WriteBoundsAsync(writer, drawing, false).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await Drawing("prstGeom").ConfigureAwait(false); await Attr("prst", route.Preset).ConfigureAwait(false);
            await Drawing("avLst").ConfigureAwait(false);
            await Guide("adj1", route.Adjustment1).ConfigureAwait(false);
            await Guide("adj2", route.Adjustment2).ConfigureAwait(false);
            await Guide("adj3", route.Adjustment3).ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);
            await DrawingShapeWriter.WritePaintAsync(writer, "line", connector.Format, connector.Shadow, context).ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);

            Task Drawing(string tag) => writer.WriteStartElementAsync("a", tag, A);
            Task Guide(string name, int? value) => value is { } number
                ? DrawingShapeWriter.WriteGuideAsync(writer, name, "val " + number.ToString(CultureInfo.InvariantCulture)) : Task.CompletedTask;
            async Task WriteSite(string tag, NativeConnectorSite? site)
            {
                if (site is not { } bound) { return; }
                await Drawing(tag).ConfigureAwait(false);
                await Number("id", bound.ShapeId).ConfigureAwait(false);
                await Number("idx", bound.Index).ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
        }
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

    public static async Task WriteBoundsAsync(XmlWriter writer, SpreadsheetDrawing drawing, bool positioned, bool childSpace = false)
    {
        await writer.WriteStartElementAsync("a", childSpace ? "chOff" : "off", A).ConfigureAwait(false);
        await Number("x", positioned ? drawing.X : 0).ConfigureAwait(false);
        await Number("y", positioned ? drawing.Y : 0).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteStartElementAsync("a", childSpace ? "chExt" : "ext", A).ConfigureAwait(false);
        await Number("cx", drawing.Width).ConfigureAwait(false); await Number("cy", drawing.Height).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        Task Number(string name, long value) => writer.WriteAttributeStringAsync(null, name, null, value.ToString(CultureInfo.InvariantCulture));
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

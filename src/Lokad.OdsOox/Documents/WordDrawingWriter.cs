using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class WordDrawingWriter
{
    public const string Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    public const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private const string ShapeNamespace = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private const string GroupNamespace = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    public const string Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    public static async Task WriteAsync(XmlWriter writer, WordDrawingFrame frame, string? click, WordHyperlink? link, ConversionContext context)
    {
        var isGroup = frame is WordShapeFrame { Drawing.Content: WordGroup };
        var extension = frame is ImageFrame ? null : isGroup ? "wpg" : "wps";
        var uri = frame is ImageFrame ? Pic : isGroup ? GroupNamespace : ShapeNamespace;
        if (extension is not null)
        {
            await Start("mc", "AlternateContent", Compatibility).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("xmlns", extension, null, uri).ConfigureAwait(false);
            await Start("mc", "Choice", Compatibility).ConfigureAwait(false);
            await TextAttr("Requires", extension).ConfigureAwait(false);
        }
        var format = frame.Format;
        await DocxWriter.Start(writer, "drawing").ConfigureAwait(false);
        await Start("wp", frame.Inline ? "inline" : "anchor", Wp).ConfigureAwait(false);
        foreach (var (side, distance) in new[] { ("distL", format.Left), ("distR", format.Right), ("distT", format.Top), ("distB", format.Bottom) })
        { await Attr(side, frame.Inline ? 0 : distance ?? 0).ConfigureAwait(false); }
        if (!frame.Inline)
        {
            await TextAttr("simplePos", "0").ConfigureAwait(false);
            await TextAttr("relativeHeight", frame.ZOrder.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await TextAttr("behindDoc", frame.BehindText ? "1" : "0").ConfigureAwait(false);
            await TextAttr("locked", "0").ConfigureAwait(false);
            await TextAttr("layoutInCell", frame.LayoutInCell ? "1" : "0").ConfigureAwait(false);
            await TextAttr("allowOverlap", "1").ConfigureAwait(false);
            await Start("wp", "simplePos", Wp).ConfigureAwait(false);
            await Attr("x", 0).ConfigureAwait(false); await Attr("y", 0).ConfigureAwait(false); await End().ConfigureAwait(false);
            await Position("positionH", frame.HorizontalRelative, format.Horizontal, frame.X, "from-left").ConfigureAwait(false);
            await Position("positionV", frame.VerticalRelative, format.Vertical == "middle" ? "center" : format.Vertical, frame.Y, "from-top").ConfigureAwait(false);
        }
        await Start("wp", "extent", Wp).ConfigureAwait(false);
        await Attr("cx", frame.Width).ConfigureAwait(false); await Attr("cy", frame.Height).ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start("wp", "effectExtent", Wp).ConfigureAwait(false);
        // Reserve the geometric effect box without decoding image alpha/ink bounds.
        var effect = frame.Shadow is { Opacity: > 0 } && format.ImageOpacity != 0 ? frame.Shadow : null;
        foreach (var (side, extent) in new[] { ("l", Math.Max(0L, -(effect?.X ?? 0))), ("t", Math.Max(0L, -(effect?.Y ?? 0))),
            ("r", Math.Max(0L, effect?.X ?? 0)), ("b", Math.Max(0L, effect?.Y ?? 0)) })
        { await Attr(side, extent).ConfigureAwait(false); }
        await End().ConfigureAwait(false);
        if (!frame.Inline)
        {
            var wrap = format.Wrap ?? "parallel";
            var polygon = (frame as ImageFrame)?.WrapPolygon;
            var kind = wrap switch
            {
                "none" => "wrapTopAndBottom",
                "run-through" => "wrapNone",
                _ when polygon is null => "wrapSquare",
                _ => format.WrapContourOutside == true ? "wrapTight" : "wrapThrough"
            };
            await Start("wp", kind, Wp).ConfigureAwait(false);
            if (wrap is not ("none" or "run-through"))
            { await TextAttr("wrapText", wrap == "biggest" ? "largest" : wrap is "left" or "right" ? wrap : "bothSides").ConfigureAwait(false); }
            if (polygon is not null)
            {
                await Start("wp", "wrapPolygon", Wp).ConfigureAwait(false);
                await TextAttr("edited", "1").ConfigureAwait(false);
                for (var index = 0; index < polygon.Count; index++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    await Start("wp", index == 0 ? "start" : "lineTo", Wp).ConfigureAwait(false);
                    await Attr("x", polygon[index].X).ConfigureAwait(false);
                    await Attr("y", polygon[index].Y).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
                await End().ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
        }
        await Start("wp", "docPr", Wp).ConfigureAwait(false);
        await TextAttr("id", frame.Id.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await TextAttr("name", frame.Name).ConfigureAwait(false);
        if (frame.Title is { } title) { await TextAttr("title", title).ConfigureAwait(false); }
        if (frame.Description is { } description) { await TextAttr("descr", description).ConfigureAwait(false); }
        if (click is not null)
        {
            await Start("a", "hlinkClick", A).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("r", "id", DocxWriter.Relationships, click).ConfigureAwait(false);
            if (link?.Tooltip is { } tooltip) { await TextAttr("tooltip", tooltip).ConfigureAwait(false); }
            if (link?.Frame is { } targetFrame) { await TextAttr("tgtFrame", targetFrame).ConfigureAwait(false); }
            await End().ConfigureAwait(false);
        }
        await End().ConfigureAwait(false);
        await Start("wp", "cNvGraphicFramePr", Wp).ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start("a", "graphic", A).ConfigureAwait(false);
        await Start("a", "graphicData", A).ConfigureAwait(false); await TextAttr("uri", uri).ConfigureAwait(false);
        switch (frame)
        {
            case ImageFrame picture:
                await WritePictureAsync(writer, picture, false, 0, 0, context).ConfigureAwait(false);
                break;
            case WordShapeFrame shapes:
                await WriteShapesAsync(writer, shapes.Drawing, context).ConfigureAwait(false);
                break;
            default:
                throw new InvalidOperationException("Unknown document drawing object.");
        }
        await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        if (extension is not null) { await End().ConfigureAwait(false); await End().ConfigureAwait(false); }

        Task Start(string prefix, string name, string ns) => writer.WriteStartElementAsync(prefix, name, ns);
        Task End() => writer.WriteEndElementAsync();
        Task Attr(string name, long value) => TextAttr(name, value.ToString(CultureInfo.InvariantCulture));
        Task TextAttr(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
        async Task Position(string element, string relative, string? align, int offset, string physical)
        {
            await Start("wp", element, Wp).ConfigureAwait(false);
            await TextAttr("relativeFrom", relative).ConfigureAwait(false);
            await Start("wp", align is null || align == physical ? "posOffset" : "align", Wp).ConfigureAwait(false);
            await writer.WriteStringAsync(align is null || align == physical ? offset.ToString(CultureInfo.InvariantCulture) : align).ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }
    }

    private static async Task WritePictureAsync(XmlWriter writer, ImageFrame frame, bool grouped, int x, int y, ConversionContext context)
    {
        var format = frame.Format;
        await Start("pic", "pic", Pic).ConfigureAwait(false);
        await Start("pic", "nvPicPr", Pic).ConfigureAwait(false);
        await Start("pic", "cNvPr", Pic).ConfigureAwait(false); await Attr("id", grouped ? frame.Id : 0).ConfigureAwait(false); await TextAttr("name", frame.Name).ConfigureAwait(false);
        if (grouped) { await AlternativeAsync(writer, frame.Title, frame.Description).ConfigureAwait(false); }
        await End().ConfigureAwait(false);
        await Start("pic", "cNvPicPr", Pic).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start("pic", "blipFill", Pic).ConfigureAwait(false);
        await ImageBlip.WriteFillAsync(writer, frame.Image, format.ImageOpacity ?? 100000, frame.Crop, frame.Watermark is not null).ConfigureAwait(false);
        frame.RecordWatermarkEmission();
        await End().ConfigureAwait(false);
        await Start("pic", "spPr", Pic).ConfigureAwait(false);
        await Start("a", "xfrm", A).ConfigureAwait(false);
        if (frame.Rotation != 0) { await Attr("rot", frame.Rotation).ConfigureAwait(false); }
        if (format.FlipHorizontal is { } horizontal) { await TextAttr("flipH", horizontal ? "1" : "0").ConfigureAwait(false); }
        if (format.FlipVertical is { } vertical) { await TextAttr("flipV", vertical ? "1" : "0").ConfigureAwait(false); }
        await Start("a", "off", A).ConfigureAwait(false); await Attr("x", x).ConfigureAwait(false); await Attr("y", y).ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start("a", "ext", A).ConfigureAwait(false); await Attr("cx", frame.Width).ConfigureAwait(false); await Attr("cy", frame.Height).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        if (frame.ClipToWrapPolygon && frame.WrapPolygon is { } contour)
        {
            await WriteContourClipAsync(contour).ConfigureAwait(false);
        }
        else
        {
            await DrawingShapeWriter.WritePresetAsync(writer, "rect").ConfigureAwait(false);
        }
        await DrawingShadowWriter.WriteAsync(writer, frame.Shadow, context).ConfigureAwait(false);
        await End().ConfigureAwait(false); await End().ConfigureAwait(false);

        Task Start(string prefix, string name, string ns) => writer.WriteStartElementAsync(prefix, name, ns);
        Task End() => writer.WriteEndElementAsync();
        Task Attr(string name, long value) => TextAttr(name, value.ToString(CultureInfo.InvariantCulture));
        Task TextAttr(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);

        async Task WriteContourClipAsync(IReadOnlyList<WordWrapPoint> polygon)
        {
            await Start("a", "custGeom", A).ConfigureAwait(false);
            await Start("a", "pathLst", A).ConfigureAwait(false);
            await Start("a", "path", A).ConfigureAwait(false);
            await Attr("w", WordWrapPoint.GridSize).ConfigureAwait(false);
            await Attr("h", WordWrapPoint.GridSize).ConfigureAwait(false);
            await TextAttr("stroke", "false").ConfigureAwait(false);
            await TextAttr("extrusionOk", "false").ConfigureAwait(false);
            // The wrap polygon repeats the first vertex at the end. DrawingML closes the path explicitly.
            for (var index = 0; index < polygon.Count - 1; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var point = polygon[index];
                await DrawingShapeWriter.WritePointAsync(writer, index == 0 ? "moveTo" : "lnTo",
                    point.X.ToString(CultureInfo.InvariantCulture), point.Y.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            }
            await Start("a", "close", A).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
    }

    private static async Task WriteShapesAsync(XmlWriter writer, WordDrawingMember root, ConversionContext context)
    {
        var groups = new Stack<(WordGroup Group, WordDrawingBox Box, int Next)>();
        await WriteShapeAsync(root, false, 0, 0).ConfigureAwait(false);
        while (groups.TryPop(out var state))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (state.Next == state.Group.Members.Count)
            {
                await End().ConfigureAwait(false);
                continue;
            }
            var member = state.Group.Members[state.Next];
            groups.Push((state.Group, state.Box, state.Next + 1));
            await WriteShapeAsync(member, true, member.Box.X - state.Box.X, member.Box.Y - state.Box.Y).ConfigureAwait(false);
        }

        async Task WriteShapeAsync(WordDrawingMember member, bool grouped, int x, int y)
        {
            var box = member.Box;
            switch (member.Content)
            {
                case WordGroup group:
                    await Group(grouped ? "grpSp" : "wgp").ConfigureAwait(false);
                    if (grouped) { await IdentityAsync(member, Group).ConfigureAwait(false); }
                    await Group("cNvGrpSpPr").ConfigureAwait(false); await End().ConfigureAwait(false);
                    await Group("grpSpPr").ConfigureAwait(false);
                    await Drawing("xfrm").ConfigureAwait(false);
                    await BoundsAsync("off", "ext", x, y, box).ConfigureAwait(false);
                    await BoundsAsync("chOff", "chExt", 0, 0, box).ConfigureAwait(false);
                    await End().ConfigureAwait(false); await End().ConfigureAwait(false);
                    groups.Push((group, box, 0));
                    break;
                case WordConnector connector:
                    await Shape("wsp").ConfigureAwait(false);
                    await IdentityAsync(member, Shape).ConfigureAwait(false);
                    await Shape("cNvCnPr").ConfigureAwait(false);
                    await DrawingShapeWriter.WriteConnectorSitesAsync(writer, connector.StartSite, connector.EndSite).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    await Shape("spPr").ConfigureAwait(false);
                    var route = connector.Source.Route;
                    // Group members rotate around the center of their unrotated bounds.
                    var halfDifference = route.QuarterTurn ? (route.Width - route.Height) / 2 : 0;
                    await DrawingShapeWriter.WriteConnectorGeometryAsync(writer, route, x + halfDifference, y - halfDifference).ConfigureAwait(false);
                    await DrawingShapeWriter.WritePaintAsync(writer, "line", connector.Format.Shape, connector.Shadow, context).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    await WriteLabelPropertiesAsync(connector.Format, false).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    break;
                case WordPrimitive shape:
                    await Shape("wsp").ConfigureAwait(false);
                    if (grouped) { await IdentityAsync(member, Shape).ConfigureAwait(false); }
                    await Shape("cNvSpPr").ConfigureAwait(false);
                    if (shape.TextBoxSizing is not null) { await TextAttr("txBox", "1").ConfigureAwait(false); }
                    await End().ConfigureAwait(false);
                    await Shape("spPr").ConfigureAwait(false);
                    await Drawing("xfrm").ConfigureAwait(false);
                    if (shape.FlipHorizontal) { await TextAttr("flipH", "1").ConfigureAwait(false); }
                    if (shape.FlipVertical) { await TextAttr("flipV", "1").ConfigureAwait(false); }
                    await BoundsAsync("off", "ext", x, y, box).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    if (shape.Path is { } path) { await DrawingShapeWriter.WritePathAsync(writer, path, context).ConfigureAwait(false); }
                    else if (shape.CornerRadius is > 0 and var radius) { await DrawingShapeWriter.WriteRoundedAsync(writer, radius).ConfigureAwait(false); }
                    else { await DrawingShapeWriter.WritePresetAsync(writer, shape.Preset).ConfigureAwait(false); }
                    await DrawingShapeWriter.WritePaintAsync(writer, shape.Preset, shape.Format.Shape, shape.Shadow, context).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    if (shape.TextBoxLink is { Sequence: > 0 } continuation)
                    {
                        await Shape("linkedTxbx").ConfigureAwait(false);
                        await Number("id", continuation.Story).ConfigureAwait(false);
                        await Number("seq", continuation.Sequence).ConfigureAwait(false);
                        await End().ConfigureAwait(false);
                    }
                    else if (shape.Label is { } label)
                    { await WriteLabelAsync(label, shape.TextBoxLink?.Story).ConfigureAwait(false); }
                    await WriteLabelPropertiesAsync(shape.Format, shape.TextBoxSizing is WordTextBoxSizing.FitHeight or WordTextBoxSizing.FitText).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    break;
                case WordPicture picture:
                    await WritePictureAsync(writer, picture.Frame, true, x, y, context).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidOperationException("Unknown grouped document drawing object.");
            }
        }

        async Task WriteLabelAsync(XmlSnapshotBuffer label, ushort? story)
        {
            await Shape("txbx").ConfigureAwait(false);
            if (story is { } id) { await Number("id", id).ConfigureAwait(false); }
            await DocxWriter.Start(writer, "txbxContent").ConfigureAwait(false);
            using var stream = label.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { Async = true, ConformanceLevel = ConformanceLevel.Fragment, DtdProcessing = DtdProcessing.Prohibit });
            await reader.ReadAsync().ConfigureAwait(false);
            while (!reader.EOF)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteNodeAsync(reader, false).ConfigureAwait(false);
            }
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }

        async Task WriteLabelPropertiesAsync(GraphicFormat format, bool fitHeight)
        {
            var style = format.Shape;
            await Shape("bodyPr").ConfigureAwait(false);
            await Number("lIns", style.Left ?? 0).ConfigureAwait(false); await Number("rIns", style.Right ?? 0).ConfigureAwait(false);
            await Number("tIns", style.Top ?? 0).ConfigureAwait(false); await Number("bIns", style.Bottom ?? 0).ConfigureAwait(false);
            await TextAttr("wrap", style.Wrap == false ? "none" : "square").ConfigureAwait(false);
            await TextAttr("anchor", style.Vertical switch { "middle" => "ctr", "bottom" => "b", "justify" => "just", _ => "t" }).ConfigureAwait(false);
            if (format.CenterLabel is { } align) { await TextAttr("anchorCtr", align ? "1" : "0").ConfigureAwait(false); }
            await Drawing(fitHeight ? "spAutoFit" : "noAutofit").ConfigureAwait(false); await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        async Task BoundsAsync(string off, string ext, int x, int y, WordDrawingBox size)
        {
            await Drawing(off).ConfigureAwait(false); await Number("x", x).ConfigureAwait(false); await Number("y", y).ConfigureAwait(false); await End().ConfigureAwait(false);
            await Drawing(ext).ConfigureAwait(false); await Number("cx", size.Width).ConfigureAwait(false); await Number("cy", size.Height).ConfigureAwait(false); await End().ConfigureAwait(false);
        }

        async Task IdentityAsync(WordDrawingMember member, Func<string, Task> start)
        {
            await start("cNvPr").ConfigureAwait(false);
            await Number("id", member.Id).ConfigureAwait(false);
            await TextAttr("name", member.Name).ConfigureAwait(false);
            await AlternativeAsync(writer, member.Title, member.Description).ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        Task Shape(string name) => writer.WriteStartElementAsync("wps", name, ShapeNamespace);
        Task Group(string name) => writer.WriteStartElementAsync("wpg", name, GroupNamespace);
        Task Drawing(string name) => writer.WriteStartElementAsync("a", name, A);
        Task End() => writer.WriteEndElementAsync();
        Task Number(string name, long value) => TextAttr(name, value.ToString(CultureInfo.InvariantCulture));
        Task TextAttr(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
    }

    private static async Task AlternativeAsync(XmlWriter writer, string? title, string? description)
    {
        if (title is not null) { await writer.WriteAttributeStringAsync(null, "title", null, title).ConfigureAwait(false); }
        if (description is not null) { await writer.WriteAttributeStringAsync(null, "descr", null, description).ConfigureAwait(false); }
    }
}

using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class WordImageWriter
{
    public const string Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    public const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    public const string Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    public static async Task WriteAsync(XmlWriter writer, ImageFrame frame, string? click, WordHyperlink? link, ConversionContext context)
    {
        var format = frame.Format;
        await DocxWriter.Start(writer, "drawing").ConfigureAwait(false);
        await Start("wp", frame.Inline ? "inline" : "anchor", Wp).ConfigureAwait(false);
        foreach (var (side, distance) in new[] { ("distL", format.Left), ("distR", format.Right), ("distT", format.Top), ("distB", format.Bottom) })
        { await Attr(side, frame.Inline ? 0 : distance ?? 0).ConfigureAwait(false); }
        if (!frame.Inline)
        {
            await TextAttr("simplePos", "0").ConfigureAwait(false);
            await TextAttr("relativeHeight", frame.ZOrder.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await TextAttr("behindDoc", format.Wrap == "run-through" && format.Behind == true ? "1" : "0").ConfigureAwait(false);
            await TextAttr("locked", "0").ConfigureAwait(false);
            await TextAttr("layoutInCell", format.FlowWithText == false ? "0" : "1").ConfigureAwait(false);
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
            await Start("wp", wrap == "none" ? "wrapTopAndBottom" : wrap == "run-through" ? "wrapNone" : "wrapSquare", Wp).ConfigureAwait(false);
            if (wrap is not ("none" or "run-through"))
            { await TextAttr("wrapText", wrap == "biggest" ? "largest" : wrap is "left" or "right" ? wrap : "bothSides").ConfigureAwait(false); }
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
        await Start("a", "graphicData", A).ConfigureAwait(false); await TextAttr("uri", Pic).ConfigureAwait(false);
        await Start("pic", "pic", Pic).ConfigureAwait(false);
        await Start("pic", "nvPicPr", Pic).ConfigureAwait(false);
        await Start("pic", "cNvPr", Pic).ConfigureAwait(false); await Attr("id", 0).ConfigureAwait(false); await TextAttr("name", frame.Name).ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start("pic", "cNvPicPr", Pic).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start("pic", "blipFill", Pic).ConfigureAwait(false);
        await ImageBlip.WriteAsync(writer, frame.Image, format.ImageOpacity ?? 100000).ConfigureAwait(false);
        await Start("a", "stretch", A).ConfigureAwait(false); await Start("a", "fillRect", A).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start("pic", "spPr", Pic).ConfigureAwait(false);
        await Start("a", "xfrm", A).ConfigureAwait(false);
        if (format.FlipHorizontal is { } horizontal) { await TextAttr("flipH", horizontal ? "1" : "0").ConfigureAwait(false); }
        if (format.FlipVertical is { } vertical) { await TextAttr("flipV", vertical ? "1" : "0").ConfigureAwait(false); }
        await Start("a", "off", A).ConfigureAwait(false); await Attr("x", 0).ConfigureAwait(false); await Attr("y", 0).ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start("a", "ext", A).ConfigureAwait(false); await Attr("cx", frame.Width).ConfigureAwait(false); await Attr("cy", frame.Height).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start("a", "prstGeom", A).ConfigureAwait(false); await TextAttr("prst", "rect").ConfigureAwait(false); await Start("a", "avLst", A).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        await DrawingShadowWriter.WriteAsync(writer, frame.Shadow, context).ConfigureAwait(false);
        await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);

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
}

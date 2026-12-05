using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class DrawingShapeWriter
{
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public static async Task WritePresetAsync(XmlWriter writer, string preset)
    {
        await Start(writer, "prstGeom").ConfigureAwait(false);
        await Attr(writer, "prst", preset).ConfigureAwait(false);
        await Start(writer, "avLst").ConfigureAwait(false);
        await End(writer).ConfigureAwait(false); await End(writer).ConfigureAwait(false);
    }

    public static async Task WriteConnectorSitesAsync(XmlWriter writer, NativeConnectorSite? start, NativeConnectorSite? end)
    {
        await Site("stCxn", start).ConfigureAwait(false);
        await Site("endCxn", end).ConfigureAwait(false);

        async Task Site(string element, NativeConnectorSite? site)
        {
            if (site is not { } bound) { return; }
            await Start(writer, element).ConfigureAwait(false);
            await Number(writer, "id", bound.ShapeId).ConfigureAwait(false);
            await Number(writer, "idx", bound.Index).ConfigureAwait(false);
            await End(writer).ConfigureAwait(false);
        }
    }

    public static async Task WriteConnectorGeometryAsync(XmlWriter writer, DrawingConnectorRoute route, long x, long y)
    {
        await Start(writer, "xfrm").ConfigureAwait(false);
        if (route.QuarterTurn) { await Number(writer, "rot", 5400000).ConfigureAwait(false); }
        if (route.FlipHorizontal) { await Attr(writer, "flipH", "1").ConfigureAwait(false); }
        if (route.FlipVertical) { await Attr(writer, "flipV", "1").ConfigureAwait(false); }
        await Start(writer, "off").ConfigureAwait(false);
        await Number(writer, "x", x).ConfigureAwait(false); await Number(writer, "y", y).ConfigureAwait(false);
        await End(writer).ConfigureAwait(false);
        await Start(writer, "ext").ConfigureAwait(false);
        await Number(writer, "cx", route.QuarterTurn ? route.Height : route.Width).ConfigureAwait(false);
        await Number(writer, "cy", route.QuarterTurn ? route.Width : route.Height).ConfigureAwait(false);
        await End(writer).ConfigureAwait(false); await End(writer).ConfigureAwait(false);
        await Start(writer, "prstGeom").ConfigureAwait(false); await Attr(writer, "prst", route.Preset).ConfigureAwait(false);
        await Start(writer, "avLst").ConfigureAwait(false);
        await Guide("adj1", route.Adjustment1).ConfigureAwait(false);
        await Guide("adj2", route.Adjustment2).ConfigureAwait(false);
        await Guide("adj3", route.Adjustment3).ConfigureAwait(false);
        await End(writer).ConfigureAwait(false); await End(writer).ConfigureAwait(false);

        Task Guide(string name, int? value) => value is { } number
            ? WriteGuideAsync(writer, name, "val " + number.ToString(CultureInfo.InvariantCulture)) : Task.CompletedTask;
    }

    public static async Task WritePaintAsync(XmlWriter writer, string preset, DrawingShapeFormat paint, DrawingShadow? shadow, ConversionContext context)
    {
        if (preset != "line" && paint.Fill == "solid" && paint.FillColor is { } fill) { await WriteSolidAsync(writer, fill, paint.FillOpacity ?? 100000).ConfigureAwait(false); }
        else if (paint.LinearGradient is { } gradient)
        { await WriteLinearGradientAsync(writer, gradient).ConfigureAwait(false); }
        else { await Start(writer, "noFill").ConfigureAwait(false); await End(writer).ConfigureAwait(false); }
        await Start(writer, "ln").ConfigureAwait(false); await Number(writer, "w", paint.StrokeWidth ?? 0).ConfigureAwait(false);
        if (paint.StrokeCap is { } cap) { await Attr(writer, "cap", cap switch { "round" => "rnd", "square" => "sq", _ => "flat" }).ConfigureAwait(false); }
        if (paint.Stroke == "solid" && paint.StrokeColor is { } stroke)
        { await WriteSolidAsync(writer, stroke, 100000).ConfigureAwait(false); await Start(writer, "prstDash").ConfigureAwait(false); await Attr(writer, "val", "solid").ConfigureAwait(false); await End(writer).ConfigureAwait(false); }
        else { await Start(writer, "noFill").ConfigureAwait(false); await End(writer).ConfigureAwait(false); }
        if (paint.StrokeJoin is "round" or "bevel" or "miter")
        {
            await Start(writer, paint.StrokeJoin).ConfigureAwait(false);
            if (paint.StrokeJoin == "miter") { await Attr(writer, "lim", "400000").ConfigureAwait(false); }
            await End(writer).ConfigureAwait(false);
        }
        await End(writer).ConfigureAwait(false);
        await DrawingShadowWriter.WriteAsync(writer, shadow, context).ConfigureAwait(false);
    }

    private static async Task WriteLinearGradientAsync(XmlWriter writer, DrawingLinearGradient fill)
    {
        await Start(writer, "gradFill").ConfigureAwait(false);
        await Attr(writer, "rotWithShape", "0").ConfigureAwait(false);
        await Start(writer, "gsLst").ConfigureAwait(false);
        await StopAsync(fill.StartPosition, fill.StartColor).ConfigureAwait(false);
        await StopAsync(100000, fill.EndColor).ConfigureAwait(false);
        await End(writer).ConfigureAwait(false);
        await Start(writer, "lin").ConfigureAwait(false);
        await Number(writer, "ang", fill.Angle).ConfigureAwait(false);
        await End(writer).ConfigureAwait(false);
        await End(writer).ConfigureAwait(false);

        async Task StopAsync(int position, string color)
        {
            await Start(writer, "gs").ConfigureAwait(false);
            await Number(writer, "pos", position).ConfigureAwait(false);
            await Start(writer, "srgbClr").ConfigureAwait(false);
            await Attr(writer, "val", color).ConfigureAwait(false);
            await End(writer).ConfigureAwait(false);
            await End(writer).ConfigureAwait(false);
        }
    }

    public static async Task WriteRoundedAsync(XmlWriter writer, long radius)
    {
        // ODF stores a physical radius. A preset adjustment would scale it when
        // the box changes size. Native guides keep it fixed, capped to half the
        // current shorter side, including for cell-resizing anchors.
        await Start(writer, "custGeom").ConfigureAwait(false); await Start(writer, "avLst").ConfigureAwait(false);
        await WriteGuideAsync(writer, "OdsOoxRadius", "val " + radius.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); await End(writer).ConfigureAwait(false);
        await Start(writer, "gdLst").ConfigureAwait(false);
        await WriteGuideAsync(writer, "OdsOoxCorner", "pin 0 OdsOoxRadius ssd2").ConfigureAwait(false);
        await WriteGuideAsync(writer, "OdsOoxRight", "+- w 0 OdsOoxCorner").ConfigureAwait(false); await WriteGuideAsync(writer, "OdsOoxBottom", "+- h 0 OdsOoxCorner").ConfigureAwait(false); await End(writer).ConfigureAwait(false);
        await Start(writer, "ahLst").ConfigureAwait(false); await End(writer).ConfigureAwait(false); await Start(writer, "cxnLst").ConfigureAwait(false); await End(writer).ConfigureAwait(false);
        await Start(writer, "rect").ConfigureAwait(false); await Attr(writer, "l", "0").ConfigureAwait(false); await Attr(writer, "t", "0").ConfigureAwait(false);
        await Attr(writer, "r", "w").ConfigureAwait(false); await Attr(writer, "b", "h").ConfigureAwait(false); await End(writer).ConfigureAwait(false);
        await Start(writer, "pathLst").ConfigureAwait(false); await Start(writer, "path").ConfigureAwait(false);
        await WritePointAsync(writer, "moveTo", "OdsOoxCorner", "0").ConfigureAwait(false); await WritePointAsync(writer, "lnTo", "OdsOoxRight", "0").ConfigureAwait(false);
        await WriteArcAsync(writer, "OdsOoxCorner", "OdsOoxCorner", "16200000", "5400000").ConfigureAwait(false); await WritePointAsync(writer, "lnTo", "w", "OdsOoxBottom").ConfigureAwait(false);
        await WriteArcAsync(writer, "OdsOoxCorner", "OdsOoxCorner", "0", "5400000").ConfigureAwait(false); await WritePointAsync(writer, "lnTo", "OdsOoxCorner", "h").ConfigureAwait(false);
        await WriteArcAsync(writer, "OdsOoxCorner", "OdsOoxCorner", "5400000", "5400000").ConfigureAwait(false); await WritePointAsync(writer, "lnTo", "0", "OdsOoxCorner").ConfigureAwait(false); await WriteArcAsync(writer, "OdsOoxCorner", "OdsOoxCorner", "10800000", "5400000").ConfigureAwait(false);
        await Start(writer, "close").ConfigureAwait(false); await End(writer).ConfigureAwait(false);
        await End(writer).ConfigureAwait(false); await End(writer).ConfigureAwait(false); await End(writer).ConfigureAwait(false);
    }

    public static async Task WriteGuideAsync(XmlWriter writer, string name, string formula)
    {
        await Start(writer, "gd").ConfigureAwait(false);
        await Attr(writer, "name", name).ConfigureAwait(false);
        await Attr(writer, "fmla", formula).ConfigureAwait(false);
        await End(writer).ConfigureAwait(false);
    }

    public static async Task WritePathAsync(XmlWriter writer, DrawingPathGeometry path, ConversionContext context)
    {
        await Start(writer, "custGeom").ConfigureAwait(false);
        foreach (var name in new[] { "avLst", "gdLst", "ahLst", "cxnLst" })
        { await Start(writer, name).ConfigureAwait(false); await End(writer).ConfigureAwait(false); }
        await Start(writer, "rect").ConfigureAwait(false);
        await Attr(writer, "l", "0").ConfigureAwait(false); await Attr(writer, "t", "0").ConfigureAwait(false);
        await Attr(writer, "r", "w").ConfigureAwait(false); await Attr(writer, "b", "h").ConfigureAwait(false); await End(writer).ConfigureAwait(false);
        await Start(writer, "pathLst").ConfigureAwait(false); await Start(writer, "path").ConfigureAwait(false);
        await Number(writer, "w", path.Width).ConfigureAwait(false); await Number(writer, "h", path.Height).ConfigureAwait(false);
        if (!path.Fill) { await Attr(writer, "fill", "none").ConfigureAwait(false); }
        var arcIndex = 0;
        foreach (var command in path.Commands)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (command.Command == DrawingPathCommand.Arc)
            {
                var arc = (arcIndex++ == 0 ? path.Arc : path.SecondArc)
                    ?? throw new InvalidOperationException("A drawing path arc must have radii and angles.");
                await WriteArcAsync(writer, arc.RadiusX.ToString(CultureInfo.InvariantCulture), arc.RadiusY.ToString(CultureInfo.InvariantCulture),
                    arc.StartAngle.ToString(CultureInfo.InvariantCulture), arc.SweepAngle.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                continue;
            }
            var element = command.Command switch
            {
                DrawingPathCommand.Move => "moveTo", DrawingPathCommand.Line => "lnTo",
                DrawingPathCommand.Quadratic => "quadBezTo", DrawingPathCommand.Cubic => "cubicBezTo",
                DrawingPathCommand.Close => "close", _ => throw new InvalidOperationException("Unexpected drawing path command.")
            };
            await Start(writer, element).ConfigureAwait(false);
            for (var index = 0; index < command.PointCount; index++)
            {
                var point = path.Points[command.PointStart + index];
                await Start(writer, "pt").ConfigureAwait(false);
                await Number(writer, "x", point.X).ConfigureAwait(false);
                await Number(writer, "y", point.Y).ConfigureAwait(false);
                await End(writer).ConfigureAwait(false);
            }
            await End(writer).ConfigureAwait(false);
        }
        await End(writer).ConfigureAwait(false); await End(writer).ConfigureAwait(false); await End(writer).ConfigureAwait(false);
    }

    public static async Task WritePointAsync(XmlWriter writer, string kind, string x, string y)
    {
        await Start(writer, kind).ConfigureAwait(false); await Start(writer, "pt").ConfigureAwait(false);
        await Attr(writer, "x", x).ConfigureAwait(false); await Attr(writer, "y", y).ConfigureAwait(false);
        await End(writer).ConfigureAwait(false); await End(writer).ConfigureAwait(false);
    }

    public static async Task WriteArcAsync(XmlWriter writer, string widthRadius, string heightRadius, string angle, string sweep)
    {
        await Start(writer, "arcTo").ConfigureAwait(false);
        await Attr(writer, "wR", widthRadius).ConfigureAwait(false); await Attr(writer, "hR", heightRadius).ConfigureAwait(false);
        await Attr(writer, "stAng", angle).ConfigureAwait(false); await Attr(writer, "swAng", sweep).ConfigureAwait(false);
        await End(writer).ConfigureAwait(false);
    }

    public static async Task WriteSolidAsync(XmlWriter writer, string color, int opacity)
    {
        await Start(writer, "solidFill").ConfigureAwait(false); await Start(writer, "srgbClr").ConfigureAwait(false);
        // Spreadsheet font/style colors carry opaque ARGB; DrawingML uses RGB.
        await Attr(writer, "val", color.Length == 8 ? color[2..] : color).ConfigureAwait(false);
        if (opacity != 100000) { await Start(writer, "alpha").ConfigureAwait(false); await Number(writer, "val", opacity).ConfigureAwait(false); await End(writer).ConfigureAwait(false); }
        await End(writer).ConfigureAwait(false); await End(writer).ConfigureAwait(false);
    }

    private static Task Start(XmlWriter writer, string name) => writer.WriteStartElementAsync("a", name, A);
    private static Task Attr(XmlWriter writer, string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
    private static Task Number(XmlWriter writer, string name, long value) => Attr(writer, name, value.ToString(CultureInfo.InvariantCulture));
    private static Task End(XmlWriter writer) => writer.WriteEndElementAsync();
}

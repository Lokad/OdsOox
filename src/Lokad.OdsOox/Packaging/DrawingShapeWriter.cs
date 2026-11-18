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

    public static async Task WritePaintAsync(XmlWriter writer, string preset, DrawingShapeFormat paint, DrawingShadow? shadow, ConversionContext context)
    {
        if (preset != "line" && paint.Fill == "solid" && paint.FillColor is { } fill) { await WriteSolidAsync(writer, fill, paint.FillOpacity ?? 100000).ConfigureAwait(false); }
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

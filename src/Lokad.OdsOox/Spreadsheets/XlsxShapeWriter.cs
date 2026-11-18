using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class XlsxShapeWriter
{
    private const string Xdr = XlsxDrawingWriter.Xdr;
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public static async Task WriteAsync(XmlWriter writer, DrawingPlacement placement, SpreadsheetShapeContent shape, SpreadsheetStyles styles, ConversionContext context)
    {
        var drawing = placement.Picture;
        var automaticWarning = false;
        await Start(Xdr, "sp").ConfigureAwait(false); await Start(Xdr, "nvSpPr").ConfigureAwait(false);
        await XlsxDrawingWriter.WriteIdentityAsync(writer, placement).ConfigureAwait(false);
        await Start(Xdr, "cNvSpPr").ConfigureAwait(false);
        if (shape.TextBox) { await Attr("txBox", "1").ConfigureAwait(false); }
        await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start(Xdr, "spPr").ConfigureAwait(false);
        await Start(A, "xfrm").ConfigureAwait(false);
        if (drawing.FlipHorizontal) { await Attr("flipH", "1").ConfigureAwait(false); }
        if (drawing.FlipVertical) { await Attr("flipV", "1").ConfigureAwait(false); }
        if (placement.End is null)
        {
            await Start(A, "off").ConfigureAwait(false); await Number("x", 0).ConfigureAwait(false); await Number("y", 0).ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start(A, "ext").ConfigureAwait(false); await Number("cx", drawing.Width).ConfigureAwait(false); await Number("cy", drawing.Height).ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        await End().ConfigureAwait(false);
        if (shape.Arc is { } arc) { await PartialEllipse(arc).ConfigureAwait(false); }
        else if (shape.Path is { } path) { await Path(path).ConfigureAwait(false); }
        else if (shape.CornerRadius is { } radius) { await Rounded(radius).ConfigureAwait(false); }
        else
        {
            await Start(A, "prstGeom").ConfigureAwait(false); await Attr("prst", shape.Preset).ConfigureAwait(false); await Start(A, "avLst").ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        var paint = shape.Format;
        if (shape.Preset != "line" && paint.Fill == "solid" && paint.FillColor is { } fill) { await Solid(fill, paint.FillOpacity ?? 100000).ConfigureAwait(false); }
        else { await Start(A, "noFill").ConfigureAwait(false); await End().ConfigureAwait(false); }
        await Start(A, "ln").ConfigureAwait(false); await Number("w", paint.StrokeWidth ?? 0).ConfigureAwait(false);
        if (paint.StrokeCap is { } cap) { await Attr("cap", cap switch { "round" => "rnd", "square" => "sq", _ => "flat" }).ConfigureAwait(false); }
        if (paint.Stroke == "solid" && paint.StrokeColor is { } stroke)
        { await Solid(stroke, 100000).ConfigureAwait(false); await Start(A, "prstDash").ConfigureAwait(false); await Attr("val", "solid").ConfigureAwait(false); await End().ConfigureAwait(false); }
        else { await Start(A, "noFill").ConfigureAwait(false); await End().ConfigureAwait(false); }
        if (paint.StrokeJoin is "round" or "bevel" or "miter")
        {
            await Start(A, paint.StrokeJoin).ConfigureAwait(false);
            if (paint.StrokeJoin == "miter") { await Attr("lim", "400000").ConfigureAwait(false); }
            await End().ConfigureAwait(false);
        }
        await End().ConfigureAwait(false);
        await DrawingShadowWriter.WriteAsync(writer, shape.Shadow, context).ConfigureAwait(false);
        await End().ConfigureAwait(false);
        if (shape.TextBox || shape.Paragraphs.Count != 0 || paint.Wrap is not null || shape.Direction is not null || shape.DefaultRightToLeft is not null)
        {
            await Start(Xdr, "txBody").ConfigureAwait(false); await Start(A, "bodyPr").ConfigureAwait(false);
            await Number("lIns", paint.Left ?? 0).ConfigureAwait(false); await Number("rIns", paint.Right ?? 0).ConfigureAwait(false);
            await Number("tIns", paint.Top ?? 0).ConfigureAwait(false); await Number("bIns", paint.Bottom ?? 0).ConfigureAwait(false);
            await Attr("wrap", paint.Wrap == false ? "none" : "square").ConfigureAwait(false); await Attr("anchor", paint.Vertical switch { "middle" => "ctr", "bottom" => "b", "justify" => "just", _ => "t" }).ConfigureAwait(false);
            if (shape.Direction is { } mode)
            {
                await Attr("vert", mode switch
                {
                    OdfWritingMode.VerticalRightToLeft => "eaVert", OdfWritingMode.VerticalLeftToRight => "mongolianVert",
                    OdfWritingMode.SidewaysRightToLeft => "vert", OdfWritingMode.SidewaysLeftToRight => "vert270", _ => "horz"
                }).ConfigureAwait(false);
                await Attr("rtlCol", mode == OdfWritingMode.RightToLeft ? "1" : "0").ConfigureAwait(false);
            }
            if (shape.TextBox) { await Start(A, "noAutofit").ConfigureAwait(false); await End().ConfigureAwait(false); }
            await End().ConfigureAwait(false); await Start(A, "lstStyle").ConfigureAwait(false); await Start(A, "defPPr").ConfigureAwait(false);
            if (shape.DefaultRightToLeft is { } defaults) { await Attr("rtl", defaults ? "1" : "0").ConfigureAwait(false); }
            if (shape.DefaultAlignment is { } alignment) { await Attr("algn", Alignment(alignment, shape.DefaultRightToLeft == true)).ConfigureAwait(false); }
            await Font("defRPr", shape.Font.Latin).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
            if (shape.Paragraphs.Count == 0)
            {
                await Start(A, "p").ConfigureAwait(false); await Font("endParaRPr", shape.Font.Latin).ConfigureAwait(false); await End().ConfigureAwait(false);
            }
            var previous = TextScript.Latin;
            foreach (var paragraph in shape.Paragraphs)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await Start(A, "p").ConfigureAwait(false); await Start(A, "pPr").ConfigureAwait(false);
                await Attr("algn", Alignment(paragraph.Alignment, paragraph.Direction == OdfWritingMode.RightToLeft)).ConfigureAwait(false);
                if (paragraph.Direction is { } paragraphMode) { await Attr("rtl", paragraphMode == OdfWritingMode.RightToLeft ? "1" : "0").ConfigureAwait(false); }
                await Font("defRPr", paragraph.Font.Latin).ConfigureAwait(false); await End().ConfigureAwait(false);
                if (paragraph.Runs.Count == 0) { await Text(0, paragraph.Text.Length, paragraph.Font).ConfigureAwait(false); }
                else
                {
                    foreach (var run in paragraph.Runs)
                    { await Text(run.Start, run.Length, styles.HeaderFonts(paragraph.Font, run.Font)).ConfigureAwait(false); }
                }
                await Font("endParaRPr", paragraph.Font.Latin).ConfigureAwait(false); await End().ConfigureAwait(false);

                async Task Text(int start, int length, FontSet fonts)
                {
                    var end = checked(start + length);
                    while (start < end)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        var segment = OdfTextScript.Next(paragraph.Text.AsSpan(start, end - start), previous, context);
                        var selected = fonts.Select(segment.Script); var stop = start + segment.Length;
                        while (start < stop)
                        {
                            var next = paragraph.Text.IndexOf('\n', start, stop - start); var count = (next < 0 ? stop : next) - start;
                            if (count != 0)
                            {
                                await Start(A, "r").ConfigureAwait(false); await Font("rPr", selected).ConfigureAwait(false); await Start(A, "t").ConfigureAwait(false);
                                await writer.WriteStringAsync(paragraph.Text.Substring(start, count)).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
                            }
                            start += count;
                            if (next >= 0)
                            { await Start(A, "br").ConfigureAwait(false); await Font("rPr", selected).ConfigureAwait(false); await End().ConfigureAwait(false); start++; }
                        }
                        previous = segment.Script;
                    }
                }
            }
            await End().ConfigureAwait(false);
        }
        await End().ConfigureAwait(false);

        Task Start(string ns, string name) => writer.WriteStartElementAsync(ns == A ? "a" : "xdr", name, ns);
        Task End() => writer.WriteEndElementAsync();
        Task Attr(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
        Task Number(string name, long value) => Attr(name, value.ToString(CultureInfo.InvariantCulture));
        async Task PartialEllipse(DrawingArc arc)
        {
            await Start(A, "custGeom").ConfigureAwait(false); await Start(A, "avLst").ConfigureAwait(false);
            await Guide("OdsOoxParam1", "val " + arc.Start.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await Guide("OdsOoxParam2", "val " + arc.End.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start(A, "gdLst").ConfigureAwait(false);
            foreach (var index in new[] { "1", "2" })
            {
                var p = "OdsOoxArc" + index; var parameter = "OdsOoxParam" + index;
                await Guide(p + "Dx", "cos wd2 " + parameter).ConfigureAwait(false);
                await Guide(p + "Dy", "sin hd2 " + parameter).ConfigureAwait(false);
                await Guide(p + "X", "+- hc " + p + "Dx 0").ConfigureAwait(false);
                await Guide(p + "Y", "+- vc " + p + "Dy 0").ConfigureAwait(false);
                await Guide(p + "Raw", "at2 " + p + "Dx " + p + "Dy").ConfigureAwait(false);
                await Guide(p + "Negative", "*/ " + p + "Raw -1 1").ConfigureAwait(false);
                await Guide(p + "Positive", "+- " + p + "Raw 21600000 0").ConfigureAwait(false);
                await Guide(p + "Angle", "?: " + p + "Negative " + p + "Positive " + p + "Raw").ConfigureAwait(false);
            }
            await Guide("OdsOoxSweepRaw", "+- OdsOoxArc2Angle 0 OdsOoxArc1Angle").ConfigureAwait(false);
            await Guide("OdsOoxSweepPositive", "+- OdsOoxSweepRaw 21600000 0").ConfigureAwait(false);
            await Guide("OdsOoxSweep", arc.Start == arc.End ? "val 0" : "?: OdsOoxSweepRaw OdsOoxSweepRaw OdsOoxSweepPositive").ConfigureAwait(false);
            await Guide("OdsOoxTextDx", "cos wd2 2700000").ConfigureAwait(false);
            await Guide("OdsOoxTextDy", "sin hd2 2700000").ConfigureAwait(false);
            await Guide("OdsOoxTextLeft", "+- hc 0 OdsOoxTextDx").ConfigureAwait(false);
            await Guide("OdsOoxTextRight", "+- hc OdsOoxTextDx 0").ConfigureAwait(false);
            await Guide("OdsOoxTextTop", "+- vc 0 OdsOoxTextDy").ConfigureAwait(false);
            await Guide("OdsOoxTextBottom", "+- vc OdsOoxTextDy 0").ConfigureAwait(false); await End().ConfigureAwait(false);
            foreach (var name in new[] { "ahLst", "cxnLst" }) { await Start(A, name).ConfigureAwait(false); await End().ConfigureAwait(false); }
            await Start(A, "rect").ConfigureAwait(false); await Attr("l", "OdsOoxTextLeft").ConfigureAwait(false); await Attr("t", "OdsOoxTextTop").ConfigureAwait(false);
            await Attr("r", "OdsOoxTextRight").ConfigureAwait(false); await Attr("b", "OdsOoxTextBottom").ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start(A, "pathLst").ConfigureAwait(false); await Start(A, "path").ConfigureAwait(false);
            if (shape.Preset == "arc") { await Attr("fill", "none").ConfigureAwait(false); }
            if (shape.Preset == "pie") { await Point("moveTo", "hc", "vc").ConfigureAwait(false); await Point("lnTo", "OdsOoxArc1X", "OdsOoxArc1Y").ConfigureAwait(false); }
            else { await Point("moveTo", "OdsOoxArc1X", "OdsOoxArc1Y").ConfigureAwait(false); }
            await Arc("wd2", "hd2", "OdsOoxArc1Angle", "OdsOoxSweep").ConfigureAwait(false);
            if (shape.Preset != "arc") { await Start(A, "close").ConfigureAwait(false); await End().ConfigureAwait(false); }
            await End().ConfigureAwait(false);
            // Preserve the declared ellipse viewport even when the painted arc occupies less of it.
            await Start(A, "path").ConfigureAwait(false); await Attr("fill", "none").ConfigureAwait(false); await Attr("stroke", "0").ConfigureAwait(false);
            await Point("moveTo", "l", "t").ConfigureAwait(false); await Point("lnTo", "r", "t").ConfigureAwait(false);
            await Point("lnTo", "r", "b").ConfigureAwait(false); await Point("lnTo", "l", "b").ConfigureAwait(false);
            await Start(A, "close").ConfigureAwait(false); await End().ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        async Task Path(SpreadsheetShapePath path)
        {
            await Start(A, "custGeom").ConfigureAwait(false);
            foreach (var name in new[] { "avLst", "gdLst", "ahLst", "cxnLst" })
            { await Start(A, name).ConfigureAwait(false); await End().ConfigureAwait(false); }
            await Start(A, "rect").ConfigureAwait(false); await Attr("l", "0").ConfigureAwait(false); await Attr("t", "0").ConfigureAwait(false);
            await Attr("r", "w").ConfigureAwait(false); await Attr("b", "h").ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start(A, "pathLst").ConfigureAwait(false); await Start(A, "path").ConfigureAwait(false);
            await Number("w", path.Width).ConfigureAwait(false); await Number("h", path.Height).ConfigureAwait(false);
            // An open path has no enclosed fill region. Keep the shape's fill
            // declaration separately, without painting an invented closing edge.
            if (!path.Fill) { await Attr("fill", "none").ConfigureAwait(false); }
            foreach (var command in path.Commands)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var name = command.Command switch { DrawingPathCommand.Move => "moveTo", DrawingPathCommand.Line => "lnTo", DrawingPathCommand.Quadratic => "quadBezTo", DrawingPathCommand.Cubic => "cubicBezTo", DrawingPathCommand.Close => "close", _ => throw new InvalidOperationException("Unexpected drawing path command.") };
                await Start(A, name).ConfigureAwait(false);
                for (var index = 0; index < command.PointCount; index++)
                {
                    var point = path.Points[command.PointStart + index]; await Start(A, "pt").ConfigureAwait(false);
                    await Number("x", point.X).ConfigureAwait(false); await Number("y", point.Y).ConfigureAwait(false); await End().ConfigureAwait(false);
                }
                await End().ConfigureAwait(false);
            }
            await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        async Task Rounded(long radius)
        {
            // ODF stores a physical radius. A preset adjustment would scale it when
            // the box changes size. Native guides keep it fixed, capped to half the
            // current shorter side, including for cell-resizing anchors.
            await Start(A, "custGeom").ConfigureAwait(false); await Start(A, "avLst").ConfigureAwait(false);
            await Guide("OdsOoxRadius", "val " + radius.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start(A, "gdLst").ConfigureAwait(false);
            await Guide("OdsOoxCorner", "pin 0 OdsOoxRadius ssd2").ConfigureAwait(false);
            await Guide("OdsOoxRight", "+- w 0 OdsOoxCorner").ConfigureAwait(false); await Guide("OdsOoxBottom", "+- h 0 OdsOoxCorner").ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start(A, "ahLst").ConfigureAwait(false); await End().ConfigureAwait(false); await Start(A, "cxnLst").ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start(A, "rect").ConfigureAwait(false); await Attr("l", "0").ConfigureAwait(false); await Attr("t", "0").ConfigureAwait(false);
            await Attr("r", "w").ConfigureAwait(false); await Attr("b", "h").ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start(A, "pathLst").ConfigureAwait(false); await Start(A, "path").ConfigureAwait(false);
            await Point("moveTo", "OdsOoxCorner", "0").ConfigureAwait(false); await Point("lnTo", "OdsOoxRight", "0").ConfigureAwait(false);
            await Arc("OdsOoxCorner", "OdsOoxCorner", "16200000", "5400000").ConfigureAwait(false); await Point("lnTo", "w", "OdsOoxBottom").ConfigureAwait(false);
            await Arc("OdsOoxCorner", "OdsOoxCorner", "0", "5400000").ConfigureAwait(false); await Point("lnTo", "OdsOoxCorner", "h").ConfigureAwait(false);
            await Arc("OdsOoxCorner", "OdsOoxCorner", "5400000", "5400000").ConfigureAwait(false); await Point("lnTo", "0", "OdsOoxCorner").ConfigureAwait(false); await Arc("OdsOoxCorner", "OdsOoxCorner", "10800000", "5400000").ConfigureAwait(false);
            await Start(A, "close").ConfigureAwait(false); await End().ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        async Task Guide(string name, string formula)
        { await Start(A, "gd").ConfigureAwait(false); await Attr("name", name).ConfigureAwait(false); await Attr("fmla", formula).ConfigureAwait(false); await End().ConfigureAwait(false); }
        async Task Point(string kind, string x, string y)
        { await Start(A, kind).ConfigureAwait(false); await Start(A, "pt").ConfigureAwait(false); await Attr("x", x).ConfigureAwait(false); await Attr("y", y).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false); }
        async Task Arc(string widthRadius, string heightRadius, string angle, string sweep)
        {
            await Start(A, "arcTo").ConfigureAwait(false); await Attr("wR", widthRadius).ConfigureAwait(false); await Attr("hR", heightRadius).ConfigureAwait(false);
            await Attr("stAng", angle).ConfigureAwait(false); await Attr("swAng", sweep).ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        async Task Solid(string color, int opacity)
        {
            await Start(A, "solidFill").ConfigureAwait(false); await Start(A, "srgbClr").ConfigureAwait(false);
            // Spreadsheet font/style colors carry opaque ARGB; DrawingML uses RGB.
            await Attr("val", color.Length == 8 ? color[2..] : color).ConfigureAwait(false);
            if (opacity != 100000) { await Start(A, "alpha").ConfigureAwait(false); await Number("val", opacity).ConfigureAwait(false); await End().ConfigureAwait(false); }
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        async Task Font(string kind, FontSpec font)
        {
            if (font.AutomaticColor == true && !automaticWarning)
            { context.Unsupported("Automatic shape text color has no qualified native selector; fixed RGB or black is retained."); automaticWarning = true; }
            await Start(A, kind).ConfigureAwait(false);
            await Number("sz", (long)Math.Round(font.Size * 100, MidpointRounding.AwayFromZero)).ConfigureAwait(false);
            await Attr("b", font.Bold ? "1" : "0").ConfigureAwait(false); await Attr("i", font.Italic ? "1" : "0").ConfigureAwait(false);
            await Attr("u", font.Underline switch { "none" => "none", "double" => "dbl", _ => "sng" }).ConfigureAwait(false);
            await Attr("strike", font.Strike ? "sngStrike" : "noStrike").ConfigureAwait(false);
            await Solid(font.Color ?? "000000", 100000).ConfigureAwait(false);
            foreach (var script in new[] { "latin", "ea", "cs" })
            {
                await Start(A, script).ConfigureAwait(false); await Attr("typeface", font.Name).ConfigureAwait(false);
                if (font.Family is { } family) { await Number("pitchFamily", (int)family * 16).ConfigureAwait(false); }
                await End().ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
        }
    }

    private static string Alignment(string alignment, bool rightToLeft) => alignment switch
    {
        "center" => "ctr", "right" => "r", "justify" => "just",
        "start" when rightToLeft => "r", "end" when !rightToLeft => "r", _ => "l"
    };
}

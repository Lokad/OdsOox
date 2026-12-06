using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class XlsxShapeWriter
{
    private const string Xdr = XlsxDrawingWriter.Xdr;
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public static async Task WriteAsync(XmlWriter writer, DrawingPlacement placement, SpreadsheetShapeContent shape, SpreadsheetStyles styles,
        ConversionContext context, bool grouped)
    {
        var drawing = placement.Picture;
        var automaticWarning = false;
        var underlineWarning = false;
        var hasLabel = shape.Paragraphs.Any(paragraph => paragraph.Text.Length != 0);
        var shapeUnderline = hasLabel ? FixedUnderline(shape.Font.Latin) : null;
        var automaticShapeColor = hasLabel && !grouped && !shape.TextBox && drawing.Start is null
            && drawing.Width > 0 && drawing.Height > 0 && shape.Preset == "rect" && shape.CornerRadius is null
            && shape.Format is { Fill: "solid", FillColor: not null, FillOpacity: null or 100000, Stroke: "none" }
            && IsUnboundAutomaticColor(shape.Font.Latin);
        if (!hasLabel && shape.Font.Latin.UnderlineColor is not (null or "auto")) { ReportUnderlineLoss(); }
        await Start(Xdr, "sp").ConfigureAwait(false); await Start(Xdr, "nvSpPr").ConfigureAwait(false);
        await XlsxDrawingWriter.WriteIdentityAsync(writer, placement).ConfigureAwait(false);
        await Start(Xdr, "cNvSpPr").ConfigureAwait(false);
        if (shape.TextBox) { await Attr("txBox", "1").ConfigureAwait(false); }
        await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        await Start(Xdr, "spPr").ConfigureAwait(false);
        await Start(A, "xfrm").ConfigureAwait(false);
        if (shape.Rotation != 0) { await Number("rot", shape.Rotation).ConfigureAwait(false); }
        if (drawing.FlipHorizontal) { await Attr("flipH", "1").ConfigureAwait(false); }
        if (drawing.FlipVertical) { await Attr("flipV", "1").ConfigureAwait(false); }
        if (placement.End is null) { await XlsxDrawingWriter.WriteBoundsAsync(writer, drawing, grouped || shape.Rotation != 0).ConfigureAwait(false); }
        await End().ConfigureAwait(false);
        if (shape.Arc is { } arc) { await PartialEllipse(arc).ConfigureAwait(false); }
        else if (shape.Path is { } path) { await DrawingShapeWriter.WritePathAsync(writer, path, context).ConfigureAwait(false); }
        else if (shape.CornerRadius is { } radius) { await DrawingShapeWriter.WriteRoundedAsync(writer, radius).ConfigureAwait(false); }
        else { await DrawingShapeWriter.WritePresetAsync(writer, shape.Preset).ConfigureAwait(false); }
        var paint = shape.Format;
        await DrawingShapeWriter.WritePaintAsync(writer, shape.Preset, paint, shape.Shadow, context).ConfigureAwait(false);
        await End().ConfigureAwait(false);
        if (shape.TextBox || shape.Paragraphs.Count != 0 || paint.Wrap is not null || shape.Direction is not null
            || shape.DefaultRightToLeft is not null || shape.DefaultHangingPunctuation is not null
            || shape.InsertionTabStops is { Count: > 0 } || shape.Font.Languages is not null || shape.Font.Latin.Kerning is not null)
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
            if (shape.TextBox) { await Start(A, shape.AutoGrowHeight ? "spAutoFit" : "noAutofit").ConfigureAwait(false); await End().ConfigureAwait(false); }
            await End().ConfigureAwait(false); await Start(A, "lstStyle").ConfigureAwait(false); await Start(A, "defPPr").ConfigureAwait(false);
            if (shape.DefaultRightToLeft is { } defaults) { await Attr("rtl", defaults ? "1" : "0").ConfigureAwait(false); }
            if (shape.DefaultAlignment is { } alignment) { await Attr("algn", Alignment(alignment, shape.DefaultRightToLeft == true)).ConfigureAwait(false); }
            await Punctuation(shape.DefaultHangingPunctuation).ConfigureAwait(false);
            await Font("defRPr", shape.Font.Latin, null, shapeUnderline, null, automaticShapeColor).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
            if (shape.Paragraphs.Count == 0)
            {
                var language = InsertionLanguage(shape.Font.Languages);
                await Start(A, "p").ConfigureAwait(false);
                if (shape.DefaultHangingPunctuation is not null || shape.InsertionTabStops is { Count: > 0 } || language is not null)
                {
                    await Start(A, "pPr").ConfigureAwait(false);
                    await Punctuation(shape.DefaultHangingPunctuation).ConfigureAwait(false);
                    await TabStops(shape.InsertionTabStops).ConfigureAwait(false);
                    if (language is not null) { await Font("defRPr", shape.Font.Latin, language, null, shapeUnderline, false).ConfigureAwait(false); }
                    await End().ConfigureAwait(false);
                }
                await Font("endParaRPr", shape.Font.Latin, language, null, shapeUnderline, false).ConfigureAwait(false); await End().ConfigureAwait(false);
            }
            var previous = TextScript.Latin;
            foreach (var paragraph in shape.Paragraphs)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await Start(A, "p").ConfigureAwait(false); await Start(A, "pPr").ConfigureAwait(false);
                if (paragraph.LabelLeftMargin is > 0 and { } left) { await Number("marL", left).ConfigureAwait(false); }
                if (paragraph.LabelFirstLineIndent is not (null or 0) and { } indent) { await Number("indent", indent).ConfigureAwait(false); }
                if (paragraph.DefaultTabInterval is { } interval) { await Number("defTabSz", interval).ConfigureAwait(false); }
                await Attr("algn", Alignment(paragraph.Alignment, paragraph.Direction == OdfWritingMode.RightToLeft)).ConfigureAwait(false);
                if (paragraph.Direction is { } paragraphMode) { await Attr("rtl", paragraphMode == OdfWritingMode.RightToLeft ? "1" : "0").ConfigureAwait(false); }
                await Punctuation(paragraph.HangingPunctuation).ConfigureAwait(false);
                if (paragraph.LabelLineSpacing is { } spacing)
                { await Spacing("lnSpc", spacing.IsProportional ? "spcPct" : "spcPts", spacing.Value).ConfigureAwait(false); }
                if (paragraph.LabelSpaceBefore is > 0 and { } before)
                { await Spacing("spcBef", "spcPts", before).ConfigureAwait(false); }
                if (paragraph.LabelSpaceAfter is > 0 and { } after)
                { await Spacing("spcAft", "spcPts", after).ConfigureAwait(false); }
                await TabStops(paragraph.TabStops).ConfigureAwait(false);
                // A paragraph-wide tag would also apply to runs with no authored language.
                var emptyLanguage = paragraph.Text.Length == 0 ? InsertionLanguage(paragraph.Font.Languages) : null;
                var paragraphUnderline = paragraph.Text.Length == 0 ? null : FixedUnderline(paragraph.Font.Latin);
                var automaticParagraphColor = automaticShapeColor && IsUnboundAutomaticColor(paragraph.Font.Latin);
                await Font("defRPr", paragraph.Font.Latin, emptyLanguage, paragraphUnderline, shapeUnderline, automaticShapeColor).ConfigureAwait(false); await End().ConfigureAwait(false);
                if (paragraph.Runs.Count == 0) { await Text(0, paragraph.Text.Length, paragraph.Font).ConfigureAwait(false); }
                else
                {
                    foreach (var run in paragraph.Runs)
                    { await Text(run.Start, run.Length, styles.ShapeFonts(paragraph.Font, run.Font)).ConfigureAwait(false); }
                }
                await Font("endParaRPr", paragraph.Font.Latin, emptyLanguage ?? paragraph.Font.Languages?.Select(previous).Value,
                    paragraphUnderline, paragraphUnderline, automaticShapeColor).ConfigureAwait(false);
                await End().ConfigureAwait(false);

                async Task Text(int start, int length, FontSet fonts)
                {
                    var end = checked(start + length);
                    while (start < end)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        var segment = OdfTextScript.Next(paragraph.Text.AsSpan(start, end - start), previous, context);
                        var selected = fonts.Select(segment.Script); var stop = start + segment.Length;
                        var language = fonts.Languages?.Select(segment.Script) ?? default;
                        language.ValidateActive(context);
                        while (start < stop)
                        {
                            var next = paragraph.Text.IndexOf('\n', start, stop - start); var count = (next < 0 ? stop : next) - start;
                            if (count != 0)
                            {
                                await Start(A, "r").ConfigureAwait(false);
                                await Font("rPr", selected, language.Value, FixedUnderline(selected), paragraphUnderline, automaticParagraphColor).ConfigureAwait(false);
                                await Start(A, "t").ConfigureAwait(false);
                                await writer.WriteStringAsync(paragraph.Text.Substring(start, count)).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
                            }
                            start += count;
                            if (next >= 0)
                            {
                                await Start(A, "br").ConfigureAwait(false);
                                await Font("rPr", selected, language.Value, FixedUnderline(selected), paragraphUnderline, automaticParagraphColor).ConfigureAwait(false);
                                await End().ConfigureAwait(false); start++;
                            }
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
        Task Punctuation(bool? hanging) => hanging is null ? Task.CompletedTask : Attr("hangingPunct", hanging.Value ? "1" : "0");
        Task Number(string name, long value) => Attr(name, value.ToString(CultureInfo.InvariantCulture));
        async Task Spacing(string property, string unit, int value)
        {
            await Start(A, property).ConfigureAwait(false);
            await Start(A, unit).ConfigureAwait(false);
            await Number("val", value).ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }

        async Task TabStops(IReadOnlyList<DrawingTabStop>? stops)
        {
            if (stops is not { Count: > 0 }) { return; }
            // Store the resolved list on the paragraph. An empty list replaces all inherited source stops.
            await Start(A, "tabLst").ConfigureAwait(false);
            foreach (var stop in stops)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await Start(A, "tab").ConfigureAwait(false);
                await Number("pos", stop.Position).ConfigureAwait(false);
                await Attr("algn", stop.Alignment switch
                {
                    DrawingTabAlignment.Left => "l",
                    DrawingTabAlignment.Center => "ctr",
                    DrawingTabAlignment.Right => "r",
                    DrawingTabAlignment.Decimal => "dec",
                    _ => throw new InvalidOperationException("Unexpected drawing tab alignment.")
                }).ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
        }
        async Task PartialEllipse(DrawingArc arc)
        {
            await Start(A, "custGeom").ConfigureAwait(false); await Start(A, "avLst").ConfigureAwait(false);
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxParam1", "val " + arc.Start.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxParam2", "val " + arc.End.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start(A, "gdLst").ConfigureAwait(false);
            foreach (var index in new[] { "1", "2" })
            {
                var p = "OdsOoxArc" + index; var parameter = "OdsOoxParam" + index;
                await DrawingShapeWriter.WriteGuideAsync(writer, p + "Dx", "cos wd2 " + parameter).ConfigureAwait(false);
                await DrawingShapeWriter.WriteGuideAsync(writer, p + "Dy", "sin hd2 " + parameter).ConfigureAwait(false);
                await DrawingShapeWriter.WriteGuideAsync(writer, p + "X", "+- hc " + p + "Dx 0").ConfigureAwait(false);
                await DrawingShapeWriter.WriteGuideAsync(writer, p + "Y", "+- vc " + p + "Dy 0").ConfigureAwait(false);
                await DrawingShapeWriter.WriteGuideAsync(writer, p + "Raw", "at2 " + p + "Dx " + p + "Dy").ConfigureAwait(false);
                await DrawingShapeWriter.WriteGuideAsync(writer, p + "Negative", "*/ " + p + "Raw -1 1").ConfigureAwait(false);
                await DrawingShapeWriter.WriteGuideAsync(writer, p + "Positive", "+- " + p + "Raw 21600000 0").ConfigureAwait(false);
                await DrawingShapeWriter.WriteGuideAsync(writer, p + "Angle", "?: " + p + "Negative " + p + "Positive " + p + "Raw").ConfigureAwait(false);
            }
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxSweepRaw", "+- OdsOoxArc2Angle 0 OdsOoxArc1Angle").ConfigureAwait(false);
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxSweepPositive", "+- OdsOoxSweepRaw 21600000 0").ConfigureAwait(false);
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxSweep", arc.Start == arc.End ? "val 0" : "?: OdsOoxSweepRaw OdsOoxSweepRaw OdsOoxSweepPositive").ConfigureAwait(false);
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxTextDx", "cos wd2 2700000").ConfigureAwait(false);
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxTextDy", "sin hd2 2700000").ConfigureAwait(false);
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxTextLeft", "+- hc 0 OdsOoxTextDx").ConfigureAwait(false);
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxTextRight", "+- hc OdsOoxTextDx 0").ConfigureAwait(false);
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxTextTop", "+- vc 0 OdsOoxTextDy").ConfigureAwait(false);
            await DrawingShapeWriter.WriteGuideAsync(writer, "OdsOoxTextBottom", "+- vc OdsOoxTextDy 0").ConfigureAwait(false); await End().ConfigureAwait(false);
            foreach (var name in new[] { "ahLst", "cxnLst" }) { await Start(A, name).ConfigureAwait(false); await End().ConfigureAwait(false); }
            await Start(A, "rect").ConfigureAwait(false); await Attr("l", "OdsOoxTextLeft").ConfigureAwait(false); await Attr("t", "OdsOoxTextTop").ConfigureAwait(false);
            await Attr("r", "OdsOoxTextRight").ConfigureAwait(false); await Attr("b", "OdsOoxTextBottom").ConfigureAwait(false); await End().ConfigureAwait(false);
            await Start(A, "pathLst").ConfigureAwait(false); await Start(A, "path").ConfigureAwait(false);
            if (shape.Preset == "arc") { await Attr("fill", "none").ConfigureAwait(false); }
            if (shape.Preset == "pie") { await DrawingShapeWriter.WritePointAsync(writer, "moveTo", "hc", "vc").ConfigureAwait(false); await DrawingShapeWriter.WritePointAsync(writer, "lnTo", "OdsOoxArc1X", "OdsOoxArc1Y").ConfigureAwait(false); }
            else { await DrawingShapeWriter.WritePointAsync(writer, "moveTo", "OdsOoxArc1X", "OdsOoxArc1Y").ConfigureAwait(false); }
            await DrawingShapeWriter.WriteArcAsync(writer, "wd2", "hd2", "OdsOoxArc1Angle", "OdsOoxSweep").ConfigureAwait(false);
            if (shape.Preset != "arc") { await Start(A, "close").ConfigureAwait(false); await End().ConfigureAwait(false); }
            await End().ConfigureAwait(false);
            // Preserve the declared ellipse viewport even when the painted arc occupies less of it.
            await Start(A, "path").ConfigureAwait(false); await Attr("fill", "none").ConfigureAwait(false); await Attr("stroke", "0").ConfigureAwait(false);
            await DrawingShapeWriter.WritePointAsync(writer, "moveTo", "l", "t").ConfigureAwait(false); await DrawingShapeWriter.WritePointAsync(writer, "lnTo", "r", "t").ConfigureAwait(false);
            await DrawingShapeWriter.WritePointAsync(writer, "lnTo", "r", "b").ConfigureAwait(false); await DrawingShapeWriter.WritePointAsync(writer, "lnTo", "l", "b").ConfigureAwait(false);
            await Start(A, "close").ConfigureAwait(false); await End().ConfigureAwait(false);
            await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        string? InsertionLanguage(SpreadsheetTextLanguages? languages)
        {
            if (languages is null) { return null; }
            languages.Latin.ValidateActive(context); languages.Asian.ValidateActive(context); languages.Complex.ValidateActive(context);
            var latin = languages.Latin.Value; var asian = languages.Asian.Value; var complex = languages.Complex.Value;
            var language = latin ?? asian ?? complex;
            if (asian is not null && !string.Equals(asian, language, StringComparison.OrdinalIgnoreCase)
                || complex is not null && !string.Equals(complex, language, StringComparison.OrdinalIgnoreCase))
            { context.Unsupported("An empty shape insertion point stores one language tag. Lossy conversion retains the first authored script language."); }
            return language;
        }

        static string? FixedUnderline(FontSpec font) =>
            (font.Underline == "single" || font.Underline == "double" && !font.ImplicitShapeUnderlineType)
            && font.UnderlineColor is { } color and not "auto" ? color : null;

        void ReportUnderlineLoss()
        {
            if (underlineWarning) { return; }
            context.Unsupported("Separate shape underline color requires a qualified single or double underline on editable label text; the native line follows its text color.");
            underlineWarning = true;
        }

        async Task Font(string kind, FontSpec font, string? language, string? underline, string? inheritedUnderline, bool automaticColor)
        {
            var omitTextFill = automaticColor && IsUnboundAutomaticColor(font);
            if (font.AutomaticColor == true && !automaticWarning)
            {
                context.Unsupported(omitTextFill && context.AllowsLossy
                    ? "Automatic shape text color uses the native default, which may become fixed after an editor save."
                    : "Automatic shape text color has no qualified native selector; fixed RGB or black is retained.");
                automaticWarning = true;
            }
            await Start(A, kind).ConfigureAwait(false);
            if (language is not null) { await Attr("lang", language).ConfigureAwait(false); }
            // The enabled threshold covers the supported 1–409 pt sizes. Excel treats zero as off.
            if (font.Kerning is { } kerning) { await Attr("kern", kerning ? "100" : "400000").ConfigureAwait(false); }
            if (font.LetterSpacing is { } spacing) { await Number("spc", spacing).ConfigureAwait(false); }
            await Number("sz", (long)Math.Round(font.Size * 100, MidpointRounding.AwayFromZero)).ConfigureAwait(false);
            await Attr("b", font.Bold ? "1" : "0").ConfigureAwait(false); await Attr("i", font.Italic ? "1" : "0").ConfigureAwait(false);
            await Attr("u", font.Underline switch
            { "none" => "none", "double" => "dbl", _ => font.BoldShapeUnderline ? "heavy" : "sng" }).ConfigureAwait(false);
            await Attr("strike", font.Strike ? "sngStrike" : "noStrike").ConfigureAwait(false);
            if (!omitTextFill) { await DrawingShapeWriter.WriteSolidAsync(writer, font.Color ?? "000000", 100000).ConfigureAwait(false); }
            if (underline is not null)
            {
                await Start(A, "uFill").ConfigureAwait(false);
                await DrawingShapeWriter.WriteSolidAsync(writer, underline, 100000).ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            else
            {
                if (font.UnderlineColor is not (null or "auto")) { ReportUnderlineLoss(); }
                if (inheritedUnderline is not null)
                {
                    await Start(A, "uFillTx").ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
            }
            foreach (var script in new[] { "latin", "ea", "cs" })
            {
                await Start(A, script).ConfigureAwait(false); await Attr("typeface", font.Name).ConfigureAwait(false);
                if (font.Family is { } family) { await Number("pitchFamily", (int)family * 16).ConfigureAwait(false); }
                await End().ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
        }
    }

    private static bool IsUnboundAutomaticColor(FontSpec font) => font is { AutomaticColor: true, Color: null };

    private static string Alignment(string alignment, bool rightToLeft) => alignment switch
    {
        "center" => "ctr", "right" => "r", "justify" => "just",
        "start" when rightToLeft => "r", "end" when !rightToLeft => "r", _ => "l"
    };
}

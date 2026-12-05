using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class XlsxChartWriter
{
    private const string C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Xdr = XlsxDrawingWriter.Xdr;
    private const string DefaultSeriesColor = "99CCFF";

    public static string RelationshipId(uint id) => "rIdChart" + Number(id);

    public static async Task FrameAsync(XmlWriter writer, DrawingPlacement placement, bool grouped)
    {
        await Start("graphicFrame").ConfigureAwait(false);
        await Start("nvGraphicFramePr").ConfigureAwait(false);
        await XlsxDrawingWriter.WriteIdentityAsync(writer, placement).ConfigureAwait(false);
        await Start("cNvGraphicFramePr").ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await Start("xfrm").ConfigureAwait(false);
        await XlsxDrawingWriter.WriteBoundsAsync(writer, placement.Picture, grouped).ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await writer.WriteStartElementAsync("a", "graphic", A).ConfigureAwait(false);
        await writer.WriteStartElementAsync("a", "graphicData", A).ConfigureAwait(false);
        await Attr("uri", C).ConfigureAwait(false);
        await writer.WriteStartElementAsync("c", "chart", C).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("r", "id", R, RelationshipId(placement.Id)).ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await End().ConfigureAwait(false);

        Task Start(string name) => writer.WriteStartElementAsync("xdr", name, Xdr);
        Task Attr(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
        Task End() => writer.WriteEndElementAsync();
    }

    public static async Task WriteAsync(XmlWriter writer, SpreadsheetChartContent chart, ConversionContext context)
    {
        await Start("chartSpace").ConfigureAwait(false);
        await Start("chart").ConfigureAwait(false);
        if (chart.Title is { } title) { await TitleAsync(title).ConfigureAwait(false); }
        else { await Value("autoTitleDeleted", "1").ConfigureAwait(false); }
        await Start("plotArea").ConfigureAwait(false);
        if (chart.ManualLayout is { } layout)
        {
            await Start("layout").ConfigureAwait(false);
            await Start("manualLayout").ConfigureAwait(false);
            await Value("layoutTarget", layout.Inner ? "inner" : "outer").ConfigureAwait(false);
            await Value("xMode", "edge").ConfigureAwait(false);
            await Value("yMode", "edge").ConfigureAwait(false);
            await Value("wMode", "factor").ConfigureAwait(false);
            await Value("hMode", "factor").ConfigureAwait(false);
            await Value("x", XmlConvert.ToString(layout.X)).ConfigureAwait(false);
            await Value("y", XmlConvert.ToString(layout.Y)).ConfigureAwait(false);
            await Value("w", XmlConvert.ToString(layout.Width)).ConfigureAwait(false);
            await Value("h", XmlConvert.ToString(layout.Height)).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        var line = chart.Kind == SpreadsheetChartKind.Line;
        var scatter = chart.Kind == SpreadsheetChartKind.Scatter;
        var bubble = chart.Kind == SpreadsheetChartKind.Bubble;
        var numericX = scatter || bubble;
        var area = chart.Kind == SpreadsheetChartKind.Area;
        var radar = chart.Kind is SpreadsheetChartKind.Radar or SpreadsheetChartKind.FilledRadar;
        var circular = chart.IsCircular;
        var horizontal = chart.Bar.Horizontal;
        var localData = chart.LocalData;
        var categories = localData is null && chart.Categories is { } range ? Formula(range) : null;
        var hierarchicalCategories = chart.Categories is { IsRectangle: true };
        var reverseRings = chart.Kind == SpreadsheetChartKind.Doughnut && chart.XAxis.Reversed;
        var stockVolume = chart.Kind == SpreadsheetChartKind.Stock && chart.SecondaryAxis is not null;
        var primaryLineEnd = chart.SecondaryAxis?.FirstSeries ?? chart.Series.Count;
        await WritePlotAsync(stockVolume ? SpreadsheetChartKind.Bar : chart.Kind, 0,
            stockVolume ? 1 : chart.LineSeriesStart ?? primaryLineEnd, false).ConfigureAwait(false);
        if (chart.LineSeriesStart is { } lineStart && lineStart < primaryLineEnd)
        { await WritePlotAsync(SpreadsheetChartKind.Line, lineStart, primaryLineEnd, false).ConfigureAwait(false); }
        if (chart.SecondaryAxis is { } secondary)
        {
            await WritePlotAsync(chart.LineSeriesStart.HasValue ? SpreadsheetChartKind.Line : chart.Kind,
                secondary.FirstSeries, chart.Series.Count, true).ConfigureAwait(false);
        }
        if (!circular)
        {
            // OOXML radar categories advance in the opposite angular direction.
            var categoryAxis = radar ? chart.XAxis with { Reversed = !chart.XAxis.Reversed } : chart.XAxis;
            await AxisAsync(numericX ? "valAx" : chart.XAxis.IsDate ? "dateAx" : "catAx", "1", "2", horizontal ? "l" : "b", categoryAxis).ConfigureAwait(false);
            await AxisAsync("valAx", "2", "1", horizontal ? "b" : "l", chart.YAxis).ConfigureAwait(false);
        }
        if (chart.SecondaryAxis is { } alternate)
        {
            var horizontalMirror = new ChartAxis(default, chart.XAxis.Reversed, ChartLabelPosition.Hidden, default, default)
            { Hidden = true };
            await AxisAsync(scatter ? "valAx" : "catAx", "3", "4", "t", horizontalMirror).ConfigureAwait(false);
            await AxisAsync("valAx", "4", "3", "r", alternate.Axis).ConfigureAwait(false);
        }
        if (chart.PlotWallFill != default)
        {
            await Start("spPr").ConfigureAwait(false);
            await FillAsync(chart.PlotWallFill, null).ConfigureAwait(false);
            await StrokeAsync(new(null, 0, null, false), "000000").ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        await End().ConfigureAwait(false);
        if (chart.LegendPosition is { } legend)
        {
            await Start("legend").ConfigureAwait(false);
            await Value("legendPos", legend).ConfigureAwait(false);
            await Value("overlay", "0").ConfigureAwait(false);
            if (chart.LegendFill != default)
            {
                await Start("spPr").ConfigureAwait(false);
                await FillAsync(chart.LegendFill, null).ConfigureAwait(false);
                if (chart.LegendStroke != default)
                { await StrokeAsync(chart.LegendStroke, "000000").ConfigureAwait(false); }
                else
                {
                    await writer.WriteStartElementAsync("a", "ln", A).ConfigureAwait(false);
                    await NoFillAsync().ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
                await End().ConfigureAwait(false);
            }
            if (chart.LegendFontSize is { } size)
            {
                await Start("txPr").ConfigureAwait(false);
                await writer.WriteStartElementAsync("a", "bodyPr", A).ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await writer.WriteStartElementAsync("a", "lstStyle", A).ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await writer.WriteStartElementAsync("a", "p", A).ConfigureAwait(false);
                await writer.WriteStartElementAsync("a", "pPr", A).ConfigureAwait(false);
                await writer.WriteStartElementAsync("a", "defRPr", A).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "sz", null, Number(size)).ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
        }
        await Value("plotVisOnly", chart.IncludeHiddenCells ? "0" : "1").ConfigureAwait(false);
        await Value("dispBlanksAs", chart.BlankMode switch
        {
            ChartBlankMode.Span => "span",
            ChartBlankMode.Zero => "zero",
            _ => "gap"
        }).ConfigureAwait(false);
        await End().ConfigureAwait(false);
        if (chart.WhiteChartSpaceWithoutOutline)
        {
            await Start("spPr").ConfigureAwait(false);
            // A present shape-properties group with no fill imports as transparent in Calc.
            await DrawingShapeWriter.WriteSolidAsync(writer, "FFFFFF", 100000).ConfigureAwait(false);
            await StrokeAsync(new(null, 0, null, false), "000000").ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        await End().ConfigureAwait(false);

        async Task WritePlotAsync(SpreadsheetChartKind kind, int first, int end, bool secondary)
        {
            var line = kind == SpreadsheetChartKind.Line;
            var bars = kind == SpreadsheetChartKind.Bar;
            var radar = kind is SpreadsheetChartKind.Radar or SpreadsheetChartKind.FilledRadar;
            var stock = kind == SpreadsheetChartKind.Stock;
            var grouping = kind == chart.Kind ? chart.Grouping : ChartGrouping.Standard;
            await Start(kind switch
            {
                SpreadsheetChartKind.Line => "lineChart",
                SpreadsheetChartKind.Area => "areaChart",
                SpreadsheetChartKind.Scatter => "scatterChart",
                SpreadsheetChartKind.Bubble => "bubbleChart",
                SpreadsheetChartKind.Stock => "stockChart",
                SpreadsheetChartKind.Radar or SpreadsheetChartKind.FilledRadar => "radarChart",
                SpreadsheetChartKind.Pie => "pieChart",
                SpreadsheetChartKind.Doughnut => "doughnutChart",
                _ => "barChart"
            }).ConfigureAwait(false);
            if (scatter)
            {
                // Series settings control line and marker visibility independently of the scatter mode.
                await Value("scatterStyle", chart.Smooth ? "smoothMarker" : "lineMarker").ConfigureAwait(false);
            }
            else if (radar)
            {
                // Per-series symbols retain independent marker visibility in the marker plot.
                await Value("radarStyle", kind == SpreadsheetChartKind.FilledRadar ? "filled" : "marker").ConfigureAwait(false);
            }
            else if (circular)
            {
                await Value("varyColors", "1").ConfigureAwait(false);
            }
            else if (!bubble && !stock)
            {
                if (bars) { await Value("barDir", horizontal ? "bar" : "col").ConfigureAwait(false); }
                await Value("grouping", grouping switch
                {
                    ChartGrouping.Stacked => "stacked",
                    ChartGrouping.PercentStacked => "percentStacked",
                    _ => bars ? "clustered" : "standard"
                }).ConfigureAwait(false);
            }
            var showsMarkers = false;
            for (var i = first; i < end; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                // ODF stores Open, Low, High, Close. The native stock plot puts High before Low.
                var source = stock && i - first is 1 or 2 ? first + 3 - (i - first) : reverseRings ? chart.Series.Count - 1 - i : i;
                var series = chart.Series[source];
                await Start("ser").ConfigureAwait(false);
                var index = Number(i);
                await Value("idx", index).ConfigureAwait(false);
                await Value("order", index).ConfigureAwait(false);
                var localSeriesIndex = bubble ? 3 * i + 4 : scatter ? 2 * i + 3 : source + 2;
                if (localData is not null)
                {
                    await Start("tx").ConfigureAwait(false);
                    await LiteralAsync(localData.SeriesCell(1, localSeriesIndex)).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
                else if (series.Label is { } label) { await ReferenceAsync("tx", "strRef", Formula(label)).ConfigureAwait(false); }
                if (circular) { await CircularSeriesAsync(series).ConfigureAwait(false); }
                else if (!stock) { await SeriesPaintAsync(series, kind).ConfigureAwait(false); }
                // Calc's XLSX reader consults the series flag when deciding whether to draw negative sizes.
                if (bubble) { await Value("invertIfNegative", "0").ConfigureAwait(false); }
                // Use the same ODF series paint for either sign.
                if (bars) { await Value("invertIfNegative", "0").ConfigureAwait(false); }
                if (line || scatter || kind == SpreadsheetChartKind.Radar)
                {
                    showsMarkers |= series.Marker.Symbol is not null;
                    await MarkerAsync(series.Marker).ConfigureAwait(false);
                    foreach (var run in series.Points ?? [])
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        if (run.Marker is not { } pointMarker) { continue; }
                        showsMarkers |= pointMarker.Symbol is not null;
                        for (var point = run.Start; point < run.Start + run.Count; point++)
                        {
                            context.CancellationToken.ThrowIfCancellationRequested();
                            await Start("dPt").ConfigureAwait(false);
                            await Value("idx", Number(point)).ConfigureAwait(false);
                            await MarkerAsync(pointMarker).ConfigureAwait(false);
                            // Calc reads independent point paint from dPt when importing a marker override.
                            if (pointMarker.Symbol is not null && !run.MarkerInheritsSeriesPaint)
                            { await MarkerPaintAsync(pointMarker).ConfigureAwait(false); }
                            await End().ConfigureAwait(false);
                        }
                    }
                }
                await DataLabelsAsync(series, bubble).ConfigureAwait(false);
                foreach (var trendline in series.Trendlines ?? [])
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    await TrendlineAsync(trendline).ConfigureAwait(false);
                }
                if (series.YErrorBar is { } yErrors) { await ErrorBarsAsync(yErrors, "y").ConfigureAwait(false); }
                if (series.XErrorBar is { } xErrors) { await ErrorBarsAsync(xErrors, "x").ConfigureAwait(false); }
                if ((scatter || bubble) && localData is not null)
                {
                    var yIndex = bubble ? localSeriesIndex - 1 : localSeriesIndex;
                    await LiteralsAsync("xVal", localData, yIndex - 1, true).ConfigureAwait(false);
                    await LiteralsAsync("yVal", localData, yIndex, true).ConfigureAwait(false);
                    if (bubble) { await LiteralsAsync("bubbleSize", localData, localSeriesIndex, true).ConfigureAwait(false); }
                }
                else if (series.XCoordinates is { } xCoordinates)
                {
                    await ReferenceAsync("xVal", "numRef", Formula(xCoordinates)).ConfigureAwait(false);
                    await ReferenceAsync("yVal", "numRef", Formula(series.Values)).ConfigureAwait(false);
                    if (series.BubbleSizes is { } sizes)
                    { await ReferenceAsync("bubbleSize", "numRef", Formula(sizes)).ConfigureAwait(false); }
                }
                else if (localData is not null)
                {
                    await LiteralsAsync("cat", localData, 1, false).ConfigureAwait(false);
                    await LiteralsAsync("val", localData, localSeriesIndex, true).ConfigureAwait(false);
                }
                else
                {
                    if (categories is not null)
                    {
                        await ReferenceAsync("cat", hierarchicalCategories ? "multiLvlStrRef" : chart.XAxis.IsDate ? "numRef" : "strRef",
                            categories).ConfigureAwait(false);
                    }
                    await ReferenceAsync("val", "numRef", Formula(series.Values)).ConfigureAwait(false);
                }
                if (line || scatter) { await Value("smooth", chart.Smooth ? "1" : "0").ConfigureAwait(false); }
                await End().ConfigureAwait(false);
            }
            if (line)
            {
                await Value("marker", showsMarkers ? "1" : "0").ConfigureAwait(false);
                await Value("smooth", chart.Smooth ? "1" : "0").ConfigureAwait(false);
            }
            if (circular)
            {
                await Value("firstSliceAng", Number(chart.FirstSliceAngle)).ConfigureAwait(false);
                if (chart.HoleSize is { } hole) { await Value("holeSize", Number(hole)).ConfigureAwait(false); }
            }
            else
            {
                if (bars)
                {
                    await Value("gapWidth", Number(chart.Bar.GapWidth ?? 100)).ConfigureAwait(false);
                    var overlap = chart.Bar.Overlap ?? (grouping == ChartGrouping.Standard ? (int?)null : 100);
                    if (overlap.HasValue) { await Value("overlap", Number(overlap.Value)).ConfigureAwait(false); }
                }
                if (bubble)
                {
                    await Value("showNegBubbles", "0").ConfigureAwait(false);
                    await Value("sizeRepresents", "area").ConfigureAwait(false);
                }
                if (stock && chart.StockPaint is { } paint)
                {
                    await StockGlyphAsync("hiLowLines", new(paint.Wick.Color, null, null), paint.Wick).ConfigureAwait(false);
                    await Start("upDownBars").ConfigureAwait(false);
                    await Value("gapWidth", "150").ConfigureAwait(false);
                    await StockGlyphAsync("upBars", paint.Gain.Fill, paint.Gain.Outline).ConfigureAwait(false);
                    await StockGlyphAsync("downBars", paint.Loss.Fill, paint.Loss.Outline).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
                await Value("axId", secondary ? "3" : "1").ConfigureAwait(false);
                await Value("axId", secondary ? "4" : "2").ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
        }

        Task Start(string name) => writer.WriteStartElementAsync("c", name, C);
        Task End() => writer.WriteEndElementAsync();
        async Task Value(string name, string text)
        {
            await Start(name).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "val", null, text).ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        async Task StockGlyphAsync(string element, ChartFill fill, ChartStroke outline)
        {
            await Start(element).ConfigureAwait(false);
            await Start("spPr").ConfigureAwait(false);
            await FillAsync(fill, null).ConfigureAwait(false);
            await StrokeAsync(outline, "000000").ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        async Task LiteralAsync(ChartLocalCell cell)
        {
            await Start("v").ConfigureAwait(false);
            await XlsxWriter.WriteTextAsync(writer, cell.Text
                ?? throw new InvalidOperationException("A bound chart-local cell has no value.")).ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        async Task LiteralsAsync(string field, ChartLocalData data, int seriesIndex, bool numeric)
        {
            await Start(field).ConfigureAwait(false);
            await Start(numeric ? "numLit" : "strLit").ConfigureAwait(false);
            if (numeric)
            {
                await Start("formatCode").ConfigureAwait(false);
                await writer.WriteStringAsync("General").ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            var lastPoint = data.PointCount + 1;
            await Value("ptCount", Number(lastPoint - 1)).ConfigureAwait(false);
            for (var point = 2; point <= lastPoint; point++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var cell = data.SeriesCell(point, seriesIndex);
                if (numeric && cell.Text is null) { continue; }
                await Start("pt").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "idx", null, Number(point - 2)).ConfigureAwait(false);
                await LiteralAsync(cell).ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        async Task ReferenceAsync(string field, string type, string formula)
        {
            await Start(field).ConfigureAwait(false);
            await Start(type).ConfigureAwait(false);
            await writer.WriteElementStringAsync("c", "f", C, formula).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        async Task TitleAsync(ChartTitle title)
        {
            await Start("title").ConfigureAwait(false);
            await Start("tx").ConfigureAwait(false);
            if (title.Source is { } source)
            {
                await Start("strRef").ConfigureAwait(false);
                await writer.WriteElementStringAsync("c", "f", C, Formula(source)).ConfigureAwait(false);
                if (title.Text is { } cached)
                {
                    await Start("strCache").ConfigureAwait(false);
                    await Value("ptCount", "1").ConfigureAwait(false);
                    await Start("pt").ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "idx", null, "0").ConfigureAwait(false);
                    await Start("v").ConfigureAwait(false);
                    await XlsxWriter.WriteTextAsync(writer, cached).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
                await End().ConfigureAwait(false);
            }
            else
            {
                await RichChartTextAsync(title.Text ?? "").ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        async Task RichChartTextAsync(string text)
        {
            await Start("rich").ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "bodyPr", A).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "p", A).ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "r", A).ConfigureAwait(false);
            await writer.WriteElementStringAsync("a", "t", A, text).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        async Task TrendlineAsync(ChartTrendline trendline)
        {
            await Start("trendline").ConfigureAwait(false);
            if (trendline.Name is { } name)
            {
                await Start("name").ConfigureAwait(false);
                await writer.WriteStringAsync(name).ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            if (trendline.Stroke != default)
            {
                await Start("spPr").ConfigureAwait(false);
                await StrokeAsync(trendline.Stroke, "000000").ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            var kind = trendline.Kind switch
            {
                ChartTrendlineKind.Linear => "linear",
                ChartTrendlineKind.Polynomial => "poly",
                ChartTrendlineKind.Logarithmic => "log",
                ChartTrendlineKind.Exponential => "exp",
                ChartTrendlineKind.Power => "power",
                ChartTrendlineKind.MovingAverage => "movingAvg",
                _ => throw new InvalidOperationException("A trendline must have an active type.")
            };
            await Value("trendlineType", kind).ConfigureAwait(false);
            if (trendline.Order is { } order) { await Value("order", Number(order)).ConfigureAwait(false); }
            if (trendline.Period is { } period) { await Value("period", Number(period)).ConfigureAwait(false); }
            if (trendline.Forward is { } forward) { await Value("forward", forward.ToString("R", CultureInfo.InvariantCulture)).ConfigureAwait(false); }
            if (trendline.Backward is { } backward) { await Value("backward", backward.ToString("R", CultureInfo.InvariantCulture)).ConfigureAwait(false); }
            if (trendline.Intercept is { } intercept) { await Value("intercept", intercept.ToString("R", CultureInfo.InvariantCulture)).ConfigureAwait(false); }
            // Calc can default omitted switches to on when importing XLSX.
            await Value("dispRSqr", trendline.ShowRSquared ? "1" : "0").ConfigureAwait(false);
            await Value("dispEq", trendline.ShowEquation ? "1" : "0").ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        async Task ErrorBarsAsync(ChartErrorBar errors, string axis)
        {
            var kind = errors.Kind switch
            {
                ChartErrorKind.Range => "cust",
                ChartErrorKind.Fixed => "fixedVal",
                ChartErrorKind.Percentage => "percentage",
                ChartErrorKind.StandardDeviation => "stdDev",
                ChartErrorKind.StandardError => "stdErr",
                _ => throw new InvalidOperationException("An error bar must have a supported value type.")
            };
            await Start("errBars").ConfigureAwait(false);
            await Value("errDir", axis).ConfigureAwait(false);
            await Value("errBarType", errors.Positive ? errors.Negative ? "both" : "plus" : "minus").ConfigureAwait(false);
            await Value("errValType", kind).ConfigureAwait(false);
            await Value("noEndCap", "0").ConfigureAwait(false);
            if (errors.Plus is { } plus) { await ReferenceAsync("plus", "numRef", Formula(plus)).ConfigureAwait(false); }
            if (errors.Minus is { } minus) { await ReferenceAsync("minus", "numRef", Formula(minus)).ConfigureAwait(false); }
            if (errors.Value is { } magnitude)
            { await Value("val", magnitude.ToString("R", CultureInfo.InvariantCulture)).ConfigureAwait(false); }
            if (errors.Stroke != default)
            {
                await Start("spPr").ConfigureAwait(false);
                await StrokeAsync(errors.Stroke, "000000").ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
        }

        async Task SeriesPaintAsync(ChartSeries series, SpreadsheetChartKind kind)
        {
            var area = kind is SpreadsheetChartKind.Area or SpreadsheetChartKind.FilledRadar or SpreadsheetChartKind.Bubble;
            var bars = kind == SpreadsheetChartKind.Bar;
            if (area && series.Fill == default && series.Stroke == default) { return; }
            await Start("spPr").ConfigureAwait(false);
            if (bars || area || circular)
            {
                if (bars || series.Fill != default) { await FillAsync(series.Fill, DefaultSeriesColor).ConfigureAwait(false); }
                if (!area || series.Stroke != default) { await StrokeAsync(series.Stroke, "000000").ConfigureAwait(false); }
            }
            else { await StrokeAsync(series.Stroke, DefaultSeriesColor).ConfigureAwait(false); }
            await End().ConfigureAwait(false);
        }

        async Task MarkerAsync(ChartMarker marker)
        {
            await Start("marker").ConfigureAwait(false);
            await Value("symbol", marker.Symbol ?? "none").ConfigureAwait(false);
            if (marker.Symbol is not null)
            {
                await Value("size", Number(marker.Size)).ConfigureAwait(false);
                await MarkerPaintAsync(marker).ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
        }

        async Task MarkerPaintAsync(ChartMarker marker)
        {
            await Start("spPr").ConfigureAwait(false);
            await DrawingShapeWriter.WriteSolidAsync(writer, marker.Color ?? DefaultSeriesColor, 100000).ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        async Task FillAsync(ChartFill fill, string? defaultColor)
        {
            if (fill.Visible == false) { await NoFillAsync().ConfigureAwait(false); }
            else if ((fill.Color ?? defaultColor) is { } color)
            { await DrawingShapeWriter.WriteSolidAsync(writer, color, fill.Opacity ?? 100000).ConfigureAwait(false); }
        }

        async Task AxisAsync(string kind, string id, string cross, string position, ChartAxis axis)
        {
            await Start(kind).ConfigureAwait(false);
            await Value("axId", id).ConfigureAwait(false);
            await Start("scaling").ConfigureAwait(false);
            if (axis.Scale.Logarithmic) { await Value("logBase", "10").ConfigureAwait(false); }
            await Value("orientation", axis.Reversed ? "maxMin" : "minMax").ConfigureAwait(false);
            if (axis.Scale.Maximum is { } maximum) { await Value("max", XmlConvert.ToString(maximum)).ConfigureAwait(false); }
            if (axis.Scale.Minimum is { } minimum) { await Value("min", XmlConvert.ToString(minimum)).ConfigureAwait(false); }
            await End().ConfigureAwait(false);
            await Value("delete", axis.Hidden ? "1" : "0").ConfigureAwait(false);
            await Value("axPos", position).ConfigureAwait(false);
            if (axis.Gridlines.Major is { } majorGrid) { await GridlineAsync("majorGridlines", majorGrid).ConfigureAwait(false); }
            if (axis.Gridlines.Minor is { } minorGrid) { await GridlineAsync("minorGridlines", minorGrid).ConfigureAwait(false); }
            if (axis.Title is { } title) { await TitleAsync(title).ConfigureAwait(false); }
            if (axis.NumberFormat is { } numberFormat)
            {
                await NumberFormatAsync(numberFormat, axis.NumberFormatSourceLinked).ConfigureAwait(false);
            }
            await TickMarkAsync("majorTickMark", axis.Ticks.Major).ConfigureAwait(false);
            await TickMarkAsync("minorTickMark", axis.Ticks.Minor).ConfigureAwait(false);
            // Excel and Calc interpret low and high on the perpendicular scale, including reversed scales.
            await Value("tickLblPos", axis.LabelPosition switch
            {
                ChartLabelPosition.Hidden => "none",
                ChartLabelPosition.OutsideStart => "low",
                ChartLabelPosition.OutsideEnd => "high",
                _ => "nextTo"
            }).ConfigureAwait(false);
            if (axis.LabelText != default)
            {
                await Start("txPr").ConfigureAwait(false);
                await writer.WriteStartElementAsync("a", "bodyPr", A).ConfigureAwait(false);
                if (axis.LabelText.Rotation is { } rotation)
                { await writer.WriteAttributeStringAsync(null, "rot", null, Number(rotation)).ConfigureAwait(false); }
                if (axis.LabelText.Stacked is { } stacked)
                { await writer.WriteAttributeStringAsync(null, "vert", null, stacked ? "wordArtVert" : "horz").ConfigureAwait(false); }
                await End().ConfigureAwait(false);
                await writer.WriteStartElementAsync("a", "p", A).ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            await Value("crossAx", cross).ConfigureAwait(false);
            // Excel and Calc apply this setting to the line of the axis that owns it.
            if (axis.Crossing.Kind == ChartCrossingKind.Value)
            { await Value("crossesAt", XmlConvert.ToString(axis.Crossing.Value)).ConfigureAwait(false); }
            else
            {
                await Value("crosses", axis.Crossing.Kind switch
                {
                    ChartCrossingKind.Minimum => "min",
                    ChartCrossingKind.Maximum => "max",
                    _ => "autoZero"
                }).ConfigureAwait(false);
            }
            if (!numericX && kind == "valAx") { await Value("crossBetween", line || area || radar ? "midCat" : "between").ConfigureAwait(false); }
            if (axis.IsDate)
            {
                await Value("auto", "1").ConfigureAwait(false);
                await Value("lblOffset", "100").ConfigureAwait(false);
                if (axis.DateIntervals is { } intervals)
                {
                    if (intervals.BaseUnit is { } baseUnit)
                    { await Value("baseTimeUnit", DateTimeUnit(baseUnit)).ConfigureAwait(false); }
                    if (intervals.Major is { } major)
                    {
                        await Value("majorUnit", Number(major.Count)).ConfigureAwait(false);
                        await Value("majorTimeUnit", DateTimeUnit(major.Unit)).ConfigureAwait(false);
                    }
                    if (intervals.Minor is { } minor)
                    {
                        await Value("minorUnit", Number(minor.Count)).ConfigureAwait(false);
                        await Value("minorTimeUnit", DateTimeUnit(minor.Unit)).ConfigureAwait(false);
                    }
                }
            }
            else
            {
                if (axis.Ticks.MajorUnit is { } major) { await Value("majorUnit", XmlConvert.ToString(major)).ConfigureAwait(false); }
                if (axis.Ticks.MinorUnit is { } minor) { await Value("minorUnit", XmlConvert.ToString(minor)).ConfigureAwait(false); }
            }
            // Excel otherwise saves a hierarchical reference with its labels flattened.
            if (kind == "catAx" && hierarchicalCategories) { await Value("noMultiLvlLbl", "0").ConfigureAwait(false); }
            await End().ConfigureAwait(false);
        }

        static string DateTimeUnit(ChartDateIntervalUnit unit) => unit switch
        {
            ChartDateIntervalUnit.Days => "days",
            ChartDateIntervalUnit.Months => "months",
            ChartDateIntervalUnit.Years => "years",
            _ => throw new ArgumentOutOfRangeException(nameof(unit))
        };

        async Task CircularSeriesAsync(ChartSeries series)
        {
            var hasSeriesPaint = series.Fill != default || series.Stroke != default;
            if (hasSeriesPaint) { await SeriesPaintAsync(series, chart.Kind).ConfigureAwait(false); }
            if (series.SliceOffset is { } offset) { await Value("explosion", Number(offset)).ConfigureAwait(false); }

            // A hidden series fill otherwise opens as automatic point colors in Calc.
            var needsPointFills = series.Fill.Visible == false;
            var next = 0;
            foreach (var run in series.Points ?? [])
            {
                if (needsPointFills) { await PointRunAsync(new(next, run.Start - next, default, default, null)).ConfigureAwait(false); }
                await PointRunAsync(run).ConfigureAwait(false);
                next = run.Start + run.Count;
            }
            if (needsPointFills) { await PointRunAsync(new(next, series.Values.Count - next, default, default, null)).ConfigureAwait(false); }

            async Task PointRunAsync(ChartPointRun run)
            {
                if (!needsPointFills && run.Fill == default && run.Stroke == default && run.SliceOffset is null) { return; }
                // An offset-only point can pick up the series RGB in place of its automatic category color.
                var hasPaint = hasSeriesPaint || run.Fill != default || run.Stroke != default;
                var fill = run.Fill with
                {
                    Visible = run.Fill.Visible ?? series.Fill.Visible,
                    Opacity = run.Fill.Opacity ?? series.Fill.Opacity
                };
                var stroke = new ChartStroke(run.Stroke.Color ?? series.Stroke.Color, run.Stroke.Width ?? series.Stroke.Width,
                    run.Stroke.Opacity ?? series.Stroke.Opacity, run.Stroke.Visible ?? series.Stroke.Visible);
                for (var index = run.Start; index < run.Start + run.Count; index++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    await Start("dPt").ConfigureAwait(false);
                    await Value("idx", Number(index)).ConfigureAwait(false);
                    if (run.SliceOffset is { } pointOffset) { await Value("explosion", Number(pointOffset)).ConfigureAwait(false); }
                    if (hasPaint)
                    {
                        await Start("spPr").ConfigureAwait(false);
                        await PointFillAsync(fill, index, series.Values.Count).ConfigureAwait(false);
                        await StrokeAsync(stroke, "000000").ConfigureAwait(false);
                        await End().ConfigureAwait(false);
                    }
                    await End().ConfigureAwait(false);
                }
            }
        }

        async Task DataLabelsAsync(ChartSeries series, bool bubble)
        {
            var seriesLabel = series.DataLabel;
            if (!seriesLabel.HasCaptionSettings
                && (series.Points is null || !series.Points.Any(point => point.DataLabel.HasCaptionSettings))) { return; }
            await Start("dLbls").ConfigureAwait(false);
            // Native custom text belongs to an individual point label, including series-wide ODF defaults.
            var hasDefaultText = seriesLabel.Text is not null;
            var inheritsNumberFormat = seriesLabel.NumberFormat is not null;
            var next = 0;
            foreach (var run in series.Points ?? [])
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (hasDefaultText) { await PointLabelsAsync(next, run.Start, seriesLabel).ConfigureAwait(false); }
                var label = run.DataLabel.Inherit(seriesLabel);
                next = run.Start + run.Count;
                if (hasDefaultText || label != seriesLabel)
                { await PointLabelsAsync(run.Start, next, label).ConfigureAwait(false); }
            }
            if (hasDefaultText) { await PointLabelsAsync(next, series.Values.Count, seriesLabel).ConfigureAwait(false); }
            await LabelPropertiesAsync(seriesLabel, false).ConfigureAwait(false);
            await End().ConfigureAwait(false);

            async Task PointLabelsAsync(int start, int end, ChartDataLabel label)
            {
                for (var index = start; index < end; index++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    await Start("dLbl").ConfigureAwait(false);
                    await Value("idx", Number(index)).ConfigureAwait(false);
                    if (label.ManualOffset is { } offset)
                    {
                        await Start("layout").ConfigureAwait(false);
                        await Start("manualLayout").ConfigureAwait(false);
                        await Value("xMode", "factor").ConfigureAwait(false);
                        await Value("yMode", "factor").ConfigureAwait(false);
                        await Value("x", XmlConvert.ToString(offset.X)).ConfigureAwait(false);
                        await Value("y", XmlConvert.ToString(offset.Y)).ConfigureAwait(false);
                        await End().ConfigureAwait(false);
                        await End().ConfigureAwait(false);
                    }
                    if (label.Text is { } text)
                    {
                        await Start("tx").ConfigureAwait(false);
                        await RichChartTextAsync(text).ConfigureAwait(false);
                        await End().ConfigureAwait(false);
                    }
                    await LabelPropertiesAsync(label, inheritsNumberFormat).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
            }

            async Task LabelPropertiesAsync(ChartDataLabel label, bool inheritsNumberFormat)
            {
                if (label.NumberFormat is { } format)
                {
                    await NumberFormatAsync(format, label.Formats.SourceLinked != false).ConfigureAwait(false);
                }
                else if (inheritsNumberFormat && label.Numbers != ChartLabelFields.None)
                {
                    // An absent point format inherits the series picture, even when the caption changes numeric kind.
                    await NumberFormatAsync(label.Numbers == ChartLabelFields.Percent ? "0%" : "General", true).ConfigureAwait(false);
                }
                if (label.Position is { } position) { await Value("dLblPos", position).ConfigureAwait(false); }
                var fields = label.DisplayFields;
                await Value("showLegendKey", Enabled(ChartLabelFields.LegendKey)).ConfigureAwait(false);
                await Value("showVal", Enabled(ChartLabelFields.Value)).ConfigureAwait(false);
                await Value("showCatName", Enabled(ChartLabelFields.Category)).ConfigureAwait(false);
                await Value("showSerName", Enabled(ChartLabelFields.Series)).ConfigureAwait(false);
                await Value("showPercent", Enabled(ChartLabelFields.Percent)).ConfigureAwait(false);
                // Excel enables size captions on a bubble label when the flag is absent.
                if (bubble) { await Value("showBubbleSize", "0").ConfigureAwait(false); }
                await Start("separator").ConfigureAwait(false);
                await writer.WriteStringAsync(label.Separator ?? " ").ConfigureAwait(false);
                await End().ConfigureAwait(false);

                string Enabled(ChartLabelFields field) => fields.HasFlag(field) ? "1" : "0";
            }
        }

        async Task NumberFormatAsync(string code, bool sourceLinked)
        {
            await Start("numFmt").ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "formatCode", null, code).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "sourceLinked", null, sourceLinked ? "1" : "0").ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        async Task PointFillAsync(ChartFill fill, int index, int count)
        {
            if (fill.Visible == false || fill.Color is not null)
            {
                await FillAsync(fill, null).ConfigureAwait(false);
                return;
            }
            // A point shape uses the series fill unless its category's theme color is explicit.
            // Repeated accent cycles use the lightness variation of the default chart style.
            const int accents = 6;
            var cycles = (count - 1) / accents + 1;
            var cycle = index / accents;
            var adjustment = (int)Math.Round(70000.0 * (2 * cycle + 1 - cycles) / (cycles + 1));
            await writer.WriteStartElementAsync("a", "solidFill", A).ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "schemeClr", A).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "val", null, "accent" + Number(index % accents + 1)).ConfigureAwait(false);
            if (adjustment != 0) { await Transform(adjustment < 0 ? "shade" : "tint", 100000 - Math.Abs(adjustment)).ConfigureAwait(false); }
            if (fill.Opacity is { } opacity && opacity != 100000) { await Transform("alpha", opacity).ConfigureAwait(false); }
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);

            async Task Transform(string name, int value)
            {
                await writer.WriteStartElementAsync("a", name, A).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "val", null, Number(value)).ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
        }

        async Task GridlineAsync(string name, ChartStroke stroke)
        {
            await Start(name).ConfigureAwait(false);
            if (stroke != default)
            {
                await Start("spPr").ConfigureAwait(false);
                await StrokeAsync(stroke, "000000").ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            await End().ConfigureAwait(false);
        }

        async Task StrokeAsync(ChartStroke stroke, string defaultColor)
        {
            await writer.WriteStartElementAsync("a", "ln", A).ConfigureAwait(false);
            // An omitted native width can import as a one-point line instead of the source hairline.
            await writer.WriteAttributeStringAsync(null, "w", null, Number(stroke.Width ?? 0)).ConfigureAwait(false);
            if (stroke.Dash.Cap != ChartDashCap.Default)
            { await writer.WriteAttributeStringAsync(null, "cap", null, stroke.Dash.Cap == ChartDashCap.Round ? "rnd" : "sq").ConfigureAwait(false); }
            if (stroke.Visible == false) { await NoFillAsync().ConfigureAwait(false); }
            else
            {
                await DrawingShapeWriter.WriteSolidAsync(writer, stroke.Color ?? defaultColor, stroke.Opacity ?? 100000).ConfigureAwait(false);
                if (stroke.Dash != default)
                {
                    await writer.WriteStartElementAsync("a", "custDash", A).ConfigureAwait(false);
                    await DashSegmentsAsync(stroke.Dash.FirstLength, stroke.Dash.FirstCount).ConfigureAwait(false);
                    await DashSegmentsAsync(stroke.Dash.SecondLength, stroke.Dash.SecondCount).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
                else if (stroke != default)
                {
                    await writer.WriteStartElementAsync("a", "prstDash", A).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "val", null, "solid").ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
            }
            await End().ConfigureAwait(false);

            async Task DashSegmentsAsync(int length, int count)
            {
                for (var index = 0; index < count; index++)
                {
                    await writer.WriteStartElementAsync("a", "ds", A).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "d", null, Number(length)).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "sp", null, Number(stroke.Dash.Space)).ConfigureAwait(false);
                    await End().ConfigureAwait(false);
                }
            }
        }

        async Task NoFillAsync()
        {
            await writer.WriteStartElementAsync("a", "noFill", A).ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }

        Task TickMarkAsync(string name, ChartTickMark mark) => Value(name, mark switch
        {
            ChartTickMark.Inside => "in",
            ChartTickMark.Outside => "out",
            ChartTickMark.Cross => "cross",
            _ => "none"
        });
    }

    private static string Formula(ChartRange range)
    {
        var formula = "'" + range.Sheet.Replace("'", "''", StringComparison.Ordinal) + "'!" + Address(range.First);
        return range.Count == 1 ? formula : formula + ":" + Address(range.Last);

        static string Address(OdfCellReference cell) => "$" + XlsxWriter.ColumnName(cell.Column) + "$" + Number(cell.Row);
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}

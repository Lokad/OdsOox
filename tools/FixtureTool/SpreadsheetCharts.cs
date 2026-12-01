using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal static class SpreadsheetCharts
{
    public static IReadOnlyList<string> Check(ZipArchive zip, JsonElement intent, bool bindings)
    {
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace x = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var errors = new List<string>();
        var sheet = NativeWorksheet.Bind(zip, intent.GetProperty("sheet").GetString() ?? "", errors);
        if (sheet is null) { return errors; }
        var expected = intent.GetProperty(bindings ? "chartBindings" : "chartLayout").EnumerateArray().ToArray();
        var link = sheet.Value.Sheet.Root?.Elements(s + "drawing").SingleOrDefault();
        var id = (string?)link?.Attribute(r + "id");
        if (id is null) { errors.Add("The worksheet drawing binding is missing."); return errors; }
        var drawingPart = DocumentPackage.RelatedPart(zip, sheet.Value.Part, "drawing", id, errors, true);
        if (drawingPart is null) { return errors; }
        var drawing = Part(drawingPart);
        var frames = drawing.Descendants(x + "graphicFrame").ToArray();
        if (frames.Length != expected.Length) { errors.Add("The chart count differs."); return errors; }
        if (!bindings && expected.Any(spec => spec.TryGetProperty("kind", out var kind) && kind.GetString() is "pie" or "doughnut"))
        {
            DocumentPackage.RelatedPart(zip, sheet.Value.Main, "theme", errors, true);
        }
        for (var i = 0; i < frames.Length; i++)
        {
            var frame = frames[i];
            var spec = expected[i];
            var identity = frame.Element(x + "nvGraphicFramePr")?.Element(x + "cNvPr");
            var graphic = frame.Element(a + "graphic")?.Element(a + "graphicData");
            if ((string?)graphic?.Attribute("uri") != c.NamespaceName || (string?)graphic?.Element(c + "chart")?.Attribute(r + "id") is not { } chartId)
            { errors.Add("The live graphic frame has no chart binding."); continue; }
            var chartPart = DocumentPackage.RelatedPart(zip, drawingPart, "chart", chartId, errors, true);
            if (chartPart is null) { continue; }
            var chart = Part(chartPart).Root?.Element(c + "chart");
            var plot = chart?.Element(c + "plotArea");
            var plots = plot?.Elements().Where(element => element.Name.Namespace == c
                && element.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal)).ToArray() ?? [];
            if (plots.Length == 0) { errors.Add("The linked chart has no plot."); continue; }
            var nativePlot = plots[0];
            var plotSeries = plots.SelectMany(group => group.Elements(c + "ser")).ToArray();
            if (bindings)
            {
                var want = spec.GetProperty("series").EnumerateArray().ToArray();
                Require(plotSeries.Length == want.Length, "The chart series count differs.");
                for (var index = 0; index < Math.Min(plotSeries.Length, want.Length); index++)
                {
                    var item = plotSeries[index];
                    var expectedSeries = want[index];
                    Require((int?)item.Element(c + "idx")?.Attribute("val") == index && (int?)item.Element(c + "order")?.Attribute("val") == index,
                        "The chart series order or identity differs.");
                    Binding("tx", "strRef", "label");
                    if (expectedSeries.TryGetProperty("x", out _))
                    {
                        Binding("xVal", "numRef", "x");
                        Binding("yVal", "numRef", "values");
                        Require(item.Element(c + "cat") is null && item.Element(c + "val") is null, "Numeric chart bindings must use X and Y coordinates.");
                    }
                    else
                    {
                        var hierarchy = expectedSeries.TryGetProperty("hierarchicalCategories", out var hierarchyIntent)
                            && hierarchyIntent.GetBoolean();
                        Binding("cat", hierarchy ? "multiLvlStrRef" : "strRef", "categories");
                        Binding("val", "numRef", "values");
                    }
                    if (expectedSeries.TryGetProperty("sizes", out _)) { Binding("bubbleSize", "numRef", "sizes"); }
                    else { Require(item.Element(c + "bubbleSize") is null, "An unexpected live chart sizes reference is present."); }
                    Require(ErrorRangesMatch(item, expectedSeries), "The live chart error ranges differ.");
                    void Binding(string element, string reference, string property)
                    {
                        var field = item.Element(c + element);
                        var expectedFormula = expectedSeries.GetProperty(property).GetString();
                        Require(expectedFormula is null ? field is null : field?.Element(c + reference)?.Element(c + "f")?.Value == expectedFormula,
                            "The live chart " + property + " reference differs.");
                    }
                }
            }
            else
            {
                Require((string?)identity?.Attribute("name") == spec.GetProperty("name").GetString(), "The chart drawing name differs.");
                Require((string?)identity?.Attribute("title") == spec.GetProperty("altTitle").GetString(), "The chart drawing title differs.");
                Require((string?)identity?.Attribute("descr") == spec.GetProperty("description").GetString(), "The chart drawing description differs.");
                Require(frame.Parent?.Name == x + (spec.GetProperty("anchor").GetString() ?? ""), "The chart anchor kind differs.");
                Pair(frame.Parent?.Element(x + "pos"), "x", "y", "position");
                Pair(frame.Parent?.Element(x + "ext"), "cx", "cy", "size");
                var title = chart?.Element(c + "title");
                Require(TitleMatches(title, "title"), "The chart title differs.");
                Require((string?)chart?.Element(c + "legend")?.Element(c + "legendPos")?.Attribute("val") == spec.GetProperty("legend").GetString(), "The chart legend differs.");
                var kind = spec.TryGetProperty("kind", out var chartKind) ? chartKind.GetString() : "column";
                var combo = kind == "column-line";
                var radar = kind == "radar";
                var numericX = kind is "scatter" or "bubble";
                var primaryLines = combo ? spec.GetProperty("lineSeriesCount").GetInt32() : 0;
                var secondaryLines = spec.TryGetProperty("secondaryLineSeriesCount", out var lineCount) ? lineCount.GetInt32() : 0;
                if (plots.Length != 1 + (primaryLines > 0 ? 1 : 0) + (secondaryLines > 0 ? 1 : 0))
                { errors.Add("The linked chart plot count differs."); continue; }
                var verticalAxis = numericX
                    ? plot?.Elements(c + "valAx").FirstOrDefault(axis => Value(axis, "axPos") == "l")
                    : plot?.Element(c + "valAx");
                var grouping = spec.TryGetProperty("grouping", out var expectedGrouping) ? expectedGrouping.GetString() : null;
                var checkHierarchy = spec.TryGetProperty("xHierarchicalLabels", out var hierarchyIntent);
                var firstAxis = numericX
                    ? plot?.Elements(c + "valAx").FirstOrDefault(axis => Value(axis, "axPos") == "b")
                    : checkHierarchy ? BoundCategoryAxis() : plot?.Element(c + "catAx");
                var layoutMatches = kind switch
                {
                    "bar" or "column" => BarLayoutMatches(kind == "bar"),
                    "column-line" => BarLayoutMatches(false) && CombinationLayoutMatches(),
                    "line" => LineLayoutMatches(nativePlot, grouping ?? "standard") && Value(verticalAxis, "crossBetween") == "midCat",
                    "area" => nativePlot.Name == c + "areaChart" && Value(nativePlot, "grouping") == grouping
                        && Value(plot?.Element(c + "catAx"), "axPos") == "b" && Value(verticalAxis, "axPos") == "l"
                        && Value(verticalAxis, "crossBetween") == "midCat",
                    "scatter" => nativePlot.Name == c + "scatterChart" && Value(nativePlot, "scatterStyle") == "lineMarker"
                        && NumericAxesMatch() && StraightSeries(nativePlot),
                    "bubble" => nativePlot.Name == c + "bubbleChart" && NumericAxesMatch()
                        && Value(nativePlot, "bubble3D") is null or "0" or "false"
                        && Value(nativePlot, "showNegBubbles") is "0" or "false" && Value(nativePlot, "sizeRepresents") == "area"
                        && plotSeries.All(series => Value(series, "invertIfNegative") is "0" or "false"),
                    "radar" => RadarLayoutMatches(),
                    "pie" => CircularLayoutMatches("pieChart"),
                    "doughnut" => CircularLayoutMatches("doughnutChart") && Value(nativePlot, "holeSize") == spec.GetProperty("holeSize").GetString(),
                    _ => false
                };
                Require(GridMatches(firstAxis, "majorGridlines", "xGrid")
                    && GridMatches(firstAxis, "minorGridlines", "xMinorGrid")
                    && GridMatches(verticalAxis, "majorGridlines", "grid") && GridMatches(verticalAxis, "minorGridlines", "yMinorGrid"),
                    "The chart gridlines differ.");
                Require(TitleMatches(firstAxis?.Element(c + "title"), "xTitle"), "The chart X axis title differs.");
                Require(TitleMatches(verticalAxis?.Element(c + "title"), "yTitle"), "The chart Y axis title differs.");
                Require(layoutMatches && LabelVisibilityMatches(firstAxis, "xLabels") && LabelVisibilityMatches(verticalAxis, "yLabels"),
                    "The chart plot layout differs.");
                if (checkHierarchy)
                {
                    var expectedFlag = hierarchyIntent.GetBoolean();
                    Require(firstAxis?.Name == c + "catAx" && (expectedFlag
                        ? Value(firstAxis, "noMultiLvlLbl") is "0" or "false"
                        : Value(firstAxis, "noMultiLvlLbl") is "1" or "true"),
                        "The live chart X axis label hierarchy differs.");
                }
                Require(SeriesPaintMatches(), "The chart series paint differs.");
                if (combo || kind is "line" or "scatter" || radar && spec.GetProperty("radarStyle").GetString() == "marker")
                { Require(MarkersMatch(combo ? plots.Skip(1) : plots), "The chart markers differ."); }
                Require(CircularSeriesMatches(), "The chart slice offsets or point styles differ.");
                Require(DataLabelsMatch(), "The chart data labels differ.");
                Require(TrendlinesMatch(), "The chart trendlines differ.");
                Require(ErrorBarsMatch(), "The chart error bars differ.");
                Require(LabelPositionMatches(firstAxis, "xLabelPosition") && LabelPositionMatches(verticalAxis, "yLabelPosition"),
                    "The chart axis label position differs.");
                Require(LabelTextMatches(firstAxis, "xLabelText") && LabelTextMatches(verticalAxis, "yLabelText"),
                    "The chart axis label orientation differs.");
                Require(TicksMatch(firstAxis, "xTicks") && TicksMatch(verticalAxis, "yTicks"),
                    "The chart axis marks or intervals differ.");
                Require(AxisNumberFormatMatches(firstAxis, "xNumberFormat", null)
                    && AxisNumberFormatMatches(verticalAxis, "yNumberFormat", grouping == "percentStacked" ? "0%" : null),
                    "The chart axis number format differs.");
                Require(DirectionMatches(firstAxis, "xReversed", radar) && DirectionMatches(verticalAxis, "yReversed", false),
                    "The chart axis direction differs.");
                Require(CrossingMatches(firstAxis, "xCrossing") && CrossingMatches(verticalAxis, "yCrossing"),
                    "The chart axis crossing differs.");
                Require(BoundsMatch(firstAxis, "xBounds") && BoundsMatch(verticalAxis, "yBounds"),
                    "The chart axis bounds differ.");
                Require(LogarithmicScaleMatches(firstAxis, "xLogarithmic") && LogarithmicScaleMatches(verticalAxis, "yLogarithmic"),
                    "The chart logarithmic scale differs.");
                var manual = plot?.Element(c + "layout")?.Element(c + "manualLayout");
                Require(spec.TryGetProperty("plotLayout", out var plotLayout) ? ManualLayoutMatches() : manual is null,
                    "The manual chart plot rectangle differs.");
                var includesHiddenCells = !spec.TryGetProperty("includeHiddenCells", out var include) || include.GetBoolean();
                var nativeVisibility = Value(chart, "plotVisOnly");
                var expectedBlanks = spec.TryGetProperty("blankCells", out var blanks) ? blanks.GetString() : kind == "scatter" ? "span" : "gap";
                Require(includesHiddenCells ? nativeVisibility is "0" or "false" : nativeVisibility is null or "1" or "true",
                    "The chart hidden-cell policy differs.");
                Require((Value(chart, "dispBlanksAs") ?? "gap") == expectedBlanks, "The chart blank-cell policy differs.");
                bool TitleMatches(XElement? native, string key)
                {
                    if (!spec.TryGetProperty(key, out var expectedTitle) || expectedTitle.ValueKind == JsonValueKind.Null)
                    { return native is null; }
                    var tx = native?.Element(c + "tx");
                    if (tx?.Elements().SingleOrDefault() is not { } text) { return false; }
                    if (expectedTitle.ValueKind == JsonValueKind.String)
                    {
                        return PlainChartTextMatches(text, expectedTitle.GetString());
                    }
                    if (text.Name != c + "strRef" || text.Element(c + "f")?.Value != expectedTitle.GetProperty("formula").GetString())
                    { return false; }
                    var cache = text.Element(c + "strCache");
                    if (!expectedTitle.TryGetProperty("cache", out var saved)) { return cache is null; }
                    var points = cache?.Elements(c + "pt").Take(2).ToArray();
                    return Value(cache, "ptCount") == "1" && points is [var point] && (string?)point.Attribute("idx") == "0"
                        && point.Element(c + "v") is { } value && ContentExpectations.DecodeXstring(value.Value) == saved.GetString();
                }

                bool PlainChartTextMatches(XElement? rich, string? expectedText) =>
                    rich is not null && rich.Name == c + "rich" && !rich.Descendants(a + "fld").Any()
                    && string.Concat(rich.Descendants(a + "t").Select(node => node.Value)) == expectedText;

                bool SeriesPaintMatches()
                {
                    if (!spec.TryGetProperty("seriesPaint", out var paint)) { return true; }
                    var actual = plotSeries.Select(item => item.Element(c + "spPr")).ToArray();
                    var expected = paint.EnumerateArray().ToArray();
                    return actual.Length == expected.Length && actual.Zip(expected).All(pair => ShapePaintMatches(pair.First, pair.Second));
                }

                bool TrendlinesMatch()
                {
                    var series = plotSeries;
                    if (!spec.TryGetProperty("trendlines", out var trendlines))
                    { return series.All(item => !item.Elements(c + "trendline").Any()); }
                    var definitions = trendlines.EnumerateArray().ToArray();
                    return series.Length == definitions.Length && series.Zip(definitions).All(pair =>
                    {
                        var native = pair.First.Elements(c + "trendline").ToArray();
                        var expected = pair.Second.EnumerateArray().ToArray();
                        return native.Length == expected.Length && native.Zip(expected).All(trend =>
                        {
                            var (element, definition) = trend;
                            return Value(element, "trendlineType") == definition.GetProperty("type").GetString()
                                && element.Element(c + "name")?.Value == (definition.TryGetProperty("name", out var name) ? name.GetString() : null)
                                && ParameterMatches("order") && ParameterMatches("period") && ParameterMatches("intercept")
                                && ParameterMatches("forward") && ParameterMatches("backward")
                                && FlagMatches("dispEq", "showEquation") && FlagMatches("dispRSqr", "showRSquared")
                                && element.Element(c + "trendlineLbl") is null && ShapePaintMatches(element.Element(c + "spPr"), definition);

                            bool ParameterMatches(string property) => (double?)element.Element(c + property)?.Attribute("val")
                                == (definition.TryGetProperty(property, out var parameter) ? parameter.GetDouble() : (double?)null);

                            bool FlagMatches(string child, string property)
                                => element.Element(c + child) is { } flag
                                    && ((string?)flag.Attribute("val") is null or "1" or "true")
                                        == (definition.TryGetProperty(property, out var enabled) && enabled.GetBoolean());
                        });
                    });
                }

                bool ErrorBarsMatch()
                {
                    var series = plotSeries;
                    if (!spec.TryGetProperty("errorBars", out var errorBars))
                    { return series.All(item => !item.Elements(c + "errBars").Any()); }
                    var expectedSeries = errorBars.EnumerateArray().ToArray();
                    return series.Length == expectedSeries.Length && series.Zip(expectedSeries).All(pair =>
                    {
                        var actual = pair.First.Elements(c + "errBars").ToArray();
                        var expected = pair.Second.EnumerateObject().ToArray();
                        return actual.Length == expected.Length && expected.All(axis =>
                        {
                            var matching = actual.Where(bar => Value(bar, "errDir") == axis.Name).Take(2).ToArray();
                            if (matching.Length != 1) { return false; }
                            var bar = matching[0];
                            return Value(bar, "errValType") == axis.Value.GetProperty("type").GetString()
                                && Value(bar, "errBarType") == axis.Value.GetProperty("direction").GetString()
                                && Value(bar, "noEndCap") is "0" or "false"
                                && (double?)bar.Element(c + "val")?.Attribute("val")
                                    == (axis.Value.TryGetProperty("value", out var value) ? value.GetDouble() : (double?)null)
                                && ShapePaintMatches(bar.Element(c + "spPr"), axis.Value);
                        });
                    });
                }

                bool MarkersMatch(IEnumerable<XElement> markerPlots)
                {
                    var actual = markerPlots.SelectMany(group => group.Elements(c + "ser")).ToArray();
                    foreach (var group in markerPlots.Where(group => group.Name == c + "lineChart"))
                    {
                        var visible = group.Elements(c + "ser").SelectMany(series => series.Elements(c + "marker")
                            .Concat(series.Elements(c + "dPt").Elements(c + "marker")))
                            .Any(marker => Value(marker, "symbol") is not (null or "none"));
                        if (Value(group, "marker") != (visible ? "1" : "0")) { return false; }
                    }
                    if (!spec.TryGetProperty("seriesMarkers", out var markers))
                    {
                        return actual.All(item => MarkerMatches(item, default) && !item.Elements(c + "dPt").Any());
                    }
                    var expected = markers.EnumerateArray().ToArray();
                    return actual.Length == expected.Length
                        && actual.Zip(expected).All(pair => SeriesMatches(pair.First, pair.Second));

                    bool SeriesMatches(XElement native, JsonElement definition)
                    {
                        if (!MarkerMatches(native, definition)) { return false; }
                        var points = native.Elements(c + "dPt").ToArray();
                        if (!definition.TryGetProperty("points", out var entries)) { return points.Length == 0; }
                        var overrides = entries.EnumerateArray().ToArray();
                        return points.Length == overrides.Length && points.Zip(overrides).All(pair =>
                            (int?)pair.First.Element(c + "idx")?.Attribute("val") == pair.Second.GetProperty("index").GetInt32()
                            && MarkerMatches(pair.First, pair.Second) && ShapePaintMatches(pair.First.Element(c + "spPr"), pair.Second));
                    }

                    bool MarkerMatches(XElement parent, JsonElement definition)
                    {
                        var marker = parent.Element(c + "marker");
                        if (definition.ValueKind == JsonValueKind.Undefined)
                        {
                            return Value(marker, "symbol") == "none"
                                && marker?.Element(c + "size") is null && marker?.Element(c + "spPr") is null;
                        }
                        return Value(marker, "symbol") == definition.GetProperty("symbol").GetString()
                            && (int?)marker?.Element(c + "size")?.Attribute("val") ==
                                (definition.TryGetProperty("size", out var size) ? size.GetInt32() : null)
                            && ShapePaintMatches(marker?.Element(c + "spPr"), definition);
                    }
                }

                bool DataLabelsMatch()
                {
                    if (!spec.TryGetProperty("dataLabels", out var labels)) { return true; }
                    var actual = plotSeries.Select(item => item.Element(c + "dLbls")).ToArray();
                    var expected = labels.EnumerateArray().ToArray();
                    return plots.All(group => group.Element(c + "dLbls") is null) && actual.Length == expected.Length
                        && actual.Zip(expected).All(pair => SeriesMatches(pair.First, pair.Second));

                    bool SeriesMatches(XElement? native, JsonElement definition)
                    {
                        if (definition.ValueKind == JsonValueKind.Null) { return native is null; }
                        if (native is null || !LabelMatches(native, definition)) { return false; }
                        var points = native.Elements(c + "dLbl").ToArray();
                        if (!definition.TryGetProperty("points", out var entries)) { return points.Length == 0; }
                        var overrides = entries.EnumerateArray().ToArray();
                        return points.Length == overrides.Length && points.Zip(overrides).All(pair =>
                            Value(pair.First, "idx") == pair.Second.GetProperty("index").GetRawText() && LabelMatches(pair.First, pair.Second));
                    }

                    bool LabelMatches(XElement label, JsonElement definition)
                    {
                        var fields = definition.GetProperty("fields").EnumerateArray().Select(field => field.GetString()).ToHashSet();
                        var code = definition.TryGetProperty("numberFormat", out var format) ? format.GetString() : null;
                        var linked = definition.TryGetProperty("sourceLinked", out var link) && link.GetBoolean();
                        var text = label.Element(c + "tx");
                        var textMatches = definition.TryGetProperty("text", out var caption)
                            ? PlainChartTextMatches(text?.Elements().SingleOrDefault(), caption.GetString()) : text is null;
                        var layout = label.Element(c + "layout");
                        return textMatches && OffsetMatches(layout, definition)
                            && Value(label, "dLblPos") == (definition.TryGetProperty("position", out var position) ? position.GetString() : null)
                            && label.Element(c + "separator")?.Value == (definition.TryGetProperty("separator", out var separator) ? separator.GetString() : " ")
                            && Value(label, "delete") is null or "0" or "false"
                            && NumberFormatMatches(label, code, linked)
                            && FlagMatches("showVal", "value") && FlagMatches("showPercent", "percent")
                            && FlagMatches("showCatName", "category") && FlagMatches("showSerName", "series")
                            && FlagMatches("showLegendKey", "legendKey");

                        bool FlagMatches(string element, string field) =>
                            (Value(label, element) is "1" or "true") == fields.Contains(field);
                    }

                    bool OffsetMatches(XElement? layout, JsonElement definition)
                    {
                        if (!definition.TryGetProperty("offset", out var offset)) { return layout is null; }
                        var bounds = layout?.Element(c + "manualLayout");
                        return (Value(bounds, "xMode") ?? "factor") == "factor" && (Value(bounds, "yMode") ?? "factor") == "factor"
                            && (double?)bounds?.Element(c + "x")?.Attribute("val") == offset[0].GetDouble()
                            && (double?)bounds?.Element(c + "y")?.Attribute("val") == offset[1].GetDouble();
                    }
                }

                bool CircularSeriesMatches()
                {
                    if (!spec.TryGetProperty("seriesPoints", out var series)) { return true; }
                    var actual = nativePlot.Elements(c + "ser").ToArray();
                    var expected = series.EnumerateArray().ToArray();
                    return actual.Length == expected.Length && actual.Zip(expected).All(pair => SeriesPointsMatch(pair.First, pair.Second));

                    bool SeriesPointsMatch(XElement nativeSeries, JsonElement expectedSeries)
                    {
                        var native = nativeSeries.Elements(c + "dPt").ToArray();
                        var definitions = expectedSeries.GetProperty("points").EnumerateArray().ToArray();
                        return OffsetMatches(nativeSeries, expectedSeries) && native.Length == definitions.Length
                            && native.Zip(definitions).All(pair => PointMatches(pair.First, pair.Second));
                    }

                    bool PointMatches(XElement point, JsonElement definition)
                    {
                        var shape = point.Element(c + "spPr");
                        return (int?)point.Element(c + "idx")?.Attribute("val") == definition.GetProperty("index").GetInt32()
                            && OffsetMatches(point, definition)
                            && (definition.TryGetProperty("stroke", out _) || definition.TryGetProperty("fill", out _)
                                ? ShapePaintMatches(shape, definition) : shape is null);
                    }

                    bool OffsetMatches(XElement node, JsonElement definition)
                        => (int?)node.Element(c + "explosion")?.Attribute("val")
                            == (definition.TryGetProperty("offset", out var offset) ? offset.GetInt32() : null);
                }

                bool ShapePaintMatches(XElement? item, JsonElement expected)
                {
                    var stroke = item?.Element(a + "ln");
                    return (expected.TryGetProperty("stroke", out var line) ? LinePaintMatches(stroke, line) : stroke is null)
                        && (expected.TryGetProperty("fill", out var area) ? FillPaintMatches(item, area)
                            : item?.Elements().Any(child => child.Name.Namespace == a
                                && child.Name.LocalName is "solidFill" or "noFill" or "gradFill" or "pattFill" or "blipFill" or "grpFill") != true);
                }
                bool LabelVisibilityMatches(XElement? axis, string key)
                    => !spec.TryGetProperty(key, out var labels) || axis is not null
                        && (labels.GetBoolean() ? Value(axis, "tickLblPos") is null or "nextTo" or "high" or "low"
                            : Value(axis, "tickLblPos") == "none");
                bool LabelPositionMatches(XElement? axis, string key)
                {
                    var native = Value(axis, "tickLblPos");
                    if (!spec.TryGetProperty(key, out var position)) { return native is null or "nextTo" or "none"; }
                    return position.GetString() switch
                    {
                        "near-axis" => axis is not null && (native is null or "nextTo"),
                        "outside-start" => native == "low",
                        "outside-end" => native == "high",
                        _ => false
                    };
                }
                bool LabelTextMatches(XElement? axis, string key)
                {
                    var text = axis?.Element(c + "txPr");
                    if (!spec.TryGetProperty(key, out var orientation)) { return text is null; }
                    if (text?.Element(a + "bodyPr") is not { } body) { return false; }
                    return (int?)body.Attribute("rot") == (orientation.TryGetProperty("rotation", out var rotation) ? rotation.GetInt32() : null)
                        && (string?)body.Attribute("vert") == (orientation.TryGetProperty("vertical", out var vertical) ? vertical.GetString() : null);
                }
                bool GridMatches(XElement? axis, string element, string key)
                {
                    var grid = axis?.Element(c + element);
                    if (!spec.TryGetProperty(key, out var expected) || expected.ValueKind == JsonValueKind.False) { return grid is null; }
                    var properties = grid?.Element(c + "spPr");
                    if (expected.ValueKind == JsonValueKind.True) { return grid is not null && properties is null; }
                    return LinePaintMatches(properties?.Element(a + "ln"), expected);
                }
                bool LinePaintMatches(XElement? line, JsonElement expected)
                    => line is not null && (int?)line.Attribute("w") == expected.GetProperty("width").GetInt32()
                        && line.Element(a + "custDash") is null
                        && ((string?)line.Element(a + "prstDash")?.Attribute("val") is null or "solid")
                        && FillPaintMatches(line, expected);
                bool FillPaintMatches(XElement? container, JsonElement expected)
                {
                    var solid = container?.Element(a + "solidFill");
                    XElement? color;
                    if (expected.TryGetProperty("color", out var rgb))
                    {
                        color = solid?.Element(a + "srgbClr");
                        if ((string?)color?.Attribute("val") != rgb.GetString()) { return false; }
                    }
                    else if (expected.TryGetProperty("scheme", out var scheme))
                    {
                        color = solid?.Element(a + "schemeClr");
                        if ((string?)color?.Attribute("val") != scheme.GetString()
                            || (int?)color?.Element(a + "shade")?.Attribute("val") != Transform("shade")
                            || (int?)color?.Element(a + "tint")?.Attribute("val") != Transform("tint")) { return false; }
                    }
                    else { return container?.Element(a + "noFill") is not null; }
                    return ((int?)color?.Element(a + "alpha")?.Attribute("val") ?? 100000)
                        == (expected.TryGetProperty("opacity", out var alpha) ? alpha.GetInt32() : 100000);

                    int? Transform(string name) => expected.TryGetProperty(name, out var value) ? value.GetInt32() : null;
                }
                bool TicksMatch(XElement? axis, string key)
                {
                    var hasTicks = spec.TryGetProperty(key, out var ticks);
                    if (axis is null) { return !hasTicks; }
                    return Value(axis, "majorTickMark") == ExpectedMark("major", "out")
                        && Value(axis, "minorTickMark") == ExpectedMark("minor", "none")
                        && (double?)axis.Element(c + "majorUnit")?.Attribute("val") == ExpectedUnit("majorUnit")
                        && (double?)axis.Element(c + "minorUnit")?.Attribute("val") == ExpectedUnit("minorUnit");

                    string? ExpectedMark(string name, string defaultValue) =>
                        hasTicks && ticks.TryGetProperty(name, out var mark) ? mark.GetString() : defaultValue;
                    double? ExpectedUnit(string name) => hasTicks && ticks.TryGetProperty(name, out var unit) ? unit.GetDouble() : null;
                }
                bool DirectionMatches(XElement? axis, string key, bool invert)
                {
                    var orientation = Value(axis?.Element(c + "scaling"), "orientation");
                    var reversed = spec.TryGetProperty(key, out var setting) && setting.GetBoolean();
                    return reversed != invert ? orientation == "maxMin" : orientation is null or "minMax";
                }
                bool AxisNumberFormatMatches(XElement? axis, string key, string? defaultCode) =>
                    NumberFormatMatches(axis, spec.TryGetProperty(key, out var expected) ? expected.GetString() : defaultCode, false);

                bool NumberFormatMatches(XElement? parent, string? code, bool sourceLinked)
                {
                    var format = parent?.Element(c + "numFmt");
                    var linked = (string?)format?.Attribute("sourceLinked");
                    return code is null ? format is null : (string?)format?.Attribute("formatCode") == code
                        && (sourceLinked ? linked is "1" or "true" : linked is "0" or "false");
                }
                bool CrossingMatches(XElement? axis, string key)
                {
                    var mode = Value(axis, "crosses");
                    var position = (double?)axis?.Element(c + "crossesAt")?.Attribute("val");
                    if (!spec.TryGetProperty(key, out var crossing)) { return mode is null or "autoZero" && position is null; }
                    if (crossing.ValueKind == JsonValueKind.Number) { return mode is null && position == crossing.GetDouble(); }
                    return position is null && (crossing.GetString() switch { "start" => mode == "min", "end" => mode == "max", _ => false });
                }
                bool BoundsMatch(XElement? axis, string key)
                {
                    var scaling = axis?.Element(c + "scaling");
                    var min = (double?)scaling?.Element(c + "min")?.Attribute("val");
                    var max = (double?)scaling?.Element(c + "max")?.Attribute("val");
                    return spec.TryGetProperty(key, out var bounds)
                        ? min == Bound(0) && max == Bound(1)
                        : min is null && max is null;

                    double? Bound(int index) => bounds[index].ValueKind == JsonValueKind.Null ? null : bounds[index].GetDouble();
                }
                bool LogarithmicScaleMatches(XElement? axis, string key)
                {
                    var logBase = (double?)axis?.Element(c + "scaling")?.Element(c + "logBase")?.Attribute("val");
                    return spec.TryGetProperty(key, out var logarithmic) && logarithmic.GetBoolean() ? logBase == 10 : logBase is null;
                }
                bool ManualLayoutMatches()
                {
                    var bounds = plotLayout.GetProperty("bounds");
                    return Value(manual, "layoutTarget") == plotLayout.GetProperty("target").GetString()
                        && Value(manual, "xMode") == "edge" && Value(manual, "yMode") == "edge"
                        && Value(manual, "wMode") == "factor" && Value(manual, "hMode") == "factor"
                        && Ratio("x", 0) && Ratio("y", 1) && Ratio("w", 2) && Ratio("h", 3);

                    bool Ratio(string name, int index) => (double?)manual?.Element(c + name)?.Attribute("val") is { } value
                        && Math.Abs(value - bounds[index].GetDouble()) < 1e-12;
                }
                bool BarLayoutMatches(bool horizontal)
                {
                    var group = spec.TryGetProperty("grouping", out var grouping) ? grouping.GetString() : "clustered";
                    var desiredOverlap = spec.TryGetProperty("overlap", out var overlap) ? overlap.GetInt32() : group == "clustered" ? 0 : 100;
                    var desiredGap = spec.TryGetProperty("gapWidth", out var gap) ? gap.GetInt32() : 100;
                    return nativePlot.Name == c + "barChart" && Value(nativePlot, "barDir") == (horizontal ? "bar" : "col")
                        && Value(nativePlot, "grouping") == group
                        && nativePlot.Elements(c + "ser").All(series => Value(series, "invertIfNegative") == "0")
                        && ((int?)nativePlot.Element(c + "overlap")?.Attribute("val") ?? 0) == desiredOverlap
                        && ((int?)nativePlot.Element(c + "gapWidth")?.Attribute("val") ?? 150) == desiredGap
                        && Value(firstAxis, "axPos") == (horizontal ? "l" : "b")
                        && Value(verticalAxis, "axPos") == (horizontal ? "b" : "l")
                        && Value(verticalAxis, "crossBetween") == "between" && AxesMatch(nativePlot, firstAxis, verticalAxis);
                }
                XElement? BoundCategoryAxis()
                {
                    var activeIds = nativePlot.Elements(c + "axId").Select(id => (uint?)id.Attribute("val")).ToHashSet();
                    var matching = plot?.Elements(c + "catAx")
                        .Where(axis => (uint?)axis.Element(c + "axId")?.Attribute("val") is { } id && activeIds.Contains(id)).ToArray();
                    return matching is [var axis] ? axis : null;
                }
                bool CircularLayoutMatches(string nativeName) => nativePlot.Name == c + nativeName && Value(nativePlot, "varyColors") == "1"
                    && Value(nativePlot, "firstSliceAng") == spec.GetProperty("firstSliceAngle").GetString()
                    && (title is not null || Value(chart, "autoTitleDeleted") == "1")
                    && nativePlot.Element(c + "axId") is null
                    && plot is not null && !plot.Elements().Any(element => element.Name.Namespace == c
                        && element.Name.LocalName.EndsWith("Ax", StringComparison.Ordinal));
                bool LineLayoutMatches(XElement group, string expected)
                    => group.Name == c + "lineChart" && Value(group, "grouping") == expected
                        && Value(group, "smooth") == "0" && StraightSeries(group);

                bool CombinationLayoutMatches()
                {
                    if (plot is null) { return false; }
                    var categories = plot.Elements(c + "catAx").ToArray();
                    var values = plot.Elements(c + "valAx").ToArray();
                    var axisCount = secondaryLines > 0 ? 2 : 1;
                    if (categories.Length != axisCount || values.Length != axisCount) { return false; }
                    if (primaryLines > 0 && !OverlayMatches(plots[1], categories[0], values[0], primaryLines)) { return false; }
                    if (secondaryLines == 0) { return true; }

                    var secondary = values[1];
                    return categories.Concat(values).Select(axis => Value(axis, "axId")).Distinct().Count() == 4
                        && Value(categories[1], "delete") == "1" && Value(categories[1], "axPos") == "t"
                        && Value(categories[1].Element(c + "scaling"), "orientation") == Value(categories[0].Element(c + "scaling"), "orientation")
                        && Value(secondary, "axPos") == "r" && Value(secondary, "crossBetween") == "between"
                        && Value(secondary, "delete") == (spec.TryGetProperty("secondaryAxisHidden", out var hidden) && hidden.GetBoolean() ? "1" : "0")
                        && OverlayMatches(plots[^1], categories[1], secondary, secondaryLines)
                        && TitleMatches(secondary.Element(c + "title"), "secondaryTitle")
                        && BoundsMatch(secondary, "secondaryBounds") && TicksMatch(secondary, "secondaryTicks")
                        && CrossingMatches(secondary, "secondaryCrossing") && DirectionMatches(secondary, "secondaryReversed", false)
                        && LabelVisibilityMatches(secondary, "secondaryLabels") && LabelPositionMatches(secondary, "secondaryLabelPosition")
                        && LabelTextMatches(secondary, "secondaryLabelText")
                        && GridMatches(secondary, "majorGridlines", "secondaryGrid")
                        && GridMatches(secondary, "minorGridlines", "secondaryMinorGrid")
                        && LogarithmicScaleMatches(secondary, "secondaryLogarithmic")
                        && AxisNumberFormatMatches(secondary, "secondaryNumberFormat", null);

                    bool OverlayMatches(XElement group, XElement category, XElement value, int seriesCount)
                        => LineLayoutMatches(group, "standard") && group.Elements(c + "ser").Count() == seriesCount
                            && AxesMatch(group, category, value);
                }

                bool StraightSeries(XElement group) => group.Elements(c + "ser").All(series => Value(series, "smooth") == "0");
                bool RadarLayoutMatches()
                {
                    var style = spec.GetProperty("radarStyle").GetString();
                    return nativePlot.Name == c + "radarChart" && Value(nativePlot, "radarStyle") == style
                        && Value(firstAxis, "axPos") == "b" && Value(verticalAxis, "axPos") == "l"
                        && Value(verticalAxis, "crossBetween") == "midCat" && AxesMatch(nativePlot, firstAxis, verticalAxis)
                        && (style != "filled" || plotSeries.All(series => series.Element(c + "marker") is null));
                }
                bool NumericAxesMatch()
                {
                    var axes = plot?.Elements(c + "valAx").ToArray() ?? [];
                    return axes.Length == 2 && plot?.Element(c + "catAx") is null && AxesMatch(nativePlot, firstAxis, verticalAxis);
                }
                bool AxesMatch(XElement group, XElement? first, XElement? second)
                    => Value(first, "axId") is { } firstId && Value(second, "axId") is { } secondId && firstId != secondId
                        && group.Elements(c + "axId").Select(id => (string?)id.Attribute("val")).SequenceEqual([firstId, secondId])
                        && Value(first, "crossAx") == secondId && Value(second, "crossAx") == firstId;
                string? Value(XElement? node, string property) => (string?)node?.Element(c + property)?.Attribute("val");
                void Pair(XElement? node, string first, string second, string property)
                {
                    var pair = spec.GetProperty(property).EnumerateArray().Select(value => value.GetInt64()).ToArray();
                    Require((long?)node?.Attribute(first) == pair[0] && (long?)node?.Attribute(second) == pair[1], "The chart " + property + " differs.");
                }
            }
        }
        return errors;

        bool ErrorRangesMatch(XElement series, JsonElement specification)
        {
            var bars = series.Elements(c + "errBars").ToArray();
            if (!specification.TryGetProperty("errorRanges", out var ranges))
            { return bars.All(bar => bar.Element(c + "plus") is null && bar.Element(c + "minus") is null); }
            var wanted = ranges.EnumerateObject().ToArray();
            var linked = bars.Where(bar => bar.Element(c + "plus") is not null || bar.Element(c + "minus") is not null).ToArray();
            return linked.Length == wanted.Length && wanted.All(axis =>
            {
                var matching = linked.Where(bar => (string?)bar.Element(c + "errDir")?.Attribute("val") == axis.Name).Take(2).ToArray();
                return matching.Length == 1 && ReferenceMatches("plus") && ReferenceMatches("minus");

                bool ReferenceMatches(string sign)
                {
                    var node = matching[0].Element(c + sign);
                    return axis.Value.TryGetProperty(sign, out var formula)
                        ? node?.Element(c + "numRef")?.Element(c + "f")?.Value == formula.GetString()
                        : node is null;
                }
            });
        }

        XDocument Part(string path)
        {
            using var stream = (zip.GetEntry(path) ?? throw new InvalidDataException(path)).Open();
            return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
        }
        void Require(bool condition, string error)
        {
            if (!condition) { errors.Add(error); }
        }
    }
}

using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAreaChartFixture() : SemanticFeatureFixture("live-area-charts.ods.xml",
    "features/live-area-charts-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetAreaChartTests(SpreadsheetAreaChartFixture fixture) : IClassFixture<SpreadsheetAreaChartFixture>
{
    private const string Source = "live-area-charts.ods.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    [Theory]
    [InlineData("qualified", true)]
    [InlineData("two-lines", true)]
    [InlineData("three-lines", true)]
    [InlineData("two-lines-short", false)]
    [InlineData("two-lines-right-legend", true)]
    [InlineData("three-lines-bottom-legend", true)]
    [InlineData("two-lines-high-bottom-legend", false)]
    [InlineData("two-lines-bold-legend", false)]
    [InlineData("two-lines-fixed-spacing", false)]
    [InlineData("gap", false)]
    [InlineData("short-line", false)]
    [InlineData("legend", false)]
    [InlineData("transparent-legend", true)]
    [InlineData("bold-legend", false)]
    [InlineData("wide-bottom-legend", true)]
    [InlineData("painted-right-legend", true)]
    [InlineData("translucent-bottom-legend", true)]
    [InlineData("translucent-outline-legend", false)]
    [InlineData("high-bottom-legend", false)]
    [InlineData("bold-bottom-legend", false)]
    [InlineData("date", false)]
    [InlineData("fixed-value", false)]
    [InlineData("fixed-shared-right-legend", true)]
    [InlineData("fixed-shared-bottom-legend-auto-major", true)]
    [InlineData("fixed-shared-no-legend", true)]
    [InlineData("fixed-shared-plain-legend", true)]
    [InlineData("fixed-shared-positive-floor", true)]
    [InlineData("fixed-shared-positive-right-legend", true)]
    [InlineData("fixed-shared-positive-bottom-legend-auto-major", true)]
    [InlineData("fixed-shared-positive-auto-major-divisor", false)]
    [InlineData("fixed-shared-positive-active-auto-major-divisor", false)]
    [InlineData("fixed-shared-positive-auto-fifths-right", true)]
    [InlineData("fixed-shared-positive-auto-fifths-bottom", true)]
    [InlineData("fixed-shared-positive-auto-fifths-no-grid", false)]
    [InlineData("fixed-shared-positive-auto-fifths-nonzero-crossing", false)]
    [InlineData("fixed-shared-positive-fixed-minor-right", true)]
    [InlineData("fixed-shared-positive-fixed-minor-bottom", true)]
    [InlineData("fixed-shared-positive-fixed-minor-no-grid", false)]
    [InlineData("fixed-shared-positive-fixed-minor-nonzero-crossing", false)]
    [InlineData("fixed-shared-positive-nonzero-crossing", false)]
    [InlineData("fixed-shared-signed-right-legend", true)]
    [InlineData("fixed-shared-signed-bottom-legend", true)]
    [InlineData("fixed-shared-signed-two-lines-right-legend", true)]
    [InlineData("fixed-shared-signed-two-lines-bottom-legend", true)]
    [InlineData("fixed-shared-signed-two-lines-fixed-minor-right", true)]
    [InlineData("fixed-shared-signed-two-lines-fixed-minor-bottom", true)]
    [InlineData("fixed-shared-signed-two-lines-fixed-minor-no-grid", false)]
    [InlineData("fixed-shared-signed-two-lines-fixed-minor-nonzero-crossing", false)]
    [InlineData("fixed-shared-signed-three-lines", false)]
    [InlineData("fixed-shared-signed-two-lines-nonzero-crossing", false)]
    [InlineData("fixed-shared-signed-auto-major", false)]
    [InlineData("fixed-shared-signed-nonzero-crossing", false)]
    [InlineData("fixed-shared-auto-major-divisor", false)]
    public Task WorksheetAreaAndLineKeepSeparateLiveSeriesOnSharedAxes(string profile, bool supported)
        => AssertWorksheetAreaLineOnOneScaleAsync(profile, supported, 1);

    [Theory]
    [InlineData("qualified", true, 2)]
    [InlineData("qualified", true, 3)]
    [InlineData("transparent-legend", true, 2)]
    [InlineData("wide-bottom-legend", true, 3)]
    [InlineData("painted-right-legend", true, 2)]
    [InlineData("translucent-bottom-legend", true, 3)]
    [InlineData("translucent-outline-legend", false, 3)]
    [InlineData("bold-legend", false, 2)]
    [InlineData("high-bottom-legend", false, 3)]
    [InlineData("fixed-interval", false, 2)]
    [InlineData("additional-line", false, 2)]
    public Task WorksheetStackedAreasKeepCumulativeSeriesBelowAnOrdinaryLine(string profile, bool supported, int areas)
        => AssertWorksheetAreaLineOnOneScaleAsync(profile, supported, areas);

    private async Task AssertWorksheetAreaLineOnOneScaleAsync(string profile, bool supported, int areaCount)
    {
        var lineCount = profile.Contains("three-lines", StringComparison.Ordinal) ? 3
            : profile.Contains("two-lines", StringComparison.Ordinal) ? 2 : 1;
        var fixedShared = profile.StartsWith("fixed-shared-", StringComparison.Ordinal);
        var fixedSharedPlainLegend = profile == "fixed-shared-plain-legend";
        var positiveFloor = profile.StartsWith("fixed-shared-positive-", StringComparison.Ordinal);
        var signedShared = profile.StartsWith("fixed-shared-signed-", StringComparison.Ordinal);
        var fixedMinimum = positiveFloor ? "15" : signedShared ? "-15" : "0";
        var minorDivisor = profile.EndsWith("-auto-major-divisor", StringComparison.Ordinal);
        var fixedMinor = fixedShared && profile.Contains("-fixed-minor-", StringComparison.Ordinal);
        var activeAutoMinor = profile == "fixed-shared-positive-active-auto-major-divisor";
        var automaticMinorFifths = profile.StartsWith("fixed-shared-positive-auto-fifths-", StringComparison.Ordinal);
        var autoMajor = profile.EndsWith("-auto-major", StringComparison.Ordinal) || minorDivisor || automaticMinorFifths;
        var paintedMinor = (fixedMinor || automaticMinorFifths) && (profile.EndsWith("-right", StringComparison.Ordinal) || profile.EndsWith("-bottom", StringComparison.Ordinal));
        var paintedLegend = paintedMinor || profile is "painted-right-legend" or "translucent-bottom-legend" or "translucent-outline-legend"
            or "fixed-shared-right-legend" or "fixed-shared-bottom-legend-auto-major"
            or "fixed-shared-positive-right-legend" or "fixed-shared-positive-bottom-legend-auto-major"
            or "fixed-shared-signed-right-legend" or "fixed-shared-signed-bottom-legend"
            or "fixed-shared-signed-two-lines-right-legend" or "fixed-shared-signed-two-lines-bottom-legend";
        var translucentLegend = (fixedMinor || automaticMinorFifths) && profile.EndsWith("-bottom", StringComparison.Ordinal)
            || profile is "translucent-bottom-legend" or "translucent-outline-legend"
            or "fixed-shared-bottom-legend-auto-major" or "fixed-shared-positive-bottom-legend-auto-major"
            or "fixed-shared-signed-bottom-legend" or "fixed-shared-signed-two-lines-bottom-legend";
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Area1/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var plot = Assert.Single(chart.Descendants(Chart + "plot-area"));
            var properties = SpreadsheetChartTests.StyleProperties(chart, plot, "AreaLinePlot");
            properties.SetAttributeValue(Chart + "treat-empty-cells", profile == "gap" ? "leave-gap" : "use-zero");
            var line = plot.Elements(Chart + "series").Last();
            line.SetAttributeValue(Chart + "class", "chart:line");
            if (areaCount > 1)
            {
                properties.SetAttributeValue(Chart + "stacked", "true");
                for (var index = 1; index < areaCount; index++)
                {
                    var column = (char)('B' + index);
                    var areaSeries = new XElement(plot.Elements(Chart + "series").First());
                    areaSeries.SetAttributeValue(Chart + "values-cell-range-address", $"'Chart data'.{column}2:{column}4");
                    areaSeries.SetAttributeValue(Chart + "label-cell-address", $"'Chart data'.{column}1");
                    line.AddBeforeSelf(areaSeries);
                }
                var lineColumn = (char)('B' + areaCount);
                line.SetAttributeValue(Chart + "values-cell-range-address", $"'Chart data'.{lineColumn}2:{lineColumn}4");
                line.SetAttributeValue(Chart + "label-cell-address", $"'Chart data'.{lineColumn}1");
                if (profile == "additional-line") { line.AddAfterSelf(new XElement(line)); }
            }
            for (var index = 1; index < lineCount; index++)
            {
                var column = (char)('B' + areaCount + index);
                var laterLine = new XElement(line);
                var lastRow = profile == "two-lines-short" ? 3 : 4;
                laterLine.SetAttributeValue(Chart + "values-cell-range-address", $"'Chart data'.{column}2:{column}{lastRow}");
                laterLine.SetAttributeValue(Chart + "label-cell-address", $"'Chart data'.{column}1");
                plot.Add(laterLine);
            }
            var lineStyle = chart.Descendants(Style + "style").Single(e => (string?)e.Attribute(Style + "name") == "Second");
            Assert.Single(lineStyle.Elements(Style + "graphic-properties")).ReplaceWith(new XElement(Style + "graphic-properties",
                new XAttribute(Draw + "stroke", "solid"), new XAttribute(Svg + "stroke-color", "#9a3618"),
                new XAttribute(Svg + "stroke-width", "0.04cm")));
            var legend = Assert.Single(chart.Descendants(Chart + "legend"));
            var bottomLegend = profile is "wide-bottom-legend" or "high-bottom-legend" or "bold-bottom-legend"
                or "three-lines-bottom-legend" or "two-lines-high-bottom-legend" || translucentLegend;
            if (profile is "transparent-legend" or "bold-legend" or "two-lines-right-legend" or "two-lines-bold-legend" || bottomLegend || paintedLegend || fixedSharedPlainLegend)
            {
                XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
                var text = new XElement(Style + "text-properties", new XAttribute(fo + "font-size", "10pt"),
                    new XAttribute(Style + "font-size-asian", "10pt"), new XAttribute(Style + "font-size-complex", "10pt"));
                if (profile is "bold-legend" or "bold-bottom-legend" or "two-lines-bold-legend") { text.SetAttributeValue(fo + "font-weight", "bold"); }
                var graphic = new XElement(Style + "graphic-properties", new XAttribute(Draw + "stroke", paintedLegend ? "solid" : "none"),
                    new XAttribute(Draw + "fill", paintedLegend ? "solid" : "none"),
                    new XAttribute(Draw + "fill-color", paintedLegend ? "#efc14a" : "#d9d9d9"));
                if (paintedLegend)
                {
                    graphic.SetAttributeValue(Svg + "stroke-color", "#6c21aa");
                    graphic.SetAttributeValue(Svg + "stroke-width", "0.055cm");
                    if (translucentLegend) { graphic.SetAttributeValue(Draw + "opacity", "37%"); }
                    if (profile == "translucent-outline-legend") { graphic.SetAttributeValue(Svg + "stroke-opacity", "66%"); }
                }
                chart.Descendants(Style + "style").First().AddBeforeSelf(new XElement(Style + "style",
                    new XAttribute(Style + "name", "CombinationLegend"), new XAttribute(Style + "family", "chart"),
                    new XElement(Style + "chart-properties", new XAttribute(Chart + "auto-position", "true")), graphic, text));
                legend.SetAttributeValue(Chart + "legend-position", bottomLegend ? "bottom" : "end");
                legend.SetAttributeValue(Chart + "style-name", "CombinationLegend");
                var wideBottom = bottomLegend && profile is not ("high-bottom-legend" or "two-lines-high-bottom-legend");
                legend.SetAttributeValue(Style + "legend-expansion", wideBottom ? "wide" : "high");
                legend.SetAttributeValue(Svg + "x", bottomLegend ? "4.397cm" : "10.712cm");
                legend.SetAttributeValue(Svg + "y", bottomLegend ? "8.401cm" : "3.952cm");
            }
            else if (profile != "legend") { legend.Remove(); }
            if (profile == "short-line")
            { line.SetAttributeValue(Chart + "values-cell-range-address", "'Chart data'.C2:C3"); }
            if (profile == "date")
            {
                var categoryAxis = Assert.Single(plot.Elements(Chart + "axis"), e => (string?)e.Attribute(Chart + "dimension") == "x");
                XNamespace calcChart = "http://openoffice.org/2010/chart";
                categoryAxis.SetAttributeValue(calcChart + "axis-type", "date");
            }
            if (fixedShared)
            {
                var valueAxis = Assert.Single(plot.Elements(Chart + "axis"), e => (string?)e.Attribute(Chart + "dimension") == "y");
                valueAxis.SetAttributeValue(Chart + "style-name", null);
                var axis = SpreadsheetChartTests.StyleProperties(chart, valueAxis, "FixedSharedAxis");
                axis.SetAttributeValue(Chart + "minimum", fixedMinimum);
                axis.SetAttributeValue(Chart + "maximum", "50");
                axis.SetAttributeValue(Chart + "display-label", "true");
                axis.SetAttributeValue(Chart + "axis-position", "0");
                axis.SetAttributeValue(Chart + "interval-major", autoMajor ? null : "10");
                if (minorDivisor || fixedMinor || automaticMinorFifths)
                {
                    axis.SetAttributeValue(Chart + "interval-minor-divisor", fixedMinor || activeAutoMinor ? "4" : "5");
                }
                if (fixedMinor || activeAutoMinor || automaticMinorFifths)
                {
                    axis.SetAttributeValue(Chart + "tick-marks-minor-outer", "true");
                    if (!profile.EndsWith("-no-grid", StringComparison.Ordinal))
                    {
                        valueAxis.Add(new XElement(Chart + "grid", new XAttribute(Chart + "class", "minor")));
                    }
                }
                if (positiveFloor || signedShared)
                {
                    var categoryAxis = Assert.Single(plot.Elements(Chart + "axis"), e => (string?)e.Attribute(Chart + "dimension") == "x");
                    var categoryScale = SpreadsheetChartTests.StyleProperties(chart, categoryAxis, "FixedSharedCategory");
                    categoryScale.SetAttributeValue(Chart + "axis-position",
                        profile.EndsWith("-nonzero-crossing", StringComparison.Ordinal) ? "12" : "0");
                }
            }
            if (profile is "fixed-value" or "fixed-interval" or "two-lines-fixed-spacing")
            {
                var valueAxis = Assert.Single(plot.Elements(Chart + "axis"), e => (string?)e.Attribute(Chart + "dimension") == "y");
                valueAxis.SetAttributeValue(Chart + "style-name", null);
                var axis = SpreadsheetChartTests.StyleProperties(chart, valueAxis, "FixedAxis");
                axis.SetAttributeValue(Chart + (profile == "fixed-value" ? "minimum" : "interval-major"), "1");
            }
            if (signedShared)
            {
                const string worksheetPart = "content.xml";
                XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
                XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
                var worksheet = SpreadsheetConversionTests.ReadXml(zip, worksheetPart);
                var data = Assert.Single(worksheet.Descendants(table + "table"), sheet => (string?)sheet.Attribute(table + "name") == "Chart data");
                var rows = data.Elements(table + "table-row").ToArray();
                rows[1].Elements(table + "table-cell").ElementAt(1).SetAttributeValue(office + "value", "-10");
                rows[2].Elements(table + "table-cell").ElementAt(2).SetAttributeValue(office + "value", "-13");
                SpreadsheetChartTests.Write(zip, worksheetPart, worksheet);
            }
            SpreadsheetChartTests.Write(zip, part, chart);
        }, Source);

        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (supported)
        {
            if (fixedMinor || automaticMinorFifths)
            {
                var message = automaticMinorFifths
                    ? "The authored minor divisor of five is omitted. The target uses automatic minor spacing."
                    : "A chart minor interval divisor is replaced by the equivalent fixed minor spacing. Changing the major spacing in the target can change the original minor-to-major ratio.";
                var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                    SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
                Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
                Assert.Throws<InvalidDataException>(() => new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true));
                Assert.Equal(message, Assert.Single(sink.Diagnostics).Message);

                source.Position = 0;
                output.SetLength(0);
                sink.Diagnostics.Clear();
                await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
                Assert.Equal(message, Assert.Single(sink.Diagnostics).Message);
            }
            else
            {
                await SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None);
                Assert.Empty(sink.Diagnostics);
            }
            await SpreadsheetFormulaTests.Validate(output);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
            var plot = Assert.Single(chart.Descendants(C + "plotArea"));
            var areas = Assert.Single(plot.Elements(C + "areaChart"));
            var lines = Assert.Single(plot.Elements(C + "lineChart"));
            Assert.Equal(new[] { C + "areaChart", C + "lineChart" },
                plot.Elements().Where(e => e.Name == C + "areaChart" || e.Name == C + "lineChart").Select(e => e.Name));
            var x = Assert.Single(plot.Elements(C + "catAx"));
            var y = Assert.Single(plot.Elements(C + "valAx"));
            var axes = new[] { (string?)x.Element(C + "axId")?.Attribute("val"), (string?)y.Element(C + "axId")?.Attribute("val") };
            Assert.Equal("zero", (string?)Assert.Single(chart.Descendants(C + "dispBlanksAs")).Attribute("val"));
            if (fixedShared)
            {
                var scale = Assert.Single(y.Elements(C + "scaling"));
                Assert.Equal(fixedMinimum, (string?)scale.Element(C + "min")?.Attribute("val"));
                Assert.Equal("50", (string?)scale.Element(C + "max")?.Attribute("val"));
                Assert.Equal(autoMajor ? null : "10", (string?)y.Element(C + "majorUnit")?.Attribute("val"));
                Assert.Equal(fixedMinor ? "2.5" : null, (string?)y.Element(C + "minorUnit")?.Attribute("val"));
                if (fixedMinor || automaticMinorFifths)
                {
                    Assert.Single(y.Elements(C + "minorGridlines"));
                    Assert.Equal("out", (string?)y.Element(C + "minorTickMark")?.Attribute("val"));
                }
                if (positiveFloor || signedShared)
                {
                    Assert.Equal("autoZero", (string?)x.Element(C + "crosses")?.Attribute("val"));
                    Assert.Equal("autoZero", (string?)y.Element(C + "crosses")?.Attribute("val"));
                }
            }
            if (profile is "transparent-legend" or "wide-bottom-legend" or "two-lines-right-legend" or "three-lines-bottom-legend"
                || paintedLegend || fixedSharedPlainLegend)
            {
                var legend = Assert.Single(chart.Descendants(C + "legend"));
                Assert.Equal(profile is "wide-bottom-legend" or "three-lines-bottom-legend" || translucentLegend ? "b" : "r",
                    (string?)legend.Element(C + "legendPos")?.Attribute("val"));
                Assert.Equal("0", (string?)legend.Element(C + "overlay")?.Attribute("val"));
                Assert.Empty(legend.Elements(C + "layout"));
                Assert.Empty(legend.Elements(C + "legendEntry"));
                var paint = Assert.Single(legend.Elements(C + "spPr"));
                var outline = Assert.Single(paint.Elements(A + "ln"));
                if (paintedLegend)
                {
                    var fill = Assert.Single(Assert.Single(paint.Elements(A + "solidFill")).Elements(A + "srgbClr"));
                    Assert.Equal("EFC14A", (string?)fill.Attribute("val"));
                    Assert.Equal(translucentLegend ? "37000" : null, (string?)fill.Element(A + "alpha")?.Attribute("val"));
                    var stroke = Assert.Single(Assert.Single(outline.Elements(A + "solidFill")).Elements(A + "srgbClr"));
                    Assert.Equal("6C21AA", (string?)stroke.Attribute("val"));
                    Assert.Equal("19800", (string?)outline.Attribute("w"));
                    Assert.Null(stroke.Element(A + "alpha"));
                }
                else
                {
                    Assert.Single(paint.Elements(A + "noFill"));
                    Assert.Single(outline.Elements(A + "noFill"));
                }
                Assert.Equal("1000", (string?)Assert.Single(legend.Descendants(A + "defRPr")).Attribute("sz"));
            }
            else { Assert.Empty(chart.Descendants(C + "legend")); }
            if (signedShared)
            {
                XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                var worksheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
                Assert.Equal("-10", SignedValue("B2"));
                Assert.Equal("-13", SignedValue("C3"));

                string? SignedValue(string reference) => (string?)Assert.Single(worksheet.Descendants(spreadsheet + "c"),
                    cell => (string?)cell.Attribute("r") == reference).Element(spreadsheet + "v");
            }
            var column = 'B';
            foreach (var group in new[] { areas, lines })
            {
                Assert.Equal(group == areas && areaCount > 1 ? "stacked" : "standard",
                    (string?)group.Element(C + "grouping")?.Attribute("val"));
                Assert.Equal(axes, group.Elements(C + "axId").Select(axis => (string?)axis.Attribute("val")));
                var entries = group.Elements(C + "ser").ToArray();
                Assert.Equal(group == areas ? areaCount : lineCount, entries.Length);
                foreach (var series in entries)
                {
                    Assert.Equal($"'Chart data'!${column}$1", Binding("tx"));
                    Assert.Equal("'Chart data'!$A$2:$A$4", Binding("cat"));
                    Assert.Equal($"'Chart data'!${column}$2:${column}$4", Binding("val"));
                    column++;
                    string Binding(string role) => Assert.Single(Assert.Single(series.Elements(C + role)).Descendants(C + "f")).Value;
                }
            }
        }
        else
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            var diagnostic = Assert.Single(sink.Diagnostics);
            Assert.Equal("Area1/content.xml", diagnostic.Part);
            var expected = profile switch
            {
                "gap" => "Mixed series",
                "date" => "Unsupported XML attribute",
                "bold-legend" or "high-bottom-legend" or "bold-bottom-legend" or "two-lines-high-bottom-legend" or "two-lines-bold-legend" or "translucent-outline-legend" => "This chart style property group is omitted.",
                _ => areaCount > 1 ? "A stacked area and line chart requires" : "An area and line chart requires"
            };
            Assert.StartsWith(expected, diagnostic.Message, StringComparison.Ordinal);

            source.Position = 0;
            output.SetLength(0);
            sink.Diagnostics.Clear();
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
            Assert.Contains(sink.Diagnostics, item => item.Message == diagnostic.Message || item.Message.StartsWith(diagnostic.Message, StringComparison.Ordinal));
            if (profile is "legend" or "bold-legend" or "high-bottom-legend" or "bold-bottom-legend"
                or "two-lines-high-bottom-legend" or "two-lines-bold-legend" or "translucent-outline-legend")
            {
                var chartRequirement = areaCount > 1 ? "A stacked area and line chart requires" : "An area and line chart requires";
                var chartDiagnostic = Assert.Single(sink.Diagnostics, item => item.Message.StartsWith(chartRequirement, StringComparison.Ordinal));
                var legendLimit = areaCount > 1 ? "Automatic right or wide bottom legends need uniform font size"
                    : "A qualified shared scale supports a plain automatic right or wide bottom legend.";
                Assert.Contains(legendLimit, chartDiagnostic.Message, StringComparison.Ordinal);
            }
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            Assert.Equal(2, zip.Entries.Count(entry => entry.FullName.StartsWith("xl/charts/chart", StringComparison.Ordinal)));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("fixed", true)]
    [InlineData("fixed-painted-right", true)]
    [InlineData("fixed-translucent-bottom", true)]
    [InlineData("fixed-painted-right-both-minor", true)]
    [InlineData("fixed-right-minor-translucent-bottom", true)]
    [InlineData("fixed-axes-right-positive-floor-translucent-bottom", true)]
    [InlineData("two-positive-floors", true)]
    [InlineData("two-positive-floors-painted-right", true)]
    [InlineData("two-positive-floors-translucent-bottom", true)]
    [InlineData("two-positive-floors-wrong-crossing", false)]
    [InlineData("two-positive-floors-automatic-major", true)]
    [InlineData("two-positive-floors-right-auto-major-translucent-bottom", true)]
    [InlineData("two-positive-floors-left-auto-major-painted-right", true)]
    [InlineData("two-positive-floors-both-auto-major", true)]
    [InlineData("two-positive-floors-bold-right", false)]
    [InlineData("two-positive-floors-both-minor-painted-right", true)]
    [InlineData("two-positive-floors-right-minor-translucent-bottom", true)]
    [InlineData("two-positive-floors-right-minor-automatic-major", false)]
    [InlineData("two-positive-floors-right-automatic-minor-fifths-painted-right", true)]
    [InlineData("two-positive-floors-right-minor-wrong-crossing", false)]
    [InlineData("two-positive-floors-right-minor-implicit-labels", false)]
    [InlineData("signed", true)]
    [InlineData("signed-painted-right", true)]
    [InlineData("signed-translucent-bottom", true)]
    [InlineData("signed-wrong-crossing", false)]
    [InlineData("signed-auto-major", false)]
    [InlineData("signed-minor", false)]
    [InlineData("signed-implicit-category-labels", false)]
    [InlineData("signed-hidden-category-labels", true)]
    [InlineData("signed-hidden-category-labels-painted-right", true)]
    [InlineData("signed-hidden-category-axis", false)]
    [InlineData("signed-reversed-hidden-category-labels", false)]
    [InlineData("right-automatic-signed-painted", true)]
    [InlineData("left-automatic-signed", true)]
    [InlineData("right-automatic-signed-wrong-crossing", false)]
    [InlineData("left-automatic-signed-hidden-axis", false)]
    [InlineData("right-automatic-signed-minor-divisor", false)]
    [InlineData("signed-left-fixed-positive-right-painted", true)]
    [InlineData("fixed-positive-left-signed-right", true)]
    [InlineData("signed-left-fixed-zero-right", true)]
    [InlineData("fixed-zero-left-signed-right-painted", true)]
    [InlineData("signed-left-fixed-positive-right-auto-major", false)]
    [InlineData("signed-left-fixed-positive-right-minor-divisor", false)]
    [InlineData("fixed-positive-left-signed-right-hidden-category-axis", false)]
    [InlineData("signed-left-fixed-positive-right-wrong-crossing", false)]
    [InlineData("fixed-right-minor-implicit-labels", false)]
    [InlineData("fixed-plain-right", true)]
    [InlineData("fixed-legend-height", false)]
    [InlineData("right-floor", false)]
    [InlineData("wrong-axis", false)]
    public Task WorksheetAreaAndSecondaryLineKeepIndependentlyFixedZeroValueScales(string profile, bool supported)
        => AssertWorksheetAreaLineValueAxesAsync(profile, supported);

    [Theory]
    [InlineData("automatic", true)]
    [InlineData("automatic-painted", true)]
    [InlineData("automatic-translucent-bottom", true)]
    [InlineData("automatic-plain", true)]
    [InlineData("automatic-bold", false)]
    [InlineData("automatic-alternate-interval", false)]
    [InlineData("automatic-alternate-crossing", false)]
    public Task WorksheetAreaAndSecondaryLineKeepBothValueScalesAutomatic(string profile, bool supported)
        => AssertWorksheetAreaLineValueAxesAsync(profile, supported);

    [Theory]
    [InlineData("left-automatic", true)]
    [InlineData("right-automatic", true)]
    [InlineData("right-automatic-painted", true)]
    [InlineData("left-automatic-translucent-bottom", true)]
    [InlineData("right-automatic-bold", false)]
    [InlineData("left-automatic-right-floor", false)]
    [InlineData("left-automatic-right-positive-floor", true)]
    [InlineData("left-automatic-right-positive-floor-automatic-major", false)]
    [InlineData("right-automatic-left-positive-floor", true)]
    [InlineData("right-automatic-left-floor-crossing", false)]
    [InlineData("right-automatic-minor-divisor", false)]
    [InlineData("right-automatic-fixed-left-minor", true)]
    [InlineData("left-automatic-fixed-right-minor-translucent-bottom", true)]
    [InlineData("left-automatic-minor-divisor", false)]
    public Task WorksheetAreaAndSecondaryLineKeepOneFixedZeroValueScale(string profile, bool supported)
        => AssertWorksheetAreaLineValueAxesAsync(profile, supported);

    private async Task AssertWorksheetAreaLineValueAxesAsync(string profile, bool supported)
    {
        var automaticPair = profile.StartsWith("automatic", StringComparison.Ordinal);
        var automaticLeft = automaticPair || profile.StartsWith("left-automatic", StringComparison.Ordinal);
        var automaticRight = automaticPair || profile.StartsWith("right-automatic", StringComparison.Ordinal);
        var twoPositiveFloors = profile.StartsWith("two-positive-floors", StringComparison.Ordinal);
        var automaticMinorFifths = profile == "two-positive-floors-right-automatic-minor-fifths-painted-right";
        var signedLeftWithFixedCompanion = profile.StartsWith("signed-left-fixed-", StringComparison.Ordinal);
        var signedRightWithFixedCompanion = profile is "fixed-positive-left-signed-right" or "fixed-zero-left-signed-right-painted"
            or "fixed-positive-left-signed-right-hidden-category-axis";
        var signed = signedLeftWithFixedCompanion || signedRightWithFixedCompanion || profile is "signed" or "signed-painted-right" or "signed-translucent-bottom"
            or "signed-wrong-crossing" or "signed-auto-major" or "signed-minor" or "signed-implicit-category-labels"
            or "signed-hidden-category-labels" or "signed-hidden-category-labels-painted-right"
            or "signed-hidden-category-axis" or "signed-reversed-hidden-category-labels"
            or "right-automatic-signed-painted" or "left-automatic-signed" or "right-automatic-signed-wrong-crossing"
            or "left-automatic-signed-hidden-axis" or "right-automatic-signed-minor-divisor";
        var hiddenSignedCategoryLabels = profile is "signed-hidden-category-labels" or "signed-hidden-category-labels-painted-right"
            or "signed-hidden-category-axis" or "signed-reversed-hidden-category-labels";
        var positiveLeft = twoPositiveFloors || profile is "right-automatic-left-positive-floor" or "right-automatic-left-floor-crossing"
            or "fixed-positive-left-signed-right" or "fixed-positive-left-signed-right-hidden-category-axis";
        var positiveRight = twoPositiveFloors || profile is "left-automatic-right-positive-floor" or "fixed-axes-right-positive-floor-translucent-bottom"
            or "left-automatic-right-positive-floor-automatic-major" || signedLeftWithFixedCompanion && profile != "signed-left-fixed-zero-right";
        var automaticMajorLeft = profile is "two-positive-floors-left-auto-major-painted-right" or "two-positive-floors-both-auto-major";
        var automaticMajorRight = profile is "two-positive-floors-automatic-major" or "two-positive-floors-right-minor-automatic-major"
            or "two-positive-floors-right-auto-major-translucent-bottom" or "two-positive-floors-both-auto-major"
            or "left-automatic-right-positive-floor-automatic-major" or "signed-auto-major" or "signed-left-fixed-positive-right-auto-major"
            || automaticMinorFifths;
        var minorLeft = profile is "fixed-painted-right-both-minor" or "right-automatic-fixed-left-minor" or "left-automatic-minor-divisor"
            or "two-positive-floors-both-minor-painted-right" || automaticMinorFifths;
        var minorRight = profile is "fixed-painted-right-both-minor" or "fixed-right-minor-translucent-bottom"
            or "fixed-right-minor-implicit-labels" or "right-automatic-minor-divisor"
            or "left-automatic-fixed-right-minor-translucent-bottom" or "left-automatic-minor-divisor"
            or "two-positive-floors-both-minor-painted-right" or "two-positive-floors-right-minor-translucent-bottom"
            or "two-positive-floors-right-minor-automatic-major" or "two-positive-floors-right-minor-wrong-crossing"
            or "two-positive-floors-right-minor-implicit-labels" or "signed-minor" or "right-automatic-signed-minor-divisor"
            or "signed-left-fixed-positive-right-minor-divisor" || automaticMinorFifths;
        var painted = profile is "fixed-painted-right" or "fixed-translucent-bottom" or "right-automatic-painted"
            or "fixed-painted-right-both-minor" or "fixed-right-minor-translucent-bottom"
            or "fixed-axes-right-positive-floor-translucent-bottom" or "right-automatic-left-positive-floor"
            or "left-automatic-fixed-right-minor-translucent-bottom" or "right-automatic-fixed-left-minor"
            or "left-automatic-translucent-bottom" or "right-automatic-bold" or "automatic-painted"
            or "automatic-translucent-bottom" or "automatic-bold" or "fixed-legend-height"
            or "two-positive-floors-painted-right" or "two-positive-floors-translucent-bottom" or "two-positive-floors-bold-right"
            or "two-positive-floors-both-minor-painted-right" or "two-positive-floors-right-minor-translucent-bottom"
            or "two-positive-floors-right-auto-major-translucent-bottom" or "two-positive-floors-left-auto-major-painted-right"
            or "signed-painted-right" or "signed-translucent-bottom" or "signed-hidden-category-labels-painted-right"
            or "right-automatic-signed-painted" or "signed-left-fixed-positive-right-painted" or "fixed-zero-left-signed-right-painted"
            || automaticMinorFifths;
        var bottom = profile.EndsWith("translucent-bottom", StringComparison.Ordinal);
        var usesLegend = painted || profile is "fixed-plain-right" or "automatic-plain";
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Area1/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var plot = Assert.Single(chart.Descendants(Chart + "plot-area"));
            SpreadsheetChartTests.StyleProperties(chart, plot, "AreaLinePlot").SetAttributeValue(Chart + "treat-empty-cells", "use-zero");
            var left = Assert.Single(plot.Elements(Chart + "axis"), node => (string?)node.Attribute(Chart + "dimension") == "y");
            left.SetAttributeValue(Chart + "name", "left");
            if (automaticLeft) { ConfigureScale(left, "AreaScale", null, null, null, "0", minorLeft ? "3" : null); }
            else { ConfigureScale(left, "AreaScale", signed && !signedRightWithFixedCompanion ? "-30" : positiveLeft ? "15" : "0", "100", automaticMajorLeft ? null : "25", null, minorLeft ? "2" : null); }
            if (signed || automaticMinorFifths)
            {
                var categoryAxis = Assert.Single(plot.Elements(Chart + "axis"), node => (string?)node.Attribute(Chart + "dimension") == "x");
                var categoryScale = SpreadsheetChartTests.StyleProperties(chart, categoryAxis, "SignedCategory");
                categoryScale.SetAttributeValue(Chart + "display-label", profile == "signed-implicit-category-labels"
                    ? null : hiddenSignedCategoryLabels ? "false" : "true");
                if (profile is "signed-hidden-category-axis" or "left-automatic-signed-hidden-axis" or "fixed-positive-left-signed-right-hidden-category-axis") { categoryScale.SetAttributeValue(Chart + "visible", "false"); }
                if (profile == "signed-reversed-hidden-category-labels") { categoryScale.SetAttributeValue(Chart + "reverse-direction", "true"); }
                if (profile is "signed-wrong-crossing" or "right-automatic-signed-wrong-crossing" or "signed-left-fixed-positive-right-wrong-crossing") { categoryScale.SetAttributeValue(Chart + "axis-position", "40"); }
            }
            if (profile is "right-automatic-left-floor-crossing" or "two-positive-floors-wrong-crossing" or "two-positive-floors-right-minor-wrong-crossing")
            {
                var categoryAxis = Assert.Single(plot.Elements(Chart + "axis"), node => (string?)node.Attribute(Chart + "dimension") == "x");
                SpreadsheetChartTests.StyleProperties(chart, categoryAxis, "FloorCategoryCross").SetAttributeValue(Chart + "axis-position", "40");
            }
            var right = new XElement(Chart + "axis", new XAttribute(Chart + "name", "right"), new XAttribute(Chart + "dimension", "y"));
            left.AddAfterSelf(right);
            if (automaticRight)
            {
                ConfigureScale(right, "LineScale", null, null, profile == "automatic-alternate-interval" ? "250" : null,
                    profile == "automatic-alternate-crossing" ? "start" : "end", minorRight ? "4" : null);
            }
            else
            {
                ConfigureScale(right, "LineScale", signed && !signedLeftWithFixedCompanion ? "-600" : positiveRight || profile.EndsWith("right-floor", StringComparison.Ordinal) ? "200" : "0",
                    "1000", automaticMajorRight ? null : "250", usesLegend || positiveRight || signed ? "end" : null,
                    automaticMinorFifths ? "5" : minorRight ? "4" : null);
            }
            var series = plot.Elements(Chart + "series").ToArray();
            Assert.Equal(2, series.Length);
            series[0].SetAttributeValue(Chart + "attached-axis", "left");
            series[1].SetAttributeValue(Chart + "attached-axis", profile == "wrong-axis" ? "left" : "right");
            series[1].SetAttributeValue(Chart + "class", "chart:line");
            var lineStyle = chart.Descendants(Style + "style").Single(e => (string?)e.Attribute(Style + "name") == "Second");
            Assert.Single(lineStyle.Elements(Style + "graphic-properties")).ReplaceWith(new XElement(Style + "graphic-properties",
                new XAttribute(Draw + "stroke", "solid"), new XAttribute(Svg + "stroke-color", "#9a3618")));
            var legend = Assert.Single(chart.Descendants(Chart + "legend"));
            if (usesLegend)
            {
                XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
                var paint = new XElement(Style + "graphic-properties", new XAttribute(Draw + "fill", painted ? "solid" : "none"),
                    new XAttribute(Draw + "stroke", painted ? "solid" : "none"));
                if (painted)
                {
                    paint.SetAttributeValue(Draw + "fill-color", "#efc14a");
                    paint.SetAttributeValue(Svg + "stroke-color", "#6c21aa");
                    paint.SetAttributeValue(Svg + "stroke-width", "0.055cm");
                    if (bottom) { paint.SetAttributeValue(Draw + "opacity", "37%"); }
                }
                var text = new XElement(Style + "text-properties", new XAttribute(fo + "font-size", "10pt"),
                    new XAttribute(Style + "font-size-asian", "10pt"), new XAttribute(Style + "font-size-complex", "10pt"));
                if (profile is "right-automatic-bold" or "automatic-bold" or "two-positive-floors-bold-right") { text.SetAttributeValue(fo + "font-weight", "bold"); }
                chart.Descendants(Style + "style").First().AddBeforeSelf(new XElement(Style + "style",
                    new XAttribute(Style + "name", "FixedAxesLegend"), new XAttribute(Style + "family", "chart"),
                    new XElement(Style + "chart-properties", new XAttribute(Chart + "auto-position", "true")), paint, text));
                legend.SetAttributeValue(Chart + "legend-position", bottom ? "bottom" : "end");
                legend.SetAttributeValue(Style + "legend-expansion", bottom ? "wide" : "high");
                legend.SetAttributeValue(Chart + "style-name", "FixedAxesLegend");
                legend.SetAttributeValue(Svg + "x", "10cm");
                legend.SetAttributeValue(Svg + "y", "3cm");
                if (profile == "fixed-legend-height") { legend.SetAttributeValue(Svg + "height", "2cm"); }
            }
            else { legend.Remove(); }
            SpreadsheetChartTests.Write(zip, part, chart);

            void ConfigureScale(XElement axis, string name, string? minimum, string? maximum, string? major, string? crossing, string? minorDivisor)
            {
                axis.SetAttributeValue(Chart + "style-name", null);
                var scale = SpreadsheetChartTests.StyleProperties(chart, axis, name);
                scale.SetAttributeValue(Chart + "minimum", minimum);
                scale.SetAttributeValue(Chart + "maximum", maximum);
                scale.SetAttributeValue(Chart + "interval-major", major);
                scale.SetAttributeValue(Chart + "axis-position", crossing);
                if ((minorLeft || minorRight || positiveLeft || positiveRight || signed)
                    && (profile is not ("fixed-right-minor-implicit-labels" or "two-positive-floors-right-minor-implicit-labels") || name != "LineScale"))
                {
                    scale.SetAttributeValue(Chart + "display-label", "true");
                }
                if (minorDivisor is not null)
                {
                    scale.SetAttributeValue(Chart + "interval-minor-divisor", minorDivisor);
                    scale.SetAttributeValue(Chart + "tick-marks-minor-outer", "true");
                }
            }
        }, Source);

        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (supported)
        {
            if (minorLeft || minorRight)
            {
                const string warning = "Changing the major spacing in the target can change the original minor-to-major ratio.";
                using var refused = new MemoryStream();
                var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                    SpreadsheetConversionTests.Convert(source, refused, budget, sink, CancellationToken.None));
                Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
                Assert.Contains(warning, Assert.Single(sink.Diagnostics).Message);
                Assert.Equal(0, budget.Current);
                source.Position = 0;
                sink = new SpreadsheetConversionTests.DiagnosticSink();
                await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
                if (automaticMinorFifths)
                {
                    Assert.Collection(sink.Diagnostics,
                        diagnostic => Assert.Contains(warning, diagnostic.Message),
                        diagnostic => Assert.Equal("The authored minor divisor of five is omitted. The target uses automatic minor spacing.", diagnostic.Message));
                }
                else { Assert.Contains(warning, Assert.Single(sink.Diagnostics).Message); }
            }
            else
            {
                await SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None);
                Assert.Empty(sink.Diagnostics);
            }
            await SpreadsheetFormulaTests.Validate(output);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
            var plot = Assert.Single(chart.Descendants(C + "plotArea"));
            var axes = plot.Elements(C + "valAx").ToArray();
            Assert.Equal(2, axes.Length);
            var categories = plot.Elements(C + "catAx").ToArray();
            Assert.Equal(2, categories.Length);
            Assert.Equal("1", (string?)categories[1].Element(C + "delete")?.Attribute("val"));
            if (signed)
            {
                Assert.Equal("0", (string?)categories[0].Element(C + "delete")?.Attribute("val"));
                Assert.Equal(hiddenSignedCategoryLabels ? "none" : "nextTo", (string?)categories[0].Element(C + "tickLblPos")?.Attribute("val"));
            }
            if (usesLegend)
            {
                var legend = Assert.Single(chart.Descendants(C + "legend"));
                Assert.Equal(bottom ? "b" : "r", (string?)legend.Element(C + "legendPos")?.Attribute("val"));
                Assert.Equal("0", (string?)legend.Element(C + "overlay")?.Attribute("val"));
                Assert.Empty(legend.Elements(C + "layout"));
                Assert.Equal("1000", (string?)Assert.Single(legend.Descendants(A + "defRPr")).Attribute("sz"));
                var paint = Assert.Single(legend.Elements(C + "spPr"));
                var outline = Assert.Single(paint.Elements(A + "ln"));
                if (painted)
                {
                    var fill = Assert.Single(Assert.Single(paint.Elements(A + "solidFill")).Elements(A + "srgbClr"));
                    Assert.Equal("EFC14A", (string?)fill.Attribute("val"));
                    Assert.Equal(bottom ? "37000" : null, (string?)fill.Element(A + "alpha")?.Attribute("val"));
                    var stroke = Assert.Single(Assert.Single(outline.Elements(A + "solidFill")).Elements(A + "srgbClr"));
                    Assert.Equal("6C21AA", (string?)stroke.Attribute("val"));
                    Assert.Equal("19800", (string?)outline.Attribute("w"));
                    Assert.Null(stroke.Element(A + "alpha"));
                }
                else
                {
                    Assert.Single(paint.Elements(A + "noFill"));
                    Assert.Single(outline.Elements(A + "noFill"));
                }
            }
            else { Assert.Empty(chart.Descendants(C + "legend")); }
            var column = 'B';
            foreach (var group in new[] { Assert.Single(plot.Elements(C + "areaChart")), Assert.Single(plot.Elements(C + "lineChart")) })
            {
                var j = column - 'B';
                var axis = axes[j];
                var cat = categories[j];
                Assert.Equal(new[] { (string?)cat.Element(C + "axId")?.Attribute("val"), (string?)axis.Element(C + "axId")?.Attribute("val") },
                    group.Elements(C + "axId").Select(n => (string?)n.Attribute("val")));
                var scale = Assert.Single(axis.Elements(C + "scaling"));
                if (j == 0 ? automaticLeft : automaticRight)
                {
                    Assert.Null(scale.Element(C + "min"));
                    Assert.Null(scale.Element(C + "max"));
                    Assert.Null(axis.Element(C + "majorUnit"));
                    Assert.Null(axis.Element(C + "minorUnit"));
                    if (j == 0 && !signed) { Assert.Equal("0", (string?)axis.Element(C + "crossesAt")?.Attribute("val")); }
                    else { Assert.Equal(j == 0 ? "autoZero" : "max", (string?)axis.Element(C + "crosses")?.Attribute("val")); }
                }
                else
                {
                    var expectedMinimum = j == 0
                        ? signed && !signedRightWithFixedCompanion ? "-30" : positiveLeft ? "15" : "0"
                        : signed && !signedLeftWithFixedCompanion ? "-600" : positiveRight ? "200" : "0";
                    Assert.Equal(expectedMinimum, (string?)scale.Element(C + "min")?.Attribute("val"));
                    Assert.Equal(j == 0 ? "100" : "1000", (string?)scale.Element(C + "max")?.Attribute("val"));
                    var expectedMajor = j == 0 ? (automaticMajorLeft ? null : "25") : (automaticMajorRight ? null : "250");
                    Assert.Equal(expectedMajor, (string?)axis.Element(C + "majorUnit")?.Attribute("val"));
                    var expectedMinor = j == 0 ? (minorLeft ? "12.5" : null) : (minorRight && !automaticMinorFifths ? "62.5" : null);
                    Assert.Equal(expectedMinor, (string?)axis.Element(C + "minorUnit")?.Attribute("val"));
                    if (expectedMinor is not null || automaticMinorFifths)
                    { Assert.Equal("out", (string?)axis.Element(C + "minorTickMark")?.Attribute("val")); }
                }
                Assert.Equal("midCat", (string?)axis.Element(C + "crossBetween")?.Attribute("val"));
                var series = Assert.Single(group.Elements(C + "ser"));
                Assert.Equal($"'Chart data'!${column}$2:${column}$4", (string?)series.Element(C + "val")?.Element(C + "numRef")?.Element(C + "f"));
                column++;
            }
        }
        else
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            var diagnostic = Assert.Single(sink.Diagnostics);
            Assert.Equal("Area1/content.xml", diagnostic.Part);
            var expected = profile switch
            {
                "wrong-axis" => "Mixed series",
                "fixed-legend-height" => "Unsupported XML attribute",
                "right-automatic-bold" or "automatic-bold" or "two-positive-floors-bold-right" => "This chart style property group is omitted",
                _ => "The chart has an unsupported additional axis"
            };
            Assert.StartsWith(expected, diagnostic.Message, StringComparison.Ordinal);

            source.Position = 0;
            output.SetLength(0);
            sink.Diagnostics.Clear();
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            Assert.Equal(2, zip.Entries.Count(entry => entry.FullName.StartsWith("xl/charts/chart", StringComparison.Ordinal)));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("bottom", "b", false)]
    [InlineData("end", "r", false)]
    [InlineData("end", "r", true)]
    public Task StandardAreaLegendOwnsPairedPaintAndKeepsLinkedSeries(string dock, string nativeDock, bool cachedGeometry)
        => AssertAreaLegendAsync(1, dock, nativeDock, cachedGeometry);

    [Theory]
    [InlineData(2, "bottom", "b", false)]
    [InlineData(2, "end", "r", false)]
    [InlineData(3, "bottom", "b", false)]
    [InlineData(3, "end", "r", false)]
    [InlineData(3, "end", "r", true)]
    public Task GroupedAreaLegendOwnsPairedPaintAndKeepsLinkedSeries(int index, string dock, string nativeDock, bool cachedGeometry)
        => AssertAreaLegendAsync(index, dock, nativeDock, cachedGeometry);

    private async Task AssertAreaLegendAsync(int index, string dock, string nativeDock, bool cachedGeometry)
    {
        using var source = await WithLegendPaintAsync(index, dock, (chart, plot, _) =>
        {
            if (!cachedGeometry) { return; }
            var properties = SpreadsheetChartTests.StyleProperties(chart, plot, "AutomaticAreaPlot");
            properties.SetAttributeValue(Chart + "auto-position", "true");
            properties.SetAttributeValue(Chart + "auto-size", "true");
            plot.AddFirst(new XElement(Chart + "coordinate-region", new XAttribute(Svg + "x", "2cm"),
                new XAttribute(Svg + "y", "1cm"), new XAttribute(Svg + "width", "8cm"), new XAttribute(Svg + "height", "4cm")));
        });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var target = SpreadsheetConversionTests.ReadXml(zip, $"xl/charts/chart{index}.xml");
        var legend = Assert.Single(target.Descendants(C + "legend"));
        Assert.Equal(nativeDock, (string?)legend.Element(C + "legendPos")?.Attribute("val"));
        Assert.Equal("0", (string?)legend.Element(C + "overlay")?.Attribute("val"));
        var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
        Assert.Equal("EDC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        var outline = Assert.IsType<XElement>(paint.Element(A + "ln"));
        Assert.Equal("6C21AA", (string?)outline.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("19080", (string?)outline.Attribute("w"));
        Assert.Equal("solid", (string?)outline.Element(A + "prstDash")?.Attribute("val"));
        Assert.Empty(target.Descendants(C + "manualLayout"));
        AssertOriginalChartsExceptLegend(zip, index, target);
    }

    [Theory]
    [InlineData(1, "manual", "Unsupported XML attribute.", "Unbound automatic chart styles are omitted.")]
    [InlineData(2, "manual", "Unsupported XML attribute.", "Unbound automatic chart styles are omitted.")]
    [InlineData(3, "3-D", "Unsupported XML attribute.", "Unsupported XML attribute.")]
    [InlineData(1, "wrong owner", "Chart stroke formatting requires", "Chart fill formatting requires")]
    public async Task ManualThreeDimensionalAndWrongOwnerAreaLegendsStayUnpainted(int index, string shape, string firstDiagnostic, string secondDiagnostic)
    {
        using var source = await WithLegendPaintAsync(index, "end", (chart, plot, legend) =>
        {
            if (shape == "manual")
            {
                plot.SetAttributeValue(Svg + "x", "2cm");
                plot.SetAttributeValue(Svg + "y", "1cm");
                plot.SetAttributeValue(Svg + "width", "8cm");
                plot.SetAttributeValue(Svg + "height", "4cm");
            }
            else if (shape == "3-D")
            {
                SpreadsheetChartTests.StyleProperties(chart, plot, "Plot")
                    .SetAttributeValue(Chart + "three-dimensional", "true");
            }
            else if (shape == "wrong owner")
            {
                plot.SetAttributeValue(Chart + "style-name", (string?)legend.Attribute(Chart + "style-name"));
                legend.SetAttributeValue(Chart + "style-name", null);
            }
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var strict = Assert.Single(sink.Diagnostics);
        Assert.Equal($"Area{index}/content.xml", strict.Part);
        Assert.StartsWith(firstDiagnostic, strict.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        if (shape == "3-D")
        {
            Assert.Contains("three-dimensional", strict.Message, StringComparison.Ordinal);
            Assert.Collection(sink.Diagnostics, first => Assert.Equal(strict.Message, first.Message),
                second =>
                {
                    Assert.StartsWith(secondDiagnostic, second.Message, StringComparison.Ordinal);
                    Assert.Contains("style-name", second.Message, StringComparison.Ordinal);
                },
                third => Assert.Equal("Unbound automatic chart styles are omitted.", third.Message));
        }
        else
        {
            Assert.Collection(sink.Diagnostics, first => Assert.Equal(strict.Message, first.Message),
                second => Assert.StartsWith(secondDiagnostic, second.Message, StringComparison.Ordinal));
        }
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var target = SpreadsheetConversionTests.ReadXml(zip, $"xl/charts/chart{index}.xml");
        Assert.Null(Assert.Single(target.Descendants(C + "legend")).Element(C + "spPr"));
        if (shape == "manual")
        {
            var layout = Assert.Single(target.Descendants(C + "layout"));
            Assert.NotNull(layout.Element(C + "manualLayout"));
            layout.Remove();
        }
        AssertOriginalChartsExceptLegend(zip, index, target);
    }

    private void AssertOriginalChartsExceptLegend(ZipArchive zip, int index, XDocument modified)
    {
        using var baseline = new ZipArchive(new MemoryStream(fixture.CopyOutput()), ZipArchiveMode.Read);
        Assert.Equal(baseline.Entries.Select(entry => entry.FullName), zip.Entries.Select(entry => entry.FullName));
        for (var i = 1; i <= 3; i++)
        {
            var part = $"xl/charts/chart{i}.xml";
            var before = SpreadsheetConversionTests.ReadXml(baseline, part);
            var after = i == index ? modified : SpreadsheetConversionTests.ReadXml(zip, part);
            if (i == index)
            {
                Assert.Single(before.Descendants(C + "legend")).Remove();
                Assert.Single(after.Descendants(C + "legend")).Remove();
            }
            Assert.True(XNode.DeepEquals(before, after), $"Area chart {i} must keep its original plot, series paint and all worksheet bindings.");
        }
    }

    private static Task<MemoryStream> WithLegendPaintAsync(int index, string dock, Action<XDocument, XElement, XElement> edit)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            var part = $"Area{index}/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var plot = Assert.Single(chart.Descendants(Chart + "plot-area"));
            var legend = Assert.Single(chart.Descendants(Chart + "legend"));
            legend.SetAttributeValue(Chart + "legend-position", dock);
            var properties = SpreadsheetChartTests.StyleProperties(chart, legend, "LegendPaint");
            properties.ReplaceWith(new XElement(Style + "graphic-properties",
                new XAttribute(Draw + "fill", "solid"), new XAttribute(Draw + "fill-color", "#edc14a"),
                new XAttribute(Draw + "stroke", "solid"), new XAttribute(Svg + "stroke-color", "#6c21aa"),
                new XAttribute(Svg + "stroke-width", "0.053cm")));
            edit(chart, plot, legend);
            SpreadsheetChartTests.Write(zip, part, chart);
        }, Source);

    [Theory]
    [InlineData("grouping", "stacked", "The chart plot layout differs.")]
    [InlineData("crossBetween", "between", "The chart plot layout differs.")]
    [InlineData("dispBlanksAs", "gap", "The chart blank-cell policy differs.")]
    [InlineData("alpha", "30000", "The chart series paint differs.")]
    public Task AreaPresentationMutationsFailOnlyLayout(string localName, string value, string message)
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart1.xml",
            chart => chart.Descendants().First(e => e.Name.LocalName == localName).SetAttributeValue("val", value),
            "layout", message);

    [Fact]
    public Task AReboundAreaSeriesFailsOnlyBindings()
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart1.xml",
            chart => chart.Descendants(C + "val").First().Descendants(C + "f").Single().Value = "'Chart data'!$C$2:$C$4",
            "bindings", "The live chart values reference differs.");

    [Fact]
    public async Task OverlappingAreaGapsAndExplicitDefaultOrientationRemainLive()
    {
        using var source = await ChangePlotStyleAsync("treat-empty-cells", "leave-gap", unstacked: true);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart2.xml");
        Assert.Equal("gap", (string?)chart.Descendants(C + "dispBlanksAs").Single().Attribute("val"));
        Assert.Equal("standard", (string?)chart.Descendants(C + "grouping").Single().Attribute("val"));
    }

    [Theory]
    [InlineData("treat-empty-cells", "ignore", "An area chart cannot span empty cells.")]
    [InlineData("treat-empty-cells", "leave-gap", "A stacked area chart uses zero for empty cells in XLSX.")]
    [InlineData("vertical", "true", "A rotated area chart uses horizontal categories in XLSX.")]
    public async Task AreaFallbackRequiresLossPermissionAndKeepsLiveSeries(string name, string value, string message)
    {
        using var source = await ChangePlotStyleAsync(name, value, unstacked: false);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
    }

    private static Task<MemoryStream> ChangePlotStyleAsync(string name, string value, bool unstacked)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Area2/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var plot = chart.Descendants(Style + "style").Single(e => (string?)e.Attribute(Style + "name") == "Plot");
            var properties = plot.Elements(Style + "chart-properties").Single();
            if (unstacked)
            {
                properties.SetAttributeValue(Chart + "stacked", "false");
                properties.SetAttributeValue(Chart + "vertical", "false");
            }
            properties.SetAttributeValue(Chart + name, value);
            SpreadsheetChartTests.Write(zip, part, chart);
        }, Source);
}

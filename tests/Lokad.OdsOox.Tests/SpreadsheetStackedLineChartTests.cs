using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetStackedLineChartFixture() : SemanticFeatureFixture("stacked-line-charts.ods.xml",
    "features/stacked-line-charts-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetStackedLineChartTests(SpreadsheetStackedLineChartFixture fixture)
    : IClassFixture<SpreadsheetStackedLineChartFixture>
{
    private const string Source = "stacked-line-charts.ods.xml";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    [Theory]
    [InlineData(1, "bottom", "b")]
    [InlineData(1, "end", "r")]
    [InlineData(2, "bottom", "b")]
    [InlineData(2, "end", "r")]
    public async Task AutomaticGroupedLegendKeepsPairedPaintAndOriginalChart(int index, string dock, string nativeDock)
    {
        using var source = await WithLegendAsync(index, dock, (_, _, _, _) => { });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        using var baseline = new ZipArchive(new MemoryStream(fixture.CopyOutput()), ZipArchiveMode.Read);
        Assert.Equal(baseline.Entries.Select(e => e.FullName), zip.Entries.Select(e => e.FullName));
        for (var i = 1; i <= 2; i++)
        {
            var part = $"xl/charts/chart{i}.xml";
            var original = SpreadsheetConversionTests.ReadXml(baseline, part);
            var actual = SpreadsheetConversionTests.ReadXml(zip, part);
            if (i == index)
            {
                var legend = Assert.Single(actual.Descendants(C + "legend"));
                Assert.Equal(nativeDock, (string?)legend.Element(C + "legendPos")?.Attribute("val"));
                Assert.Equal("0", (string?)legend.Element(C + "overlay")?.Attribute("val"));
                var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
                Assert.Equal("EDC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
                var outline = Assert.IsType<XElement>(paint.Element(A + "ln"));
                Assert.Equal("6C21AA", (string?)outline.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
                Assert.Equal("19080", (string?)outline.Attribute("w"));
                Assert.Equal("solid", (string?)outline.Element(A + "prstDash")?.Attribute("val"));
                Assert.Single(original.Descendants(C + "legend")).Remove();
                legend.Remove();
            }
            Assert.True(XNode.DeepEquals(original, actual), $"Line chart {i} must keep its plot, series paint and worksheet bindings.");
        }
    }

    [Theory]
    [InlineData("manual", "style-name")]
    [InlineData("gap", "style-name")]
    [InlineData("3-D", "three-dimensional")]
    [InlineData("wrong owner", "Chart stroke formatting requires")]
    [InlineData("fill only", "style-name")]
    public async Task GroupedLegendKeepsLossBoundaries(string shape, string diagnostic)
    {
        using var source = await WithLegendAsync(2, "end", (chart, plot, legend, graphic) =>
        {
            var plotProperties = SpreadsheetChartTests.StyleProperties(chart, plot, "Plot");
            switch (shape)
            {
                case "manual":
                    plot.SetAttributeValue(Svg + "x", "2cm");
                    plot.SetAttributeValue(Svg + "y", "1cm");
                    plot.SetAttributeValue(Svg + "width", "8cm");
                    plot.SetAttributeValue(Svg + "height", "4cm");
                    break;
                case "gap": plotProperties.SetAttributeValue(Chart + "treat-empty-cells", "leave-gap"); break;
                case "3-D": plotProperties.SetAttributeValue(Chart + "three-dimensional", "true"); break;
                case "wrong owner":
                    var legendStyle = graphic.Parent!;
                    graphic.Remove();
                    plotProperties.Parent!.Add(graphic);
                    legendStyle.Remove();
                    legend.SetAttributeValue(Chart + "style-name", null);
                    break;
                case "fill only":
                    graphic.SetAttributeValue(Draw + "stroke", "none");
                    graphic.SetAttributeValue(Svg + "stroke-color", null);
                    graphic.SetAttributeValue(Svg + "stroke-width", null);
                    break;
            }
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var strict = Assert.Single(sink.Diagnostics);
        Assert.Contains(diagnostic, strict.Message, StringComparison.Ordinal);
        Assert.Equal("Line2/content.xml", strict.Part);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var fallback = shape switch
        {
            "gap" => new[] { "A stacked line chart uses zero for empty cells in XLSX.", "Unbound automatic chart styles are omitted." },
            "3-D" => new[] { "Unsupported XML attribute.", "Unbound automatic chart styles are omitted." },
            "wrong owner" => new[] { "Chart fill formatting requires" },
            _ => new[] { "Unbound automatic chart styles are omitted." },
        };
        Assert.Equal(strict.Message, sink.Diagnostics[0].Message);
        Assert.Equal(fallback.Length + 1, sink.Diagnostics.Count);
        for (var i = 0; i < fallback.Length; i++)
        { Assert.StartsWith(fallback[i], sink.Diagnostics[i + 1].Message, StringComparison.Ordinal); }
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart2.xml");
        Assert.Null(Assert.Single(chart.Descendants(C + "legend")).Element(C + "spPr"));
        Assert.Equal("percentStacked", (string?)Assert.Single(chart.Descendants(C + "grouping")).Attribute("val"));
        Assert.Equal("zero", (string?)Assert.Single(chart.Descendants(C + "dispBlanksAs")).Attribute("val"));
        if (shape == "manual") { Assert.Single(chart.Descendants(C + "manualLayout")); }
    }

    private static Task<MemoryStream> WithLegendAsync(int index, string dock, Action<XDocument, XElement, XElement, XElement> edit)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            var part = $"Line{index}/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var plot = Assert.Single(chart.Descendants(Chart + "plot-area"));
            var legend = Assert.Single(chart.Descendants(Chart + "legend"));
            legend.SetAttributeValue(Chart + "legend-position", dock);
            var graphic = new XElement(Style + "graphic-properties",
                new XAttribute(Draw + "fill", "solid"), new XAttribute(Draw + "fill-color", "#edc14a"),
                new XAttribute(Draw + "stroke", "solid"), new XAttribute(Svg + "stroke-color", "#6c21aa"),
                new XAttribute(Svg + "stroke-width", "0.053cm"));
            SpreadsheetChartTests.StyleProperties(chart, legend, "LegendPaint").ReplaceWith(graphic);
            edit(chart, plot, legend, graphic);
            SpreadsheetChartTests.Write(zip, part, chart);
        }, Source);

    [Theory]
    [InlineData("grouping", "standard", "The chart plot layout differs.")]
    [InlineData("dispBlanksAs", "gap", "The chart blank-cell policy differs.")]
    public Task ChangingTheNativeLineStackFailsOnlyLayout(string field, string value, string message)
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart2.xml",
            chart => chart.Descendants(C + field).Single().SetAttributeValue("val", value), "layout", message);

    [Theory]
    [InlineData("treat-empty-cells", null, "A stacked line chart uses zero for empty cells in XLSX.")]
    [InlineData("treat-empty-cells", "leave-gap", "A stacked line chart uses zero for empty cells in XLSX.")]
    [InlineData("treat-empty-cells", "ignore", "A stacked line chart uses zero for empty cells in XLSX.")]
    [InlineData("vertical", "true", "A rotated line chart uses horizontal categories in XLSX.")]
    public Task StackFallbackRequiresLossPermissionAndKeepsLiveSeries(string attribute, string? value, string message)
        => CheckLossAsync(chart => chart.Descendants(Style + "style").Single(element => (string?)element.Attribute(Style + "name") == "Plot")
            .Element(Style + "chart-properties")!.SetAttributeValue(Chart + attribute, value), message);

    [Theory]
    [InlineData("regression-curve", "regression-type", "linear", "Chart trendlines require an unstacked Cartesian plot.")]
    [InlineData("error-indicator", "error-category", "constant", "This plot or axis has no qualified error-bar mapping.")]
    public Task StackedLineSeriesStatisticsRequireLossPermission(string element, string attribute, string value, string message)
        => CheckLossAsync(chart =>
        {
            chart.Descendants(Style + "style").First().AddAfterSelf(
                new XElement(Style + "style", new XAttribute(Style + "name", "Statistic"), new XAttribute(Style + "family", "chart"),
                    new XElement(Style + "chart-properties", new XAttribute(Chart + attribute, value))));
            var statistic = new XElement(Chart + element, new XAttribute(Chart + "style-name", "Statistic"));
            if (element == "error-indicator") { statistic.SetAttributeValue(Chart + "dimension", "y"); }
            chart.Descendants(Chart + "series").First().Add(statistic);
        }, message);

    private async Task CheckLossAsync(Action<XDocument> change, string message)
    {
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Line1/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            change(chart);
            SpreadsheetChartTests.Write(zip, part, chart);
        }, Source);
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
}

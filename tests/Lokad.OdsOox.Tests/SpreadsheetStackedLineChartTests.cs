using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetStackedLineChartFixture() : SemanticFeatureFixture("stacked-line-charts.ods.xml",
    "features/stacked-line-charts-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetStackedLineChartTests(SpreadsheetStackedLineChartFixture fixture)
    : IClassFixture<SpreadsheetStackedLineChartFixture>
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    [Theory]
    [InlineData("grouping", "standard", "The chart plot layout differs.")]
    [InlineData("dispBlanksAs", "gap", "The chart blank-cell policy differs.")]
    public Task ChangingTheNativeLineStackFailsOnlyLayout(string field, string value, string message)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/charts/chart2.xml";
                var chart = SpreadsheetConversionTests.ReadXml(zip, part);
                chart.Descendants(C + field).Single().SetAttributeValue("val", value);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/changed.xml", "chart", chart);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.Empty(ContentExpectations.Check(path, expected, "bindings"));
            Assert.Equal(message, Assert.Single(ContentExpectations.Check(path, expected, "layout")));
        });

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
        }, "stacked-line-charts.ods.xml");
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

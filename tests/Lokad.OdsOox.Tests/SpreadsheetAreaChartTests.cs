using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAreaChartFixture() : SemanticFeatureFixture("live-area-charts.ods.xml",
    "features/live-area-charts-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetAreaChartTests(SpreadsheetAreaChartFixture fixture) : IClassFixture<SpreadsheetAreaChartFixture>
{
    private const string Source = "live-area-charts.ods.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    [Theory]
    [InlineData("grouping", "stacked", "The chart plot layout differs.")]
    [InlineData("crossBetween", "between", "The chart plot layout differs.")]
    [InlineData("dispBlanksAs", "gap", "The chart blank-cell policy differs.")]
    [InlineData("alpha", "30000", "The chart series paint differs.")]
    public Task AreaPresentationMutationsFailOnlyLayout(string localName, string value, string message)
        => ChangeLiveChart(chart => chart.Descendants().First(e => e.Name.LocalName == localName).SetAttributeValue("val", value),
            "layout", "bindings", message);

    [Fact]
    public Task AReboundAreaSeriesFailsOnlyBindings()
        => ChangeLiveChart(chart => chart.Descendants(C + "val").First().Descendants(C + "f").Single().Value = "'Chart data'!$C$2:$C$4",
            "bindings", "layout", "The live chart values reference differs.");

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

    private Task ChangeLiveChart(Action<XDocument> change, string damagedIntent, string survivingIntent, string message)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/charts/chart1.xml";
                var chart = SpreadsheetConversionTests.ReadXml(zip, part);
                change(chart);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/changed.xml", "chart", chart);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.Empty(ContentExpectations.Check(path, expected, survivingIntent));
            Assert.Equal(message, Assert.Single(ContentExpectations.Check(path, expected, damagedIntent)));
        });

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

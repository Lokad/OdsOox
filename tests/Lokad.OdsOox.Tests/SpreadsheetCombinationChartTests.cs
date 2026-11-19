using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetCombinationChartFixture() : SemanticFeatureFixture("live-column-line-chart.ods.xml",
    "features/live-column-line-chart-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetStackedColumnLineChartFixture() : SemanticFeatureFixture("stacked-column-line-chart.ods.xml",
    "features/stacked-column-line-chart-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetCombinationChartTests(SpreadsheetCombinationChartFixture fixture,
    SpreadsheetStackedColumnLineChartFixture stacked) : IClassFixture<SpreadsheetCombinationChartFixture>,
    IClassFixture<SpreadsheetStackedColumnLineChartFixture>
{
    private const string Source = "live-column-line-chart.ods.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    [Fact]
    public Task AlteredLineGroupingFailsOnlyLayout()
        => ChangeLiveChart(chart => chart.Descendants(C + "lineChart").Single().Element(C + "grouping")!.SetAttributeValue("val", "stacked"),
            "layout", "bindings", "The chart plot layout differs.");

    [Fact]
    public Task ReboundLineSeriesFailsOnlyBindings()
        => ChangeLiveChart(chart => chart.Descendants(C + "lineChart").Single().Descendants(C + "val").Last()
                .Descendants(C + "f").Single().Value = "'Chart data'!$B$2:$B$4",
            "bindings", "layout", "The live chart values reference differs.");

    [Fact]
    public Task UnstackingTheColumnsFailsOnlyLayout()
        => ChangeLiveChart(stacked, chart => chart.Descendants(C + "barChart").Single().Element(C + "grouping")!.SetAttributeValue("val", "clustered"),
            "layout", "bindings", "The chart plot layout differs.");

    [Fact]
    public Task InvertingNegativeColumnPaintFailsOnlyLayout()
        => ChangeLiveChart(chart => chart.Descendants(C + "invertIfNegative").Single().SetAttributeValue("val", "1"),
            "layout", "bindings", "The chart plot layout differs.");

    [Theory]
    [InlineData("vertical")]
    [InlineData("percentage")]
    [InlineData("attached-axis")]
    [InlineData("order")]
    public async Task UnqualifiedCombinationsRequireLossPermission(string change)
    {
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Chart1/content.xml";
            var definition = SpreadsheetConversionTests.ReadXml(zip, part);
            var series = definition.Descendants(Chart + "series").ToArray();
            if (change == "attached-axis")
            {
                series[1].SetAttributeValue(Chart + "attached-axis", "other");
            }
            else if (change == "order")
            {
                series[2].AddAfterSelf(new XElement(series[0]));
                series[0].Remove();
            }
            else
            {
                var plot = definition.Descendants(Style + "style").First(element => (string?)element.Attribute(Style + "name") == "Plot");
                plot.Element(Style + "chart-properties")!.SetAttributeValue(Chart + change, "true");
            }
            SpreadsheetChartTests.Write(zip, part, definition);
        }, Source);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == "Chart1/content.xml" &&
            diagnostic.Message.Contains(change == "attached-axis" ? "explicit alternate axes" : "clustered or stacked columns followed by lines",
                StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var target = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.DoesNotContain(target.Entries, entry => entry.FullName.StartsWith("xl/charts/", StringComparison.Ordinal));
    }

    private Task ChangeLiveChart(Action<XDocument> change, string damagedIntent, string survivingIntent, string message)
        => ChangeLiveChart(fixture, change, damagedIntent, survivingIntent, message);

    internal static Task ChangeLiveChart(SemanticFeatureFixture fixture, Action<XDocument> change, string damagedIntent, string survivingIntent, string message)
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
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetRadarChartFixture() : SemanticFeatureFixture("live-radar-charts.ods.xml",
    "features/live-radar-charts-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetRadarChartTests(SpreadsheetRadarChartFixture fixture) : IClassFixture<SpreadsheetRadarChartFixture>
{
    private const string Source = "live-radar-charts.ods.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";

    [Theory]
    [InlineData(1, "radarStyle", "standard", "The chart plot layout differs.")]
    [InlineData(2, "symbol", "plus", "The chart markers differ.")]
    [InlineData(3, "catAx", "minMax", "The chart axis direction differs.")]
    [InlineData(3, "valAx", "minMax", "The chart axis direction differs.")]
    public Task RadarPresentationMutationsFailOnlyLayout(int chart, string element, string value, string message)
        => ChangeLiveChart(chart, document =>
        {
            var field = document.Descendants(C + element).First();
            if (element is "catAx" or "valAx") { field = field.Descendants(C + "orientation").Single(); }
            field.SetAttributeValue("val", value);
        }, "layout", "bindings", message);

    [Fact]
    public Task AReboundRadarSeriesFailsOnlyBindings()
        => ChangeLiveChart(2, chart => chart.Descendants(C + "val").First().Descendants(C + "f").Single().Value = "'Scores'!$C$2:$C$5",
            "bindings", "layout", "The live chart values reference differs.");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutMatchingSpokesOnlyLossyConversionCanOmitTheRadarChart(bool removeCategories)
    {
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Radar1/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            if (removeCategories) { chart.Descendants(OdfChart + "categories").Single().Remove(); }
            else { chart.Descendants(OdfChart + "series").First().SetAttributeValue(OdfChart + "values-cell-range-address", "Scores.B2:B4"); }
            SpreadsheetChartTests.Write(zip, part, chart);
        }, Source);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("A radar chart requires one category range and equally sized worksheet series.",
            Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(3, zip.Entries.Count(entry => entry.FullName.StartsWith("xl/charts/", StringComparison.Ordinal)));
    }

    private Task ChangeLiveChart(int index, Action<XDocument> change, string damagedIntent, string survivingIntent, string message)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = $"xl/charts/chart{index}.xml";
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

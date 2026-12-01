using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetSecondaryAxisChartFixture() : SemanticFeatureFixture("secondary-column-line-chart.ods.xml",
    "features/secondary-column-line-chart-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetSecondaryAxisChartTests(SpreadsheetSecondaryAxisChartFixture fixture)
    : IClassFixture<SpreadsheetSecondaryAxisChartFixture>
{
    private const string Source = "secondary-column-line-chart.ods.xml";
    private static readonly XNamespace NativeChart = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    [Fact]
    public Task SecondaryLineOnThePrimaryScaleFailsOnlyLayout()
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart1.xml", chart =>
        {
            var groups = chart.Descendants(NativeChart + "lineChart").ToArray();
            groups[1].Elements(NativeChart + "axId").Remove();
            groups[1].Add(groups[0].Elements(NativeChart + "axId").Select(axis => new XElement(axis)));
        }, "layout", "The chart plot layout differs.");

    [Fact]
    public Task AlteringTheSecondaryScaleFailsOnlyLayout()
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart1.xml", chart =>
        {
            chart.Descendants(NativeChart + "valAx").Last().Descendants(NativeChart + "max").Single().SetAttributeValue("val", 1600);
        }, "layout", "The chart plot layout differs.");

    [Fact]
    public async Task ExplicitHiddenCategoryMirrorProducesTheSameLiveChart()
    {
        using var source = await WithExtraCategoryAxisAsync(false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
    }

    [Fact]
    public async Task SecondaryLinesShareTheLiveHierarchyAndKeepTheIndependentScale()
    {
        using var source = await AlterChartAsync(document =>
            SetCategoryRange(document, "'Chart data'.A2:B4"));
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(NativeChart + "plotArea"));
        var columns = Assert.Single(plot.Elements(NativeChart + "barChart"));
        var lines = plot.Elements(NativeChart + "lineChart").ToArray();
        Assert.Equal(2, lines.Length);
        Assert.Equal(new[] { "1", "2" }, AxisIds(columns));
        Assert.Equal(AxisIds(columns), AxisIds(lines[0]));
        Assert.Equal(new[] { "3", "4" }, AxisIds(lines[1]));
        var categoryAxes = plot.Elements(NativeChart + "catAx").ToArray();
        Assert.Equal(new[] { "1", "3" }, categoryAxes.Select(axis => Value(axis, "axId")));
        Assert.Equal(new[] { "0", "1" }, categoryAxes.Select(axis => Value(axis, "delete")));
        Assert.Equal("none", Value(categoryAxes[1], "tickLblPos"));
        Assert.All(categoryAxes, axis => Assert.Equal("0", Value(axis, "noMultiLvlLbl")));
        var valueAxes = plot.Elements(NativeChart + "valAx").ToArray();
        Assert.Equal(new[] { "2", "4" }, valueAxes.Select(axis => Value(axis, "axId")));
        Assert.Equal(new[] { "l", "r" }, valueAxes.Select(axis => Value(axis, "axPos")));
        Assert.Equal(new[] { "5", "250" }, valueAxes.Select(axis => Value(axis, "majorUnit")));
        Assert.Equal(new[] { "20", "1500" }, valueAxes.Select(axis => Value(Assert.Single(axis.Elements(NativeChart + "scaling")), "max")));
        Assert.Equal(new[] { "0", "500" }, valueAxes.Select(axis => Value(Assert.Single(axis.Elements(NativeChart + "scaling")), "min")));
        Assert.Equal("max", Value(valueAxes[1], "crosses"));
        var series = plot.Descendants(NativeChart + "ser").ToArray();
        Assert.Equal(3, series.Length);
        Assert.Equal(new[] { "'Chart data'!$B$2:$B$4", "'Chart data'!$D$2:$D$4", "'Chart data'!$C$2:$C$4" },
            series.Select(item => item.Element(NativeChart + "val")?.Element(NativeChart + "numRef")?.Element(NativeChart + "f")?.Value));
        Assert.All(series, item =>
        {
            var categories = Assert.Single(item.Elements(NativeChart + "cat"));
            var reference = Assert.Single(categories.Elements());
            Assert.Equal(NativeChart + "multiLvlStrRef", reference.Name);
            Assert.Equal("'Chart data'!$A$2:$B$4", reference.Element(NativeChart + "f")?.Value);
        });

        static string? Value(XElement node, string key) => (string?)node.Element(NativeChart + key)?.Attribute("val");
        static string?[] AxisIds(XElement node) => node.Elements(NativeChart + "axId").Select(axis => (string?)axis.Attribute("val")).ToArray();
    }

    [Fact]
    public async Task HiddenSecondaryAxisCannotUseDifferentHierarchicalCategories()
    {
        using var source = await AlterChartAsync(document =>
        {
            SetCategoryRange(document, "'Chart data'.A2:B4");
            var mirror = AddCategoryMirror(document, false);
            Assert.Single(mirror.Elements(Chart + "categories")).SetAttributeValue(Table + "cell-range-address", "'Chart data'.B2:C4");
        });
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("must be hidden and share the primary categories and direction", failure.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SecondaryAxisDefaultsToTheRightWithHiddenTickLabels()
    {
        using var source = await AlterChartAsync(document =>
        {
            var index = document.Descendants(Style + "style").Single(style => (string?)style.Attribute(Style + "name") == "Index");
            var properties = index.Element(Style + "chart-properties")!;
            properties.SetAttributeValue(Chart + "axis-position", null);
            properties.SetAttributeValue(Chart + "display-label", null);
        });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var secondAxis = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml").Descendants(NativeChart + "valAx").Last();
        Assert.Equal("max", (string?)secondAxis.Element(NativeChart + "crosses")?.Attribute("val"));
        Assert.Equal("none", (string?)secondAxis.Element(NativeChart + "tickLblPos")?.Attribute("val"));
        Assert.Equal("0", (string?)secondAxis.Element(NativeChart + "delete")?.Attribute("val"));
    }

    [Fact]
    public async Task VisibleIndependentCategoryAxisRequiresLossPermission()
    {
        using var source = await WithExtraCategoryAxisAsync(true);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == "Chart1/content.xml" &&
            diagnostic.Message.Contains("secondary category axis must be hidden", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("xl/charts/", StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
    }

    private static Task<MemoryStream> WithExtraCategoryAxisAsync(bool visible)
        => AlterChartAsync(document => AddCategoryMirror(document, visible));

    private static void SetCategoryRange(XDocument document, string range)
        => document.Descendants(Chart + "categories").Single().SetAttributeValue(Table + "cell-range-address", range);

    private static XElement AddCategoryMirror(XDocument document, bool visible)
    {
        document.Descendants(Style + "style").First().AddBeforeSelf(
            new XElement(Style + "style", new XAttribute(Style + "name", "SecondaryCategory"), new XAttribute(Style + "family", "chart"),
                new XElement(Style + "chart-properties", new XAttribute(Chart + "visible", visible))));
        var x = document.Descendants(Chart + "axis").First();
        var mirror = new XElement(x);
        mirror.SetAttributeValue(Chart + "name", "Extra categories");
        mirror.SetAttributeValue(Chart + "style-name", "SecondaryCategory");
        x.AddAfterSelf(mirror);
        return mirror;
    }

    private static Task<MemoryStream> AlterChartAsync(Action<XDocument> change) => SpreadsheetChartTests.AlterAsync(zip =>
    {
        const string part = "Chart1/content.xml";
        var document = SpreadsheetConversionTests.ReadXml(zip, part);
        change(document);
        SpreadsheetChartTests.Write(zip, part, document);
    }, Source);
}

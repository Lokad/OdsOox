using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetTrendlineTests(SpreadsheetScatterChartFixture fixture) : IClassFixture<SpreadsheetScatterChartFixture>
{
    private const string Source = "live-scatter-charts.ods.xml";
    private const string Embedded = "Trial/content.xml";
    private const string Native = "xl/charts/chart1.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";

    [Theory]
    [InlineData(0, "intercept", "2")]
    [InlineData(0, "dispEq", "0")]
    [InlineData(1, "dispEq", null)]
    [InlineData(1, "order", "3")]
    [InlineData(2, "period", "3")]
    public Task TrendlineChangesAffectOnlyTheLiveChartLayout(int index, string child, string? value)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var document = SpreadsheetConversionTests.ReadXml(zip, Native);
                var curve = document.Descendants(C + "trendline").ElementAt(index);
                var property = Assert.IsType<XElement>(curve.Element(C + child));
                if (value is null) { property.Remove(); }
                else { property.SetAttributeValue("val", value); }
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", Native,
                    "xl/charts/selected.xml", "chart", document);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.Empty(ContentExpectations.Check(path, expected, "bindings"));
            Assert.Equal("The chart trendlines differ.", Assert.Single(ContentExpectations.Check(path, expected, "layout")));
        });

    [Theory]
    [InlineData("QuadraticFit", "regression-max-degree", "7", "degrees two through six", 5)]
    [InlineData("MeanFit", "regression-period", "100000000000000000000000", "smaller than the series", 5)]
    [InlineData("MeanFit", "regression-period", "3", "smaller than the series", 5)]
    [InlineData("MeanFit", "regression-moving-type", "averaged-abscissa", "placement has no native selector", 6)]
    public async Task UnsupportedRegressionSettingsRequireLossPermission(string style, string attribute, string value,
        string message, int remaining)
    {
        using var input = await AlterScatterAsync(doc => Properties(doc, style).SetAttributeValue(Chart + attribute, value));
        using var target = await QualifyFallbackAsync(input, message);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read);
        var plot = SpreadsheetConversionTests.ReadXml(zip, Native);
        Assert.Equal(remaining, plot.Descendants(C + "trendline").Count());
        Assert.Equal("'XY data'!$B$2:$B$4", plot.Descendants(C + "yVal").First().Descendants(C + "f").Single().Value);
    }

    [Fact]
    public async Task CustomEquationOmissionDoesNotEnableAutomaticDisplay()
    {
        using var input = await AlterScatterAsync(doc =>
        {
            var equation = doc.Descendants(Chart + "equation").First();
            equation.SetAttributeValue(Chart + "automatic-content", "false");
            equation.Add(new XElement(XName.Get("p", "urn:oasis:names:tc:opendocument:xmlns:text:1.0"), "Known relation"));
        });
        using var target = await QualifyFallbackAsync(input, "custom chart trendline equation caption");
        using var zip = new ZipArchive(target, ZipArchiveMode.Read);
        var line = SpreadsheetConversionTests.ReadXml(zip, Native).Descendants(C + "trendline").First();
        Assert.Equal("0", (string?)line.Element(C + "dispEq")?.Attribute("val"));
        Assert.Equal("0", (string?)line.Element(C + "dispRSqr")?.Attribute("val"));
        Assert.NotNull(line.Element(C + "intercept"));
    }

    [Fact]
    public async Task XYForecastDistancesStayIndependentOfTheInterceptAndEquation()
    {
        XNamespace extension = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
        using var input = await AlterScatterAsync(doc =>
        {
            var fit = Properties(doc, "LinearFit");
            fit.SetAttributeValue(extension + "regression-extrapolate-forward", " 0.75 ");
            fit.SetAttributeValue(extension + "regression-extrapolate-backward", "1.25");
            // Without a paragraph, ODF uses automatic caption content even with this flag cleared.
            doc.Descendants(Chart + "equation").First().SetAttributeValue(Chart + "automatic-content", "0");
        });
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var line = SpreadsheetConversionTests.ReadXml(zip, Native).Descendants(C + "trendline").First();
        Assert.Equal(0.75, (double?)line.Element(C + "forward")?.Attribute("val"));
        Assert.Equal(1.25, (double?)line.Element(C + "backward")?.Attribute("val"));
        Assert.Equal(0, (double?)line.Element(C + "intercept")?.Attribute("val"));
        Assert.Equal("1", (string?)line.Element(C + "dispEq")?.Attribute("val"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClusteredColumnFitsStayLiveAndStackedColumnFitsRequireLoss(bool stacked)
    {
        const string part = "Quarterly results/content.xml";
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var series = doc.Descendants(Chart + "series").First();
            var plot = doc.Descendants(Chart + "plot-area").Single();
            doc.Root!.AddFirst(new XElement(Office + "automatic-styles", Definition("Fit", "regression-type", "linear"),
                Definition("Grouping", "stacked", stacked ? "true" : "false")));
            plot.SetAttributeValue(Chart + "style-name", "Grouping");
            series.AddFirst(new XElement(Chart + "regression-curve", new XAttribute(Chart + "style-name", "Fit")));
            SpreadsheetChartTests.Write(zip, part, doc);
        });
        using var native = stacked ? await QualifyFallbackAsync(input, "require an unstacked Cartesian plot")
            : await SpreadsheetFormulaTests.Convert(input);
        if (!stacked) { await SpreadsheetFormulaTests.Validate(native); }
        using var target = new ZipArchive(native, ZipArchiveMode.Read);
        var series = SpreadsheetConversionTests.ReadXml(target, Native).Descendants(C + "ser").First();
        Assert.Equal(stacked ? null : "linear", (string?)series.Element(C + "trendline")?.Element(C + "trendlineType")?.Attribute("val"));
        Assert.Equal("'Chart data'!$B$2:$B$4", series.Element(C + "val")?.Descendants(C + "f").Single().Value);
    }

    private static async Task<MemoryStream> QualifyFallbackAsync(MemoryStream input, string message)
    {
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        return new MemoryStream(output.ToArray(), writable: false);
    }

    private static Task<MemoryStream> AlterScatterAsync(Action<XDocument> edit) => SpreadsheetChartTests.AlterAsync(zip =>
    {
        var chart = SpreadsheetConversionTests.ReadXml(zip, Embedded);
        edit(chart);
        SpreadsheetChartTests.Write(zip, Embedded, chart);
    }, Source);

    private static XElement Properties(XDocument chart, string name) => chart.Descendants(Style + "style")
        .Single(element => (string?)element.Attribute(Style + "name") == name).Element(Style + "chart-properties")!;

    private static XElement Definition(string name, string attribute, string value) => new(Style + "style",
        new XAttribute(Style + "name", name), new XAttribute(Style + "family", "chart"),
        new XElement(Style + "chart-properties", new XAttribute(Chart + attribute, value)));
}

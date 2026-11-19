using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPlotLayoutTests(SpreadsheetDoughnutChartFixture fixture) : IClassFixture<SpreadsheetDoughnutChartFixture>
{
    private const string Source = "live-doughnut-charts.ods.xml";
    private const string Part = "ForecastRing/content.xml";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    [Theory]
    [InlineData("true", "true")]
    [InlineData("true", null)]
    [InlineData(null, "true")]
    [InlineData(null, null)]
    public async Task AutomaticLayoutKeepsTheSameDrawingAndChart(string? position, string? size)
    {
        using var input = await AlterLayoutAsync((props, plot, region) =>
        {
            SetFlags(props, position, size);
            foreach (var rectangle in new[] { plot, region })
            {
                rectangle.SetAttributeValue(Svg + "x", position is null ? null : "-5cm");
                rectangle.SetAttributeValue(Svg + "y", position is null ? null : "3cm");
                rectangle.SetAttributeValue(Svg + "width", size is null ? null : "30cm");
                rectangle.SetAttributeValue(Svg + "height", size is null ? null : "20cm");
            }
            if (position is null && size is null) { region.Remove(); }
        });
        using var output = await SpreadsheetFormulaTests.Convert(input);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
    }

    [Theory]
    [InlineData("true", "false", false, "sizing")]
    [InlineData("true", null, true, "sizing")]
    [InlineData(null, "true", true, "positioning")]
    [InlineData("false", "true", false, "positioning")]
    public async Task ManualGeometryRequiresPermissionEvenWhenTheOtherDimensionIsAutomatic(string? position, string? size,
        bool keepRegion, string warning)
    {
        using var input = await AlterLayoutAsync((props, plot, region) =>
        {
            SetFlags(props, position, size);
            plot.Attributes().Where(attribute => attribute.Name.Namespace == Svg).Remove();
            if (!keepRegion) { region.Remove(); }
        });
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);

        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        var diagnostic = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Part, diagnostic.Part);
        Assert.Contains("Manual chart plot " + warning, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("auto-position")]
    [InlineData("auto-size")]
    public async Task MalformedPlotFlagsFail(string property)
    {
        using var input = await AlterLayoutAsync((props, _, _) => props.SetAttributeValue(Chart + property, "yes"));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task DuplicateCoordinateRegionsFail()
    {
        using var input = await AlterLayoutAsync((_, _, region) => region.AddAfterSelf(new XElement(region)));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task ContentInsideAnAutomaticCoordinateRegionFails()
    {
        using var input = await AlterLayoutAsync((_, _, region) => region.Add(new XElement(Chart + "title")));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task UnknownCoordinateRegionAttributesRetainTheLossPolicy()
    {
        using var input = await AlterLayoutAsync((_, _, region) => region.SetAttributeValue(Chart + "custom-layout", "value"));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    private static void SetFlags(XElement props, string? position, string? size)
    {
        props.SetAttributeValue(Chart + "auto-position", position);
        props.SetAttributeValue(Chart + "auto-size", size);
    }

    private static Task<MemoryStream> AlterLayoutAsync(Action<XElement, XElement, XElement> alter)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, Part);
            var props = document.Descendants(Style + "chart-properties").Single();
            var plot = document.Descendants(Chart + "plot-area").Single();
            alter(props, plot, plot.Elements(Chart + "coordinate-region").Single());
            SpreadsheetChartTests.Write(zip, Part, document);
        }, Source);
}

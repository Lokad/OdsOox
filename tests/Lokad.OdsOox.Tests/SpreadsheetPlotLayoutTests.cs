using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPlotLayoutTests(SpreadsheetDoughnutChartFixture fixture) : IClassFixture<SpreadsheetDoughnutChartFixture>
{
    private const string Source = "live-doughnut-charts.ods.xml";
    private const string Part = "ForecastRing/content.xml";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace NativeChart = "http://schemas.openxmlformats.org/drawingml/2006/chart";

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
        await AssertAutomaticFallbackAsync(input, "Manual chart plot " + warning);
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

    [Fact]
    public async Task OuterRectangleUsesChartViewportAndPhysicalUnits()
    {
        using var input = await AlterLayoutAsync((props, plot, region) =>
        {
            SetFlags(props, "false", "false");
            plot.Parent!.SetAttributeValue(Svg + "width", "4in");
            plot.Parent.SetAttributeValue(Svg + "height", "5.08cm");
            region.Remove();
            plot.SetAttributeValue(Svg + "x", "6pc");
            plot.SetAttributeValue(Svg + "y", "18pt");
            plot.SetAttributeValue(Svg + "width", "30.48mm");
            plot.SetAttributeValue(Svg + "height", "1in");
        });
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart2.xml");
        var layout = Assert.Single(chart.Descendants(NativeChart + "manualLayout"));
        Assert.Equal("outer", (string?)layout.Element(NativeChart + "layoutTarget")?.Attribute("val"));
        Assert.Equal([0.25, 0.125, 0.3, 0.5], layout.Elements().Skip(5).Select(element => (double)element.Attribute("val")!));
    }

    [Theory]
    [InlineData(false, "width", null)]
    [InlineData(false, "width", "0cm")]
    [InlineData(false, "x", "9cm")]
    [InlineData(false, "x", "-1cm")]
    [InlineData(true, "height", null)]
    public async Task UnrepresentableManualRectanglesFallBackWithADiagnostic(bool viewport, string attribute, string? value)
    {
        using var input = await AlterLayoutAsync((props, plot, region) =>
        {
            SetFlags(props, "false", "false");
            (viewport ? plot.Parent! : region).SetAttributeValue(Svg + attribute, value);
            // The overridden outer bounds cannot fill gaps in the coordinate-region.
            plot.SetAttributeValue(Svg + "width", "4cm");
        });
        await AssertAutomaticFallbackAsync(input, "requires a complete rectangle");
    }

    [Theory]
    [InlineData("x", "0.25")]
    [InlineData("layoutTarget", "outer")]
    public Task ManualRectangleChangesOnlyTheLayoutIntent(string property, string replacement) => fixture.WithCopyAsync((path, expected) =>
    {
        const string part = "xl/charts/chart1.xml";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            chart.Descendants(NativeChart + "manualLayout").Single().Element(NativeChart + property)!.SetAttributeValue("val", replacement);
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/layout.xml", "chart", chart);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "bindings"));
        Assert.Contains("The manual chart plot rectangle differs.", ContentExpectations.Check(path, expected, "layout"));
    });

    private async Task AssertAutomaticFallbackAsync(MemoryStream input, string message)
    {
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        var diagnostic = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Part, diagnostic.Part);
        Assert.Contains(message, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
        Assert.Equal(0, budget.Current);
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

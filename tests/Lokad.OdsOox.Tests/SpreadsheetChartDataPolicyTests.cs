using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetChartDataPolicyTests(SpreadsheetLineChartFixture fixture) : IClassFixture<SpreadsheetLineChartFixture>
{
    private const string LineSource = "live-line-charts.ods.xml";
    private const string LinePart = "LabeledLine/content.xml";
    private const string ChartPart = "xl/charts/chart1.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    [Theory]
    [InlineData("plotVisOnly", "0", "hidden-cell policy")]
    [InlineData("dispBlanksAs", "span", "blank-cell policy")]
    [InlineData("srgbClr", "FF0000", "plot layout")]
    public Task DataPoliciesAndStrokeFailLayoutIndependentlyOfCellsAndRanges(string element, string value, string difference)
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string part = "xl/charts/chart2.xml";
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var chart = SpreadsheetConversionTests.ReadXml(zip, part);
                chart.Descendants().First(node => node.Name.LocalName == element).SetAttributeValue("val", value);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/changed.xml", "chart", chart);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Contains(difference, Assert.Single(ContentExpectations.Check(path, expected, "layout")), StringComparison.Ordinal);
            Assert.Empty(ContentExpectations.Check(path, expected, "bindings"));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        });

    [Theory]
    [InlineData(false, null, null, "0", "gap")]
    [InlineData(false, "true", "ignore", "0", "span")]
    [InlineData(false, "false", "use-zero", "1", "zero")]
    [InlineData(true, null, null, "0", "span")]
    [InlineData(true, "0", "leave-gap", "1", "gap")]
    [InlineData(true, "1", "use-zero", "0", "zero")]
    public async Task ConnectedChartsPreserveTheTwoIndependentSourcePolicies(bool scatter, string? hidden, string? blanks,
        string visibleOnly, string nativeBlanks)
    {
        using var input = await WithPolicyAsync(scatter ? "live-scatter-charts.ods.xml" : LineSource,
            scatter ? "Trial/content.xml" : LinePart, "plot-area", hidden, blanks);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, ChartPart);
        Assert.Equal(visibleOnly, Value(chart, "plotVisOnly"));
        Assert.Equal(nativeBlanks, Value(chart, "dispBlanksAs"));
    }

    [Theory]
    [InlineData("live-column-charts.ods.xml", "Quarterly results/content.xml", "plot-area", "use-zero", "treat-empty-cells", "1")]
    [InlineData("live-pie-charts.ods.xml", "RegionalPie/content.xml", "plot-area", "ignore", "treat-empty-cells", "1")]
    [InlineData(LineSource, LinePart, "axis", "ignore", "plot style", "0")]
    public async Task UnsupportedPolicyWarnsWithoutDroppingTheChartOrItsRange(string source, string part, string placement, string blanks,
        string message, string visibleOnly)
    {
        using var input = await WithPolicyAsync(source, part, placement, "false", blanks);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);

        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Contains(message, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, ChartPart);
        Assert.Equal(visibleOnly, Value(chart, "plotVisOnly"));
        Assert.Equal("gap", Value(chart, "dispBlanksAs") ?? "gap");
        Assert.NotEmpty(chart.Descendants(C + "val").Elements(C + "numRef").Elements(C + "f"));
    }

    [Theory]
    [InlineData("yes", null, "include-hidden-cells")]
    [InlineData(null, "span", "treat-empty-cells")]
    public async Task MalformedChartPolicyFailsUnderBothModes(string? hidden, string? blanks, string property)
    {
        using var input = await WithPolicyAsync(LineSource, LinePart, "plot-area", hidden, blanks);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            using var output = new MemoryStream();
            var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                input, output, new(policy), budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
            Assert.Contains(property, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        }
    }

    private static string? Value(XDocument chart, string name) => (string?)chart.Descendants(C + name).SingleOrDefault()?.Attribute("val");

    private static Task<MemoryStream> WithPolicyAsync(string source, string part, string placement, string? hidden, string? blanks)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            if (hidden is null && blanks is null) { return; }
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            var root = document.Root ?? throw new InvalidDataException();
            var properties = new XElement(Style + "chart-properties");
            properties.SetAttributeValue(OdfChart + "include-hidden-cells", hidden);
            properties.SetAttributeValue(OdfChart + "treat-empty-cells", blanks);
            root.AddFirst(new XElement(root.Name.Namespace + "automatic-styles", new XElement(Style + "style",
                new XAttribute(Style + "name", "PlotPolicy"), new XAttribute(Style + "family", "chart"), properties)));
            document.Descendants(OdfChart + placement).First().SetAttributeValue(OdfChart + "style-name", "PlotPolicy");
            SpreadsheetChartTests.Write(zip, part, document);
        }, source);
}

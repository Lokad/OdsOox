using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetBarPlotFixture() : SemanticFeatureFixture(SpreadsheetBarPlotTests.Source,
    "features/live-bar-plots-expectations.json", ["content", "bindings", "layout"]) { }

public sealed class SpreadsheetBarPlotTests(SpreadsheetBarPlotFixture fixture) : IClassFixture<SpreadsheetBarPlotFixture>
{
    internal const string Source = "live-bar-plots.ods.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    [Theory]
    [InlineData("barDir", "val", "col")]
    [InlineData("grouping", "val", "stacked")]
    [InlineData("overlap", "val", "0")]
    [InlineData("numFmt", "formatCode", "0.0")]
    [InlineData("axPos", "val", "r")]
    [InlineData("srgbClr", "val", "FF0000")]
    public Task ChangedBarPresentationFailsOnlyChartLayout(string element, string attribute, string value)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/charts/chart3.xml";
                var chart = SpreadsheetConversionTests.ReadXml(zip, part);
                chart.Descendants().First(node => node.Name.LocalName == element).SetAttributeValue(attribute, value);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/changed.xml", "chart", chart);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.Empty(ContentExpectations.Check(path, expected, "bindings"));
            Assert.Equal("The chart plot layout differs.", Assert.Single(ContentExpectations.Check(path, expected, "layout")));
        });

    [Theory]
    [InlineData("vertical")]
    [InlineData("stacked")]
    [InlineData("percentage")]
    public async Task MalformedPlotBooleansFailUnderBothPolicies(string name)
    {
        using var source = await AlterPlotAsync((_, properties) => properties.SetAttributeValue(OdfChart + name, "yes"));
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            source.Position = 0;
            using var output = new MemoryStream();
            var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                source, output, new(policy), budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Contains(name, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("unbound", "Unbound", "col")]
    [InlineData("missing", "no qualified local automatic style", "col")]
    [InlineData("hole-size", "hole size", "bar")]
    [InlineData("three-dimensional", "three-dimensional", "bar")]
    public async Task UnrepresentablePlotPropertiesRequireDiagnosedLoss(string condition, string diagnostic, string orientation)
    {
        using var source = await AlterPlotAsync((plot, properties) =>
        {
            if (condition == "unbound") { plot.Attribute(OdfChart + "style-name")?.Remove(); }
            else if (condition == "missing")
            {
                plot.SetAttributeValue(OdfChart + "style-name", "Absent");
                properties.Parent?.Remove();
            }
            else { properties.SetAttributeValue(OdfChart + condition, condition == "hole-size" ? "50%" : "true"); }
        });
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var failed = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, failed, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        using var output = new MemoryStream();
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Contains(diagnostic, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(orientation, (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml")
            .Descendants(C + "barDir").Single().Attribute("val"));
    }

    private static Task<MemoryStream> AlterPlotAsync(Action<XElement, XElement> change)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "content.xml";
            var content = SpreadsheetConversionTests.ReadXml(zip, part);
            change(content.Descendants(OdfChart + "plot-area").First(), content.Descendants(Style + "chart-properties").First());
            SpreadsheetChartTests.Write(zip, part, content);
        }, Source);
}

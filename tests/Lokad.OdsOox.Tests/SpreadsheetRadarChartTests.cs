using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetRadarChartFixture() : SemanticFeatureFixture("live-radar-charts.ods.xml",
    "features/live-radar-charts-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetRadarChartTests(SpreadsheetRadarChartFixture fixture) : IClassFixture<SpreadsheetRadarChartFixture>
{
    private const string Source = "live-radar-charts.ods.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    [Theory]
    [InlineData(1, "bottom", "b")]
    [InlineData(1, "end", "r")]
    [InlineData(3, "bottom", "b")]
    [InlineData(3, "end", "r")]
    [InlineData(4, "bottom", "b")]
    [InlineData(4, "end", "r")]
    public async Task AutomaticRadarLegendKeepsPairedPaintAndOriginalChart(int index, string position, string nativePosition)
    {
        using var source = await WithLegendAsync(index, position, (_, _, _, _) => { });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read);
        using var baseline = new ZipArchive(new MemoryStream(fixture.CopyOutput()), ZipArchiveMode.Read);
        Assert.Equal(baseline.Entries.Select(e => e.FullName), package.Entries.Select(e => e.FullName));
        for (var i = 1; i <= 4; i++)
        {
            var part = $"xl/charts/chart{i}.xml";
            var original = SpreadsheetConversionTests.ReadXml(baseline, part);
            var actual = SpreadsheetConversionTests.ReadXml(package, part);
            if (i == index)
            {
                var legend = Assert.Single(actual.Descendants(C + "legend"));
                Assert.Equal(nativePosition, (string?)legend.Element(C + "legendPos")?.Attribute("val"));
                Assert.Equal("0", (string?)legend.Element(C + "overlay")?.Attribute("val"));
                var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
                Assert.Equal("EDC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
                var outline = Assert.IsType<XElement>(paint.Element(A + "ln"));
                Assert.Equal("6C21AA", (string?)outline.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
                Assert.Equal("19080", (string?)outline.Attribute("w"));
                legend.Remove();
            }
            Assert.True(XNode.DeepEquals(original, actual), $"Radar chart {i} must keep its axes, series and worksheet references.");
        }
    }

    [Theory]
    [InlineData(1, "manual", "style-name")]
    [InlineData(1, "3-D", "three-dimensional")]
    [InlineData(2, "marked", "style-name")]
    [InlineData(4, "mixed series", "style-name")]
    [InlineData(4, "point override", "style-name")]
    [InlineData(4, "manual", "style-name")]
    [InlineData(3, "zero", "style-name")]
    [InlineData(3, "stacked", "style-name")]
    [InlineData(3, "wrong owner", "Chart stroke formatting requires")]
    [InlineData(4, "wrong owner", "Chart stroke formatting requires")]
    public async Task RadarLegendLeavesUnqualifiedPaintOnTheLossPath(int index, string mutation, string firstDiagnostic)
    {
        using var source = await WithLegendAsync(index, "end", (chart, plot, legend, paint) =>
        {
            switch (mutation)
            {
                case "manual":
                    plot.SetAttributeValue(Svg + "x", "2cm");
                    plot.SetAttributeValue(Svg + "y", "1cm");
                    plot.SetAttributeValue(Svg + "width", "8cm");
                    plot.SetAttributeValue(Svg + "height", "4cm");
                    break;
                case "3-D":
                    SpreadsheetChartTests.StyleProperties(chart, plot, "Plot").SetAttributeValue(OdfChart + "three-dimensional", "true");
                    break;
                case "zero":
                    SpreadsheetChartTests.StyleProperties(chart, plot, "Plot").SetAttributeValue(OdfChart + "treat-empty-cells", "use-zero");
                    break;
                case "stacked":
                    SpreadsheetChartTests.StyleProperties(chart, plot, "Plot").SetAttributeValue(OdfChart + "stacked", "true");
                    break;
                case "mixed series":
                    var series = Assert.IsType<XElement>(plot.Elements(OdfChart + "series").FirstOrDefault());
                    var style = SpreadsheetChartTests.StyleProperties(chart, series, "Marked").Parent!;
                    style.Element(style.Name.Namespace + "graphic-properties")!.SetAttributeValue(Draw + "stroke", "solid");
                    break;
                case "point override":
                    var point = new XElement(OdfChart + "data-point");
                    plot.Elements(OdfChart + "series").First().Add(point);
                    var properties = SpreadsheetChartTests.StyleProperties(chart, point, "Point");
                    properties.SetAttributeValue(OdfChart + "symbol-type", "named-symbol");
                    properties.SetAttributeValue(OdfChart + "symbol-name", "circle");
                    break;
                case "wrong owner":
                    var legendStyle = paint.Parent!;
                    paint.Remove();
                    SpreadsheetChartTests.StyleProperties(chart, plot, "Plot").Parent!.Add(paint);
                    legendStyle.Remove();
                    legend.SetAttributeValue(OdfChart + "style-name", null);
                    break;
            }
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var refusal = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, refusal.Failure);
        var strict = Assert.Single(sink.Diagnostics);
        Assert.Contains(firstDiagnostic, strict.Message, StringComparison.Ordinal);
        Assert.Equal($"Radar{index}/content.xml", strict.Part);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(strict.Message, sink.Diagnostics[0].Message);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read);
        var actual = SpreadsheetConversionTests.ReadXml(package, $"xl/charts/chart{index}.xml");
        Assert.Null(Assert.Single(actual.Descendants(C + "legend")).Element(C + "spPr"));
        Assert.Equal(mutation == "zero" ? "zero" : "gap", (string?)Assert.Single(actual.Descendants(C + "dispBlanksAs")).Attribute("val"));
        Assert.Equal(mutation == "manual", actual.Descendants(C + "manualLayout").Any());
    }

    private static Task<MemoryStream> WithLegendAsync(int index, string position, Action<XDocument, XElement, XElement, XElement> edit)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            var part = $"Radar{index}/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var plot = Assert.Single(chart.Descendants(OdfChart + "plot-area"));
            var legend = new XElement(OdfChart + "legend", new XAttribute(OdfChart + "legend-position", position));
            plot.AddBeforeSelf(legend);
            var properties = SpreadsheetChartTests.StyleProperties(chart, legend, "LegendPaint");
            var graphic = new XElement(properties.Name.Namespace + "graphic-properties",
                new XAttribute(Draw + "fill", "solid"), new XAttribute(Draw + "fill-color", "#edc14a"),
                new XAttribute(Draw + "stroke", "solid"), new XAttribute(Svg + "stroke-color", "#6c21aa"),
                new XAttribute(Svg + "stroke-width", "0.053cm"));
            properties.ReplaceWith(graphic);
            edit(chart, plot, legend, graphic);
            SpreadsheetChartTests.Write(zip, part, chart);
        }, Source);

    [Theory]
    [InlineData(1, "radarStyle", "standard", "The chart plot layout differs.")]
    [InlineData(2, "symbol", "plus", "The chart markers differ.")]
    [InlineData(3, "catAx", "minMax", "The chart axis direction differs.")]
    [InlineData(3, "valAx", "minMax", "The chart axis direction differs.")]
    public Task RadarPresentationMutationsFailOnlyLayout(int chart, string element, string value, string message)
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, $"xl/charts/chart{chart}.xml", document =>
        {
            var field = document.Descendants(C + element).First();
            if (element is "catAx" or "valAx") { field = field.Descendants(C + "orientation").Single(); }
            field.SetAttributeValue("val", value);
        }, "layout", message);

    [Fact]
    public Task AReboundRadarSeriesFailsOnlyBindings()
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart2.xml",
            chart => chart.Descendants(C + "val").First().Descendants(C + "f").Single().Value = "'Scores'!$C$2:$C$5",
            "bindings", "The live chart values reference differs.");

    [Theory]
    [InlineData(2, "use-zero", "zero")]
    [InlineData(3, "ignore", "span")]
    public async Task NondefaultRadarBlankPoliciesPreserveWorksheetBindings(int index, string policy, string nativePolicy)
    {
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var part = $"Radar{index}/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            chart.Descendants(office + "automatic-styles").Single().Add(
                new XElement(style + "style", new XAttribute(style + "name", "Blanks"), new XAttribute(style + "family", "chart"),
                    new XElement(style + "chart-properties", new XAttribute(OdfChart + "treat-empty-cells", policy))));
            chart.Descendants(OdfChart + "plot-area").Single().SetAttributeValue(OdfChart + "style-name", "Blanks");
            SpreadsheetChartTests.Write(zip, part, chart);
        }, Source);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chartPart = SpreadsheetConversionTests.ReadXml(package, $"xl/charts/chart{index}.xml");
        Assert.Equal(nativePolicy, (string?)chartPart.Descendants(C + "dispBlanksAs").Single().Attribute("val"));
        Assert.Equal("'Scores'!$B$2:$B$5", chartPart.Descendants(C + "val").First().Descendants(C + "f").Single().Value);
    }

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
}

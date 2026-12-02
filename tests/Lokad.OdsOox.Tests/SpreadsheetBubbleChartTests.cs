using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetBubbleChartFixture() : SemanticFeatureFixture("live-bubble-charts.ods.xml",
    "features/live-bubble-charts-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetBubbleChartTests(SpreadsheetBubbleChartFixture fixture) : IClassFixture<SpreadsheetBubbleChartFixture>
{
    private const string Source = "live-bubble-charts.ods.xml";
    private const string OdsChart = "Bubbles/content.xml";
    private const string XlsxChart = "xl/charts/chart1.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    [Theory]
    [InlineData("bottom", "b", false)]
    [InlineData("end", "r", false)]
    [InlineData("end", "r", true)]
    public async Task BubbleLegendOwnsPairedPaintAndKeepsLinkedCoordinatesSizesAndNames(string dock, string nativeDock, bool cachedGeometry)
    {
        using var source = await WithLegendPaintAsync(dock, (chart, plot, _) =>
        {
            if (!cachedGeometry) { return; }
            var properties = SpreadsheetChartTests.StyleProperties(chart, plot, "AutomaticBubblePlot");
            properties.SetAttributeValue(Chart + "auto-position", "true");
            properties.SetAttributeValue(Chart + "auto-size", "true");
            plot.AddFirst(new XElement(Chart + "coordinate-region", new XAttribute(Svg + "x", "2cm"),
                new XAttribute(Svg + "y", "1cm"), new XAttribute(Svg + "width", "8cm"), new XAttribute(Svg + "height", "6cm")));
        });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var target = SpreadsheetConversionTests.ReadXml(zip, XlsxChart);
        var legend = Assert.Single(target.Descendants(C + "legend"));
        Assert.Equal(nativeDock, (string?)legend.Element(C + "legendPos")?.Attribute("val"));
        var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
        Assert.Equal("EDC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        var outline = Assert.IsType<XElement>(paint.Element(A + "ln"));
        Assert.Equal("6C21AA", (string?)outline.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("19080", (string?)outline.Attribute("w"));
        Assert.Equal("solid", (string?)outline.Element(A + "prstDash")?.Attribute("val"));
        Assert.Equal("0", (string?)legend.Element(C + "overlay")?.Attribute("val"));
        Assert.Empty(target.Descendants(C + "manualLayout"));
        AssertOriginalPlotAndBindings(zip, target);
    }

    [Theory]
    [InlineData(false, "Unsupported XML attribute.", "Unbound automatic chart styles are omitted.")]
    [InlineData(true, "Chart stroke formatting requires", "Chart fill formatting requires")]
    public async Task ManualPlotOrWrongStyleOwnerLeavesBubbleLegendUnpainted(bool paintOnPlot, string firstDiagnostic, string secondDiagnostic)
    {
        using var source = await WithLegendPaintAsync("bottom", (_, plot, legend) =>
        {
            if (paintOnPlot)
            {
                plot.SetAttributeValue(Chart + "style-name", (string?)legend.Attribute(Chart + "style-name"));
                legend.SetAttributeValue(Chart + "style-name", null);
            }
            else
            {
                plot.SetAttributeValue(Svg + "x", "2cm");
                plot.SetAttributeValue(Svg + "y", "1cm");
                plot.SetAttributeValue(Svg + "width", "8cm");
                plot.SetAttributeValue(Svg + "height", "6cm");
            }
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var strict = Assert.Single(sink.Diagnostics);
        Assert.Equal(OdsChart, strict.Part);
        Assert.StartsWith(firstDiagnostic, strict.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Collection(sink.Diagnostics, first => Assert.Equal(strict.Message, first.Message),
            second => Assert.StartsWith(secondDiagnostic, second.Message, StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var target = SpreadsheetConversionTests.ReadXml(zip, XlsxChart);
        Assert.Null(Assert.Single(target.Descendants(C + "legend")).Element(C + "spPr"));
        if (!paintOnPlot)
        {
            var layout = Assert.Single(target.Descendants(C + "layout"));
            Assert.NotNull(layout.Element(C + "manualLayout"));
            layout.Remove();
        }
        AssertOriginalPlotAndBindings(zip, target);
    }

    private void AssertOriginalPlotAndBindings(ZipArchive output, XDocument target)
    {
        using var baseline = new ZipArchive(new MemoryStream(fixture.CopyOutput()), ZipArchiveMode.Read);
        Assert.Equal(baseline.Entries.Select(entry => entry.FullName), output.Entries.Select(entry => entry.FullName));
        var original = SpreadsheetConversionTests.ReadXml(baseline, XlsxChart);
        Assert.Single(target.Descendants(C + "legend")).Remove();
        Assert.True(XNode.DeepEquals(original, target), "The chart, worksheet bindings, and area and negative-size policies must match the unpainted fixture.");
    }

    private static Task<MemoryStream> WithLegendPaintAsync(string dock, Action<XDocument, XElement, XElement> change)
        => AlterChartAsync(chart =>
        {
            var plot = Assert.Single(chart.Descendants(Chart + "plot-area"));
            var legend = new XElement(Chart + "legend", new XAttribute(Chart + "legend-position", dock));
            plot.AddBeforeSelf(legend);
            var properties = SpreadsheetChartTests.StyleProperties(chart, legend, "LegendPaint");
            properties.ReplaceWith(new XElement(properties.Name.Namespace + "graphic-properties",
                new XAttribute(Draw + "fill", "solid"), new XAttribute(Draw + "fill-color", "#edc14a"),
                new XAttribute(Draw + "stroke", "solid"), new XAttribute(Svg + "stroke-color", "#6c21aa"),
                new XAttribute(Svg + "stroke-width", "0.053cm")));
            change(chart, plot, legend);
        });

    [Theory]
    [InlineData("xVal", "x")]
    [InlineData("yVal", "values")]
    [InlineData("bubbleSize", "sizes")]
    public Task RebindingOneSeriesRangeFailsOnlyBindings(string element, string property)
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, XlsxChart,
            chart => chart.Descendants(C + element).Last().Descendants(C + "f").Single().Value = "'Scores'!$H$2:$H$5",
            "bindings", $"The live chart {property} reference differs.");

    [Theory]
    [InlineData("showNegBubbles", "1")]
    [InlineData("invertIfNegative", "1")]
    [InlineData("sizeRepresents", "w")]
    public Task ChangingTheAreaOrNegativeSizePolicyFailsOnlyLayout(string element, string value)
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, XlsxChart,
            chart => chart.Descendants(C + element).First().SetAttributeValue("val", value),
            "layout", "The chart plot layout differs.");

    [Theory]
    [InlineData(0, 1, null)]
    [InlineData(1, 0, "Scores.D2:E5")]
    [InlineData(2, 1, "Scores.F2:F4")]
    public async Task MissingInvalidAndMismatchedDomainsCannotInventABinding(int series, int domain, string? range)
    {
        using var source = await AlterChartAsync(chart =>
        {
            var address = chart.Descendants(Chart + "series").ElementAt(series).Elements(Chart + "domain").ElementAt(domain);
            if (range is null) { address.Remove(); }
            else { address.SetAttributeValue(Table + "cell-range-address", range); }
        });
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("equally sized worksheet ranges for X, Y and size", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(zip.GetEntry(XlsxChart));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet1.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
    }

    [Fact]
    public async Task ASizeRangeOnAnAbsentSheetIsInvalidEvenWithLossPermission()
    {
        using var source = await AlterChartAsync(chart => chart.Descendants(Chart + "series").Last()
            .SetAttributeValue(Chart + "values-cell-range-address", "Absent.A2:A5"));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.InvalidInput);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("series", "data-label-number", "value", "Bubble chart data labels are omitted.")]
    [InlineData("plot-area", "treat-empty-cells", "use-zero", "This plot has no qualified mapping for the chart treat-empty-cells policy.")]
    public async Task LossyPresentationFallbackKeepsAllWorksheetBindings(string element, string property, string value, string message)
    {
        using var source = await AlterChartAsync(chart =>
        {
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
            var styled = chart.Descendants(Chart + element).First();
            var name = (string?)styled.Attribute(Chart + "style-name");
            var styles = chart.Descendants(office + "automatic-styles").Single();
            var nativeStyle = styles.Elements(style + "style").SingleOrDefault(item => (string?)item.Attribute(style + "name") == name);
            if (nativeStyle is null)
            {
                nativeStyle = new XElement(style + "style", new XAttribute(style + "name", "Plot"), new XAttribute(style + "family", "chart"));
                styles.Add(nativeStyle);
                styled.SetAttributeValue(Chart + "style-name", "Plot");
            }
            nativeStyle.AddFirst(new XElement(style + "chart-properties", new XAttribute(Chart + property, value)));
        });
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

    [Theory]
    [InlineData("$Scores.$A$2:$A$5", false)]
    [InlineData("Scores.F2:F5", true)]
    public async Task CategoriesNeverReplaceNumericBubbleDomains(string categories, bool distinct)
    {
        using var source = await AlterChartAsync(chart => chart.Descendants(Chart + "axis").First()
            .Add(new XElement(Chart + "categories", new XAttribute(Table + "cell-range-address", categories))));
        if (distinct)
        {
            await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
            source.Position = 0;
        }
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output,
            new(distinct ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        if (distinct) { Assert.Contains("separate category labels are omitted", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
        else { Assert.Empty(sink.Diagnostics); }
        Assert.Equal(0, budget.Current);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
    }

    private static Task<MemoryStream> AlterChartAsync(Action<XDocument> edit)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, OdsChart);
            edit(chart);
            SpreadsheetChartTests.Write(zip, OdsChart, chart);
        }, Source);
}

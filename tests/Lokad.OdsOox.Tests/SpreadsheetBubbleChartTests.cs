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
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    [Fact]
    public Task WorksheetBubbleCaptionShowsOnlyItsLinkedSeriesTitle()
        => AssertWorksheetBubbleCaptionAsync("top", "t");

    [Fact]
    public Task CenteredWorksheetBubbleCaptionKeepsItsLinkedSeriesTitle()
        => AssertWorksheetBubbleCaptionAsync("center", "ctr");

    private static async Task AssertWorksheetBubbleCaptionAsync(string position, string nativePosition)
    {
        using var source = await WithSeriesCaptionAsync(false, false, false, position);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, XlsxChart);
        var plot = Assert.Single(chart.Descendants(C + "bubbleChart"));
        var series = plot.Elements(C + "ser").ToArray();
        var caption = Assert.Single(series[0].Elements(C + "dLbls"));
        Assert.Equal("1", Value(caption, "showSerName"));
        Assert.Equal("0", Value(caption, "showVal"));
        Assert.Equal("0", Value(caption, "showBubbleSize"));
        Assert.Equal("0", Value(caption, "showCatName"));
        Assert.Equal(nativePosition, Value(caption, "dLblPos"));
        Assert.Empty(caption.Elements(C + "dLbl"));
        Assert.All(series.Skip(1), item => Assert.Empty(item.Elements(C + "dLbls")));
        Assert.Equal("'Scores'!$C$1", series[0].Element(C + "tx")?.Element(C + "strRef")?.Element(C + "f")?.Value);
        Assert.Equal("'Scores'!$A$2:$A$5", NumericFormula(series[0], "xVal"));
        Assert.Equal("'Scores'!$B$2:$B$5", NumericFormula(series[0], "yVal"));
        Assert.Equal("'Scores'!$C$2:$C$5", NumericFormula(series[0], "bubbleSize"));

        static string? Value(XElement element, string key) => (string?)element.Element(C + key)?.Attribute("val");
        static string? NumericFormula(XElement series, string field) => series.Element(C + field)?.Element(C + "numRef")?.Element(C + "f")?.Value;
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task UnqualifiedBubbleCaptionsStillRequireLossPermission(bool includesSize, bool pointOverride, bool missingLinkedTitle)
    {
        using var source = await WithSeriesCaptionAsync(includesSize, pointOverride, missingLinkedTitle, "top");
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("Bubble chart data labels are omitted.", failure.Diagnostic.Message, StringComparison.Ordinal);
    }

    private static Task<MemoryStream> WithSeriesCaptionAsync(bool includesSize, bool pointOverride, bool missingLinkedTitle, string position)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, OdsChart);
            var first = chart.Descendants(Chart + "series").First();
            var styles = Assert.Single(chart.Descendants(Office + "automatic-styles"));
            var seriesStyle = Assert.Single(styles.Elements(Style + "style"), item =>
                (string?)item.Attribute(Style + "name") == (string?)first.Attribute(Chart + "style-name"));
            seriesStyle.AddFirst(new XElement(Style + "chart-properties",
                new XAttribute(Chart + "data-label-series", "true"), new XAttribute(Chart + "data-label-number", includesSize ? "value" : "none"),
                new XAttribute(Chart + "label-position", position)));
            if (pointOverride)
            {
                styles.Add(new XElement(Style + "style", new XAttribute(Style + "name", "PointCaptionOff"),
                    new XAttribute(Style + "family", "chart"),
                    new XElement(Style + "chart-properties", new XAttribute(Chart + "data-label-series", "false"))));
                first.Add(new XElement(Chart + "data-point", new XAttribute(Chart + "style-name", "PointCaptionOff")));
            }
            if (missingLinkedTitle) { first.SetAttributeValue(Chart + "label-cell-address", null); }
            SpreadsheetChartTests.Write(zip, OdsChart, chart);
        }, Source);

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

    [Theory]
    [InlineData("series-caption")]
    [InlineData("automatic-caption")]
    [InlineData("centered-caption")]
    public async Task LocalBubbleCaptionsUseTheSizeColumnTitleWithoutWorksheetBindings(string profile)
    {
        using var source = await LocalBubbleAsync(profile);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, XlsxChart);
        var plot = Assert.Single(chart.Descendants(C + "bubbleChart"));
        var series = plot.Elements(C + "ser").ToArray();
        var caption = Assert.Single(series[0].Elements(C + "dLbls"));
        Assert.Equal("1", (string?)caption.Element(C + "showSerName")?.Attribute("val"));
        Assert.Equal("0", (string?)caption.Element(C + "showBubbleSize")?.Attribute("val"));
        Assert.Equal(profile == "centered-caption" ? "ctr" : "t", (string?)caption.Element(C + "dLblPos")?.Attribute("val"));
        Assert.Empty(caption.Elements(C + "dLbl"));
        Assert.Empty(series[1].Elements(C + "dLbls"));
        Assert.Equal("Portfolio A", series[0].Element(C + "tx")?.Element(C + "v")?.Value);
        Assert.Equal("Portfolio B", series[1].Element(C + "tx")?.Element(C + "v")?.Value);
        foreach (var item in series)
        {
            foreach (var role in new[] { "xVal", "yVal", "bubbleSize" })
            {
                Assert.Single(Assert.Single(item.Elements(C + role)).Elements(C + "numLit"));
            }
            Assert.Empty(item.Descendants(C + "f"));
        }
    }

    [Theory]
    [InlineData("mixed-caption")]
    [InlineData("custom-caption")]
    public async Task UnqualifiedLocalBubbleCaptionsStillRequireLossPermission(string profile)
    {
        using var source = await LocalBubbleAsync(profile);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("Bubble chart data labels are omitted.", failure.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, XlsxChart);
        Assert.Single(chart.Descendants(C + "bubbleChart"));
        Assert.Empty(chart.Descendants(C + "dLbls"));
    }

    [Fact]
    public async Task LocalBubbleKeepsIndependentTypedCoordinatesSizesAndSizeColumnTitles()
    {
        using var source = await LocalBubbleAsync("complete");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var target = SpreadsheetConversionTests.ReadXml(zip, XlsxChart);
        var plot = Assert.Single(target.Descendants(C + "bubbleChart"));
        var series = plot.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "Portfolio A", "Portfolio B" }, series.Select(item => item.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.Equal(new[] { "12", "31" }, ReadValues(series[0], "xVal"));
        Assert.Equal(new[] { "20", "39" }, ReadValues(series[0], "yVal"));
        Assert.Equal(new[] { "9", "16" }, ReadValues(series[0], "bubbleSize"));
        Assert.Equal(new[] { "18", "33" }, ReadValues(series[1], "xVal"));
        Assert.Equal(new[] { "57", "63" }, ReadValues(series[1], "yVal"));
        Assert.Equal(new[] { "16", "25" }, ReadValues(series[1], "bubbleSize"));
        Assert.Empty(plot.Descendants(C + "numRef"));
        Assert.Empty(plot.Descendants(C + "strRef"));
        Assert.Equal("area", (string?)plot.Element(C + "sizeRepresents")?.Attribute("val"));
        Assert.Equal("0", (string?)plot.Element(C + "showNegBubbles")?.Attribute("val"));

        static IEnumerable<string> ReadValues(XElement item, string role)
        {
            var vector = Assert.Single(Assert.Single(item.Elements(C + role)).Elements(C + "numLit"));
            Assert.Equal("General", vector.Element(C + "formatCode")?.Value);
            Assert.Equal("2", (string?)vector.Element(C + "ptCount")?.Attribute("val"));
            var values = vector.Elements(C + "pt").ToArray();
            Assert.Equal(new[] { "0", "1" }, values.Select(point => (string?)point.Attribute("idx")));
            return values.Select(point => Assert.Single(point.Elements(C + "v")).Value);
        }
    }

    [Fact]
    public async Task LocalBubblePreservesMissingRoleIndicesAndSignedSizes()
    {
        using var source = await LocalBubbleAsync("gaps-and-signed-sizes");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var target = SpreadsheetConversionTests.ReadXml(zip, XlsxChart);
        var plot = Assert.Single(target.Descendants(C + "bubbleChart"));
        var series = plot.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { (1, "31") }, LocalPoints(series[0], "xVal"));
        Assert.Equal(new[] { (0, "20") }, LocalPoints(series[0], "yVal"));
        Assert.Equal(new[] { (0, "0"), (1, "-16") }, LocalPoints(series[0], "bubbleSize"));
        Assert.Equal(new[] { (0, "16") }, LocalPoints(series[1], "bubbleSize"));
        Assert.Equal("gap", (string?)Assert.Single(target.Descendants(C + "dispBlanksAs")).Attribute("val"));
        Assert.Equal("0", (string?)plot.Element(C + "showNegBubbles")?.Attribute("val"));
        Assert.All(series, item => Assert.Equal("0", (string?)item.Element(C + "invertIfNegative")?.Attribute("val")));
    }

    [Fact]
    public async Task LocalBubbleKeepsAWhollyBlankYRoleAndItsIndependentSeries()
    {
        using var source = await LocalBubbleAsync("empty-y");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, XlsxChart);
        var series = Assert.Single(chart.Descendants(C + "bubbleChart")).Elements(C + "ser").ToArray();
        Assert.Equal(2, series.Length);
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Empty(LocalPoints(series[0], "yVal"));
        Assert.Equal(new[] { (0, "12"), (1, "31") }, LocalPoints(series[0], "xVal"));
        Assert.Equal(new[] { (0, "9"), (1, "-16") }, LocalPoints(series[0], "bubbleSize"));
        Assert.Equal(new[] { (0, "57"), (1, "63") }, LocalPoints(series[1], "yVal"));
    }

    private static IEnumerable<(int Index, string Value)> LocalPoints(XElement item, string role)
    {
        var vector = Assert.Single(Assert.Single(item.Elements(C + role)).Elements(C + "numLit"));
        Assert.Equal(2, (int?)vector.Element(C + "ptCount")?.Attribute("val"));
        return vector.Elements(C + "pt").Select(point => ((int)point.Attribute("idx")!, Assert.Single(point.Elements(C + "v")).Value));
    }

    [Theory]
    [InlineData("shared-x")]
    [InlineData("y-title")]
    [InlineData("text-size")]
    [InlineData("empty-x")]
    [InlineData("both-y-empty")]
    [InlineData("empty-y-and-size-gap")]
    [InlineData("empty-y-no-control-bubble")]
    [InlineData("empty-size")]
    [InlineData("custom-categories")]
    public async Task UnqualifiedLocalBubbleOmissionDoesNotInventIndependentRoleBindings(string profile)
    {
        using var source = await LocalBubbleAsync(profile);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("independent typed X, Y and size ranges", failure.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(failure.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(zip.GetEntry(XlsxChart));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet1.xml"));
    }

    private static Task<MemoryStream> LocalBubbleAsync(string profile) => AlterChartAsync(chart =>
    {
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace link = "http://www.w3.org/1999/xlink";
        var root = Assert.Single(chart.Descendants(Chart + "chart"));
        root.SetAttributeValue(link + "href", ".");
        var plot = Assert.Single(root.Elements(Chart + "plot-area"));
        var xAxis = Assert.Single(plot.Elements(Chart + "axis"), item => (string?)item.Attribute(Chart + "dimension") == "x");
        xAxis.Add(new XElement(Chart + "categories", new XAttribute(Table + "cell-range-address",
            profile == "custom-categories" ? "local-table.B2:.B3" : "local-table.A2:.A3")));
        var series = plot.Elements(Chart + "series").ToArray();
        foreach (var extra in series.Skip(2)) { extra.Remove(); }
        var styles = Assert.Single(chart.Descendants(office + "automatic-styles"));
        styles.Elements(style + "style").Where(item => (string?)item.Attribute(style + "name") is "Other" or "Zero").Remove();
        string[] x = ["B", profile == "shared-x" ? "B" : "E"];
        string[] y = ["C", "F"];
        string[] sizes = ["D", "G"];
        for (var index = 0; index < 2; index++)
        {
            var item = series[index];
            item.SetAttributeValue(Chart + "values-cell-range-address", $"local-table.{sizes[index]}2:.{sizes[index]}3");
            item.SetAttributeValue(Chart + "label-cell-address", $"local-table.{(profile == "y-title" ? y[index] : sizes[index])}1");
            item.Elements(Chart + "domain").Remove();
            item.Add(new XElement(Chart + "domain", new XAttribute(Table + "cell-range-address", $"local-table.{y[index]}2:.{y[index]}3")),
                new XElement(Chart + "domain", new XAttribute(Table + "cell-range-address", $"local-table.{x[index]}2:.{x[index]}3")));
        }

        if (profile is "series-caption" or "automatic-caption" or "centered-caption" or "mixed-caption" or "custom-caption")
        {
            var owner = Assert.Single(styles.Elements(style + "style"), item =>
                (string?)item.Attribute(style + "name") == (string?)series[0].Attribute(Chart + "style-name"));
            owner.AddFirst(new XElement(style + "chart-properties",
                new XAttribute(Chart + "data-label-series", "true"),
                new XAttribute(Chart + "data-label-number", profile == "mixed-caption" ? "value" : "none"),
                profile == "automatic-caption" ? null : new XAttribute(Chart + "label-position", profile == "centered-caption" ? "center" : "top")));
            if (profile == "custom-caption")
            {
                series[0].Add(new XElement(Chart + "data-point",
                    new XElement(Chart + "data-label", new XElement(text + "p", "Custom caption"))));
            }
        }

        var sparse = profile == "gaps-and-signed-sizes";
        var emptyY = profile is "empty-y" or "both-y-empty" or "empty-y-and-size-gap" or "empty-y-no-control-bubble";
        var firstSize = profile == "text-size" ? "unknown" : sparse ? "0" : "9";
        var secondSize = emptyY || sparse ? "-16" : "16";
        var firstControlSize = profile == "empty-y-no-control-bubble" ? "-16" : "16";
        var secondControlSize = profile == "empty-y-no-control-bubble" ? "0" : "25";
        root.Add(new XElement(Table + "table", new XAttribute(Table + "name", "local-table"),
            Row(false, "", "Series1", "Series2", "Portfolio A", "Series4", "Series5", "Portfolio B"),
            Row(true, "1", Cell("x", sparse ? "NaN" : "12"), emptyY ? "NaN" : "20", Cell("size", firstSize),
                "18", profile == "both-y-empty" ? "NaN" : "57", firstControlSize),
            Row(true, "2", Cell("x", "31"), emptyY || sparse ? "NaN" : "39",
                Cell("size", profile == "empty-y-and-size-gap" ? "NaN" : secondSize),
                "33", profile == "both-y-empty" ? "NaN" : "63", sparse ? "NaN" : secondControlSize)));

        string Cell(string role, string value) => profile == "empty-" + role ? "NaN" : value;

        XElement Row(bool numeric, params string[] values) => new(Table + "table-row",
            values.Select((value, index) =>
            {
                var number = numeric && index > 0 && value != "unknown";
                return new XElement(Table + "table-cell",
                    value.Length == 0 ? null : new XAttribute(office + "value-type", number ? "float" : "string"),
                    number ? new XAttribute(office + "value", value) : null,
                    value.Length == 0 ? null : new XElement(text + "p", value));
            }));
    });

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

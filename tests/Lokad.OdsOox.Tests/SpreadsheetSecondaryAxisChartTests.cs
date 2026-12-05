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
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    [Fact]
    public async Task ScatterSeriesShareAnAutomaticXScaleAcrossSeparateValueAxes()
    {
        using var source = await WithDualScatterAsync(null, null, null, null, null);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(NativeChart + "plotArea"));
        Assert.Empty(plot.Elements(NativeChart + "catAx"));
        var axes = plot.Elements(NativeChart + "valAx").ToArray();
        Assert.Equal(new[] { "b", "l", "t", "r" }, axes.Select(x => Value(x, "axPos")));
        Assert.Equal(new[] { "0", "0", "1", "0" }, axes.Select(x => Value(x, "delete")));
        Assert.Equal(new[] { "2", "1", "4", "3" }, axes.Select(x => Value(x, "crossAx")));
        Assert.Equal(new[] { null, "0", null, "500" }, axes.Select(x => Value(x.Element(NativeChart + "scaling")!, "min")));
        var series = plot.Elements(NativeChart + "scatterChart").ToArray();
        Assert.Equal(2, series.Length);
        Assert.Equal(new[] { "1", "2" }, series[0].Elements(NativeChart + "axId").Select(x => (string?)x.Attribute("val")));
        Assert.Equal(new[] { "3", "4" }, series[1].Elements(NativeChart + "axId").Select(x => (string?)x.Attribute("val")));
        Assert.All(series, x => Assert.Equal("'Chart data'!$A$2:$A$4",
            Assert.Single(x.Elements(NativeChart + "ser")).Element(NativeChart + "xVal")?.Element(NativeChart + "numRef")?.Element(NativeChart + "f")?.Value));

        static string? Value(XElement node, string key) => (string?)node.Element(NativeChart + key)?.Attribute("val");
    }

    [Fact]
    public async Task SecondaryScatterKeepsItsOwnWorksheetXDomain()
    {
        using var source = await WithDualScatterAsync(null, null, null, "'Chart data'.B2:B4", null);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var xReferences = chart.Descendants(NativeChart + "xVal").Select(x => x.Descendants(NativeChart + "f").Single().Value);
        Assert.Equal(new[] { "'Chart data'!$A$2:$A$4", "'Chart data'!$B$2:$B$4" }, xReferences);
    }

    [Theory]
    [InlineData("-7", "28", "7")]
    [InlineData(null, "20", "5")]
    [InlineData("-3", null, "5")]
    [InlineData("-3", "20", null)]
    [InlineData(null, null, "7")]
    [InlineData(null, "20", null)]
    [InlineData("-3", null, null)]
    public async Task SecondaryScatterKeepsFixedVisibleXScaleWithIndependentDomains(
        string? minimum, string? maximum, string? interval)
    {
        using var source = await WithDualScatterAsync(minimum, maximum, interval, "'Chart data'.B2:B4", null);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var axes = chart.Descendants(NativeChart + "valAx").ToArray();
        var visible = axes[0];
        var mirror = axes[2];
        Assert.Equal("b", (string?)visible.Element(NativeChart + "axPos")?.Attribute("val"));
        Assert.Equal(minimum, Bound(visible, "min"));
        Assert.Equal(maximum, Bound(visible, "max"));
        Assert.Equal(interval, (string?)visible.Element(NativeChart + "majorUnit")?.Attribute("val"));
        Assert.Null(visible.Element(NativeChart + "minorUnit"));
        Assert.Equal("1", (string?)mirror.Element(NativeChart + "delete")?.Attribute("val"));
        Assert.Null(Bound(mirror, "min"));
        Assert.Null(Bound(mirror, "max"));
        Assert.Null(mirror.Element(NativeChart + "majorUnit"));

        static string? Bound(XElement axis, string field)
            => (string?)axis.Element(NativeChart + "scaling")?.Element(NativeChart + field)?.Attribute("val");
    }

    [Fact]
    public async Task SecondaryScatterKeepsBoundedLogarithmicXScaleWithIndependentDomains()
    {
        using var source = await WithDualScatterAsync("1", "1000", null, "'Chart data'.B2:B4",
            new XAttribute(Chart + "logarithmic", "true"));
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var axes = chart.Descendants(NativeChart + "valAx").ToArray();
        var visible = axes[0];
        var mirror = axes[2];
        Assert.Equal("10", Setting(visible, "logBase"));
        Assert.Equal("1", Setting(visible, "min"));
        Assert.Equal("1000", Setting(visible, "max"));
        Assert.Null(visible.Element(NativeChart + "majorUnit"));
        Assert.Null(visible.Element(NativeChart + "minorUnit"));
        Assert.Equal("1", (string?)mirror.Element(NativeChart + "delete")?.Attribute("val"));
        Assert.Null(Setting(mirror, "logBase"));
        Assert.Null(Setting(mirror, "min"));
        Assert.Null(Setting(mirror, "max"));

        static string? Setting(XElement axis, string field)
            => (string?)axis.Element(NativeChart + "scaling")?.Element(NativeChart + field)?.Attribute("val");
    }

    [Theory]
    [InlineData("logarithmic", "true", null)]
    [InlineData("reverse-direction", "true", null)]
    [InlineData("interval-minor-divisor", "2", null)]
    [InlineData(null, null, "'Chart data'.B2:B3")]
    public async Task SecondaryScatterRejectsUnsupportedXScalesAndUnpairedCoordinates(
        string? property, string? value, string? secondaryXRange)
    {
        var setting = property is not null && value is not null ? new XAttribute(Chart + property, value) : null;
        using var source = await WithDualScatterAsync(null, null, "7", secondaryXRange, setting);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("A secondary scatter value axis requires", failure.Diagnostic.Message, StringComparison.Ordinal);
    }

    private static Task<MemoryStream> WithDualScatterAsync(
        string? minimum, string? maximum, string? interval, string? secondaryXRange, XAttribute? extraXSetting)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Chart1/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            Assert.Single(chart.Descendants(Chart + "chart")).SetAttributeValue(Chart + "class", "chart:scatter");
            var category = Assert.Single(chart.Descendants(Chart + "categories"));
            Assert.IsType<XElement>(category.Parent).SetAttributeValue(Chart + "name", "frequency");
            category.Remove();
            var styles = Assert.Single(chart.Descendants(Office + "automatic-styles"));
            var xStyle = Assert.Single(styles.Elements(Style + "style"), item => (string?)item.Attribute(Style + "name") == "Axis");
            var scale = Assert.Single(xStyle.Elements(Style + "chart-properties"));
            scale.SetAttributeValue(Chart + "minimum", minimum);
            scale.SetAttributeValue(Chart + "maximum", maximum);
            scale.SetAttributeValue(Chart + "interval-major", interval);
            scale.Add(extraXSetting);
            Assert.Single(chart.Descendants(Chart + "series"), item => (string?)item.Attribute(Chart + "style-name") == "Third").Remove();
            Assert.Single(styles.Elements(Style + "style"), item => (string?)item.Attribute(Style + "name") == "Third").Remove();
            var primaryStyle = Assert.Single(styles.Elements(Style + "style"), item => (string?)item.Attribute(Style + "name") == "First");
            var paint = Assert.Single(primaryStyle.Elements(Style + "graphic-properties"));
            paint.SetAttributeValue(Draw + "fill", null);
            paint.SetAttributeValue(Draw + "fill-color", null);
            var series = chart.Descendants(Chart + "series").ToArray();
            Assert.Equal(2, series.Length);
            foreach (var role in series) { role.SetAttributeValue(Chart + "class", "chart:scatter"); }
            series[0].AddFirst(new XElement(Chart + "domain", new XAttribute(Table + "cell-range-address", "'Chart data'.A2:A4")));
            if (secondaryXRange is not null)
            {
                series[1].AddFirst(new XElement(Chart + "domain", new XAttribute(Table + "cell-range-address", secondaryXRange)));
            }
            SpreadsheetChartTests.Write(zip, part, chart);
            var content = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
            var data = Assert.Single(content.Descendants(Table + "table"), item => (string?)item.Attribute(Table + "name") == "Chart data");
            foreach (var (row, value) in data.Elements(Table + "table-row").Skip(1).Zip(new[] { "1", "3", "8" }))
            {
                var cell = row.Elements(Table + "table-cell").First();
                cell.SetAttributeValue(Office + "string-value", null);
                cell.SetAttributeValue(Office + "value-type", "float");
                cell.SetAttributeValue(Office + "value", value);
            }
            SpreadsheetChartTests.Write(zip, "content.xml", content);
        }, Source);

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

    [Fact]
    public async Task OrdinaryLinesRetainTwoNamedScalesAndOneEditableCategoryRange()
    {
        using var source = await AlterChartAsync(MakeOrdinaryLines);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(NativeChart + "plotArea"));
        Assert.Empty(plot.Elements(NativeChart + "barChart"));
        var lines = plot.Elements(NativeChart + "lineChart").ToArray();
        Assert.Equal(2, lines.Length);
        Assert.Equal(new[] { "1", "2" }, lines[0].Elements(NativeChart + "axId").Select(axis => (string?)axis.Attribute("val")));
        Assert.Equal(new[] { "3", "4" }, lines[1].Elements(NativeChart + "axId").Select(axis => (string?)axis.Attribute("val")));
        Assert.Equal(new[] { "0", "1" }, plot.Elements(NativeChart + "catAx").Select(axis => Value(axis, "delete")));
        var valueAxes = plot.Elements(NativeChart + "valAx").ToArray();
        Assert.Equal(new[] { "1", "3" }, valueAxes.Select(axis => Value(axis, "crossAx")));
        Assert.Equal(new[] { "l", "r" }, valueAxes.Select(axis => Value(axis, "axPos")));
        Assert.Equal(new[] { "5", "250" }, valueAxes.Select(axis => Value(axis, "majorUnit")));
        var scales = valueAxes.Select(axis => Assert.Single(axis.Elements(NativeChart + "scaling"))).ToArray();
        Assert.Equal(new[] { "0", "500" }, scales.Select(axis => Value(axis, "min")));
        Assert.Equal(new[] { "20", "1500" }, scales.Select(axis => Value(axis, "max")));
        XNamespace text = "http://schemas.openxmlformats.org/drawingml/2006/main";
        Assert.Equal(new[] { "Quantity", "Index" }, valueAxes.Select(axis => Assert.Single(axis.Descendants(text + "t")).Value));
        var primary = lines[0].Elements(NativeChart + "ser").ToArray();
        Assert.Equal(2, primary.Length);
        var secondary = Assert.Single(lines[1].Elements(NativeChart + "ser"));
        Assert.Equal(new[] { "'Chart data'!$B$2:$B$4", "'Chart data'!$D$2:$D$4", "'Chart data'!$C$2:$C$4" },
            primary.Append(secondary).Select(item => ReadSeriesReference(item, "val", "numRef")));
        Assert.Equal(new[] { "'Chart data'!$B$1", "'Chart data'!$D$1", "'Chart data'!$C$1" },
            primary.Append(secondary).Select(item => ReadSeriesReference(item, "tx", "strRef")));
        Assert.All(primary.Append(secondary),
            item => Assert.Equal("'Chart data'!$A$2:$A$4", ReadSeriesReference(item, "cat", "strRef")));

        static string? Value(XElement node, string key) => (string?)node.Element(NativeChart + key)?.Attribute("val");
        static string? ReadSeriesReference(XElement series, string field, string carrier) =>
            series.Element(NativeChart + field)?.Element(NativeChart + carrier)?.Element(NativeChart + "f")?.Value;
    }

    [Theory]
    [InlineData("secondary first", "at least one preceding primary series")]
    [InlineData("interleaved", "Secondary-axis lines must follow the primary-axis series")]
    [InlineData("missing binding", "requires an attached secondary series")]
    [InlineData("unequal vectors", "one shared category range and equally sized series")]
    [InlineData("visible category mirror", "secondary category axis must be hidden")]
    [InlineData("manual layout", "requires an automatic unstacked worksheet plot")]
    public async Task UnqualifiedOrdinarySecondaryAxesRefuseAndDoNotEmitAMisleadingChart(string profile, string message)
    {
        using var source = await AlterChartAsync(document =>
        {
            MakeOrdinaryLines(document);
            var series = document.Descendants(Chart + "series").ToArray();
            switch (profile)
            {
                case "secondary first":
                    series[0].SetAttributeValue(Chart + "attached-axis", "index");
                    break;
                case "interleaved":
                    series[2].Remove();
                    series[1].AddBeforeSelf(series[2]);
                    break;
                case "missing binding":
                    series[2].Attribute(Chart + "attached-axis")?.Remove();
                    break;
                case "unequal vectors":
                    series[2].SetAttributeValue(Chart + "values-cell-range-address", "'Chart data'.C2:C3");
                    break;
                case "visible category mirror":
                    AddCategoryMirror(document, true);
                    break;
                case "manual layout":
                    XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
                    var plot = Assert.Single(document.Descendants(Chart + "plot-area"));
                    plot.SetAttributeValue(svg + "x", "1cm");
                    plot.SetAttributeValue(svg + "y", "1cm");
                    plot.SetAttributeValue(svg + "width", "8cm");
                    plot.SetAttributeValue(svg + "height", "4cm");
                    break;
            }
        });
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(message, error.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == "Chart1/content.xml"
            && diagnostic.Message.Contains(message, StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("xl/charts/", StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DualLineScalesKeepOneEditableCalendarAndANativeHiddenMirror(bool fixedDays)
    {
        using var source = await WithDualCalendarAsync(fixedDays ? "days" : "automatic");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(NativeChart + "plotArea"));
        var date = Assert.Single(plot.Elements(NativeChart + "dateAx"));
        Assert.Equal("1", Value(date, "axId"));
        Assert.Equal("2", Value(date, "crossAx"));
        Assert.Equal("1", (string?)date.Element(NativeChart + "numFmt")?.Attribute("sourceLinked"));
        Assert.Equal(fixedDays ? "3" : null, Value(date, "majorUnit"));
        Assert.Equal(fixedDays ? "days" : null, Value(date, "majorTimeUnit"));
        Assert.Equal(fixedDays ? "1" : null, Value(date, "minorUnit"));
        Assert.Equal(fixedDays ? "days" : null, Value(date, "minorTimeUnit"));
        var mirror = Assert.Single(plot.Elements(NativeChart + "catAx"));
        Assert.Equal("3", Value(mirror, "axId"));
        Assert.Equal("4", Value(mirror, "crossAx"));
        Assert.Equal("1", Value(mirror, "delete"));
        var lines = plot.Elements(NativeChart + "lineChart").ToArray();
        Assert.Equal(2, lines.Length);
        Assert.Equal(new[] { "1", "2" }, lines[0].Elements(NativeChart + "axId").Select(axis => (string?)axis.Attribute("val")));
        Assert.Equal(new[] { "3", "4" }, lines[1].Elements(NativeChart + "axId").Select(axis => (string?)axis.Attribute("val")));
        Assert.Equal(new[] { "5", "250" }, plot.Elements(NativeChart + "valAx").Select(axis => Value(axis, "majorUnit")));
        var series = lines.SelectMany(group => group.Elements(NativeChart + "ser")).ToArray();
        Assert.All(series, item => Assert.Equal("'Chart data'!$A$2:$A$4",
            item.Element(NativeChart + "cat")?.Element(NativeChart + "numRef")?.Element(NativeChart + "f")?.Value));
        Assert.Equal(new[] { "'Chart data'!$B$2:$B$4", "'Chart data'!$D$2:$D$4", "'Chart data'!$C$2:$C$4" },
            series.Select(item => item.Element(NativeChart + "val")?.Element(NativeChart + "numRef")?.Element(NativeChart + "f")?.Value));

        static string? Value(XElement node, string key) => (string?)node.Element(NativeChart + key)?.Attribute("val");
    }

    [Theory]
    [InlineData("whole months", "3", "1")]
    [InlineData("monthly minor only", null, "2")]
    public Task DualLineCalendarKeepsAuthoredMonthlyIntervals(string profile, string? major, string minor)
        => AssertDualLineCalendarIntervalsAsync(profile, major, minor, "months");

    [Theory]
    [InlineData("yearly pair", "2", "1")]
    [InlineData("yearly major only", "2", null)]
    [InlineData("yearly minor only", null, "2")]
    public Task DualLineCalendarKeepsAuthoredYearlyIntervals(string profile, string? major, string? minor)
        => AssertDualLineCalendarIntervalsAsync(profile, major, minor, "years");

    private static async Task AssertDualLineCalendarIntervalsAsync(string profile, string? major, string? minor, string unit)
    {
        using var source = await WithDualCalendarAsync(profile);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var date = Assert.Single(chart.Descendants(NativeChart + "dateAx"));
        Assert.Equal(major, Value("majorUnit"));
        Assert.Equal(major is null ? null : unit, Value("majorTimeUnit"));
        Assert.Equal(minor, Value("minorUnit"));
        Assert.Equal(minor is null ? null : unit, Value("minorTimeUnit"));
        var mirror = Assert.Single(chart.Descendants(NativeChart + "catAx"));
        Assert.Equal("1", (string?)mirror.Element(NativeChart + "delete")?.Attribute("val"));

        string? Value(string key) => (string?)date.Element(NativeChart + key)?.Attribute("val");
    }

    [Theory]
    [InlineData("months")]
    [InlineData("years")]
    [InlineData("authored mirror")]
    [InlineData("detached format")]
    public async Task UnqualifiedDualCalendarsKeepTheChartOmissionDiagnostic(string profile)
    {
        using var source = await WithDualCalendarAsync(profile);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("A dual-scale line date axis requires", error.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == "Chart1/content.xml"
            && diagnostic.Message.Contains("A dual-scale line date axis requires", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("xl/charts/", StringComparison.Ordinal));
    }

    private static Task<MemoryStream> WithDualCalendarAsync(string profile)
        => WithDualCalendarAsync(profile, MakeOrdinaryLines);

    private static Task<MemoryStream> WithDualCalendarAsync(string profile, Action<XDocument> configure)
        => SpreadsheetChartTests.AlterAsync(zip =>
    {
        const string part = "Chart1/content.xml";
        XNamespace calc = "http://openoffice.org/2010/chart";
        XNamespace number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var chart = SpreadsheetConversionTests.ReadXml(zip, part);
        configure(chart);
        var category = chart.Descendants(Chart + "axis").First();
        category.SetAttributeValue(calc + "axis-type", "date");
        (string? MajorUnit, string? Major, string? MinorUnit, string? Minor) intervals = profile switch
        {
            "days" => ("days", "3", "days", "1"),
            "months" => ("months", "3", "days", "1"),
            "years" => ("years", "3", "months", "1"),
            "whole months" => ("months", "3", "months", "1"),
            "monthly minor only" => (null, null, "months", "2"),
            "yearly pair" or "yearly detached format" => ("years", "2", "years", "1"),
            "yearly major only" => ("years", "2", null, null),
            "yearly minor only" => (null, null, "years", "2"),
            _ => default
        };
        if (intervals.MajorUnit is not null || intervals.MinorUnit is not null)
        {
            var scale = new XElement(calc + "date-scale");
            scale.SetAttributeValue(Chart + "major-interval-unit", intervals.MajorUnit);
            scale.SetAttributeValue(Chart + "major-interval-value", intervals.Major);
            scale.SetAttributeValue(Chart + "minor-interval-unit", intervals.MinorUnit);
            scale.SetAttributeValue(Chart + "minor-interval-value", intervals.Minor);
            category.AddFirst(scale);
        }
        if (profile == "authored mirror") { AddCategoryMirror(chart, false).Attribute(calc + "axis-type")?.Remove(); }
        var style = chart.Descendants(Style + "style").Single(item => (string?)item.Attribute(Style + "name") == "Axis");
        style.SetAttributeValue(Style + "data-style-name", "Calendar");
        var detached = profile is "detached format" or "yearly detached format";
        var axisProperties = Assert.Single(style.Elements(Style + "chart-properties"));
        axisProperties.SetAttributeValue(Chart + "link-data-style-to-source", !detached);
        if (profile is "fixed lower date bound" or "fixed date bounds") { axisProperties.SetAttributeValue(Chart + "minimum", "45658"); }
        if (profile is "fixed upper date bound" or "fixed date bounds") { axisProperties.SetAttributeValue(Chart + "maximum", "45669"); }
        if (profile == "early date bounds") { axisProperties.SetAttributeValue(Chart + "minimum", "60"); }
        var year = new XElement(number + "year", new XAttribute(number + "style", "long"));
        var dateStyle = new XElement(number + "date-style", new XAttribute(Style + "name", "Calendar"));
        if (detached)
        {
            dateStyle.Add(new XElement(number + "month", new XAttribute(number + "textual", "true")),
                new XElement(number + "text", " "), year);
        }
        else
        {
            dateStyle.Add(year, new XElement(number + "text", "-"),
                new XElement(number + "month", new XAttribute(number + "style", "long")), new XElement(number + "text", "-"),
                new XElement(number + "day", new XAttribute(number + "style", "long")));
        }
        style.AddBeforeSelf(dateStyle);
        SpreadsheetChartTests.Write(zip, part, chart);

        var sheet = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
        var source = sheet.Descendants(Table + "table").Single(item => (string?)item.Attribute(Table + "name") == "Chart data");
        foreach (var (row, date) in source.Elements(Table + "table-row").Skip(1).Zip(new[] { "2025-01-01", "2025-01-03", "2025-01-08" }))
        {
            var cell = row.Elements(Table + "table-cell").First();
            cell.SetAttributeValue(office + "string-value", null);
            cell.SetAttributeValue(office + "value-type", "date");
            cell.SetAttributeValue(office + "date-value", date);
        }
        SpreadsheetChartTests.Write(zip, "content.xml", sheet);
    }, Source);

    [Fact]
    public async Task OverlappingColumnsKeepSeparateValueScalesAndOneEditableCategoryRange()
    {
        using var source = await AlterChartAsync(MakeDualColumns);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(NativeChart + "plotArea"));
        Assert.Empty(plot.Elements(NativeChart + "lineChart"));
        var columns = plot.Elements(NativeChart + "barChart").ToArray();
        Assert.Equal(2, columns.Length);
        Assert.All(columns, group =>
        {
            Assert.Equal("col", Value(group, "barDir"));
            Assert.Equal("clustered", Value(group, "grouping"));
            Assert.Equal("100", Value(group, "gapWidth"));
        });
        Assert.Equal(new[] { "1", "2" }, columns[0].Elements(NativeChart + "axId").Select(axis => (string?)axis.Attribute("val")));
        Assert.Equal(new[] { "3", "4" }, columns[1].Elements(NativeChart + "axId").Select(axis => (string?)axis.Attribute("val")));
        Assert.Equal(new[] { "0", "1" }, plot.Elements(NativeChart + "catAx").Select(axis => Value(axis, "delete")));
        var valueAxes = plot.Elements(NativeChart + "valAx").ToArray();
        Assert.Equal(new[] { "1", "3" }, valueAxes.Select(axis => Value(axis, "crossAx")));
        Assert.Equal(new[] { "l", "r" }, valueAxes.Select(axis => Value(axis, "axPos")));
        Assert.All(valueAxes, axis => Assert.Equal("between", Value(axis, "crossBetween")));
        Assert.Equal(new[] { "5", "250" }, valueAxes.Select(axis => Value(axis, "majorUnit")));
        var series = columns.Select(group => Assert.Single(group.Elements(NativeChart + "ser"))).ToArray();
        Assert.Equal(new[] { "'Chart data'!$B$1", "'Chart data'!$C$1" },
            series.Select(item => ReadSeriesReference(item, "tx", "strRef")));
        Assert.Equal(new[] { "'Chart data'!$B$2:$B$4", "'Chart data'!$C$2:$C$4" },
            series.Select(item => ReadSeriesReference(item, "val", "numRef")));
        Assert.All(series, item => Assert.Equal("'Chart data'!$A$2:$A$4", ReadSeriesReference(item, "cat", "strRef")));

        static string? Value(XElement node, string key) => (string?)node.Element(NativeChart + key)?.Attribute("val");
        static string? ReadSeriesReference(XElement series, string field, string carrier) =>
            series.Element(NativeChart + field)?.Element(NativeChart + carrier)?.Element(NativeChart + "f")?.Value;
    }

    [Theory]
    [InlineData("automatic", null, null, null)]
    [InlineData("days", "3", "1", "days")]
    [InlineData("whole months", "3", "1", "months")]
    [InlineData("yearly pair", "2", "1", "years")]
    [InlineData("yearly major only", "2", null, "years")]
    [InlineData("yearly minor only", null, "2", "years")]
    public async Task OverlappingColumnsKeepOneSharedEditableDateAxis(string profile, string? major, string? minor, string? unit)
    {
        using var source = await WithDualCalendarAsync(profile, MakeDualColumns);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(NativeChart + "plotArea"));
        var date = Assert.Single(plot.Elements(NativeChart + "dateAx"));
        Assert.Equal("1", Value(date, "axId"));
        Assert.Equal("2", Value(date, "crossAx"));
        Assert.Equal("1", (string?)date.Element(NativeChart + "numFmt")?.Attribute("sourceLinked"));
        Assert.Equal(major, Value(date, "majorUnit"));
        Assert.Equal(major is null ? null : unit, Value(date, "majorTimeUnit"));
        Assert.Equal(minor, Value(date, "minorUnit"));
        Assert.Equal(minor is null ? null : unit, Value(date, "minorTimeUnit"));
        var mirror = Assert.Single(plot.Elements(NativeChart + "catAx"));
        Assert.Equal("3", Value(mirror, "axId"));
        Assert.Equal("4", Value(mirror, "crossAx"));
        Assert.Equal("1", Value(mirror, "delete"));
        var columns = plot.Elements(NativeChart + "barChart").ToArray();
        Assert.Equal(2, columns.Length);
        Assert.All(columns, group => Assert.Equal("clustered", Value(group, "grouping")));
        Assert.Equal(new[] { "1", "2" }, columns[0].Elements(NativeChart + "axId").Select(axis => (string?)axis.Attribute("val")));
        Assert.Equal(new[] { "3", "4" }, columns[1].Elements(NativeChart + "axId").Select(axis => (string?)axis.Attribute("val")));
        var series = columns.Select(group => Assert.Single(group.Elements(NativeChart + "ser")));
        Assert.All(series, item => Assert.Equal("'Chart data'!$A$2:$A$4",
            item.Element(NativeChart + "cat")?.Element(NativeChart + "numRef")?.Element(NativeChart + "f")?.Value));

        static string? Value(XElement node, string key) => (string?)node.Element(NativeChart + key)?.Attribute("val");
    }

    [Theory]
    [InlineData("detached format", null)]
    [InlineData("yearly detached format", "years")]
    public async Task DualColumnCalendarKeepsAnIndependentDateCaptionFormat(string profile, string? timeUnit)
    {
        using var source = await WithDualCalendarAsync(profile, MakeDualColumns);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var date = Assert.Single(chart.Descendants(NativeChart + "dateAx"));
        var format = Assert.Single(date.Elements(NativeChart + "numFmt"));
        Assert.Equal("0", (string?)format.Attribute("sourceLinked"));
        Assert.Equal("mmm\" \"yyyy", (string?)format.Attribute("formatCode"));
        Assert.Equal(timeUnit, (string?)date.Element(NativeChart + "majorTimeUnit")?.Attribute("val"));
        Assert.Equal(timeUnit, (string?)date.Element(NativeChart + "minorTimeUnit")?.Attribute("val"));
        Assert.Equal(2, chart.Descendants(NativeChart + "barChart").Count());
        Assert.All(chart.Descendants(NativeChart + "cat"), categories =>
            Assert.Equal("'Chart data'!$A$2:$A$4", categories.Element(NativeChart + "numRef")?.Element(NativeChart + "f")?.Value));
    }

    [Theory]
    [InlineData("fixed lower date bound", "45658", null)]
    [InlineData("fixed upper date bound", null, "45669")]
    [InlineData("fixed date bounds", "45658", "45669")]
    public async Task DualColumnCalendarKeepsAuthoredDateBounds(string profile, string? minimum, string? maximum)
    {
        using var source = await WithDualCalendarAsync(profile, MakeDualColumns);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var date = Assert.Single(chart.Descendants(NativeChart + "dateAx"));
        var scale = Assert.Single(date.Elements(NativeChart + "scaling"));
        Assert.Equal(minimum, (string?)scale.Element(NativeChart + "min")?.Attribute("val"));
        Assert.Equal(maximum, (string?)scale.Element(NativeChart + "max")?.Attribute("val"));
        var mirror = Assert.Single(chart.Descendants(NativeChart + "catAx"));
        Assert.Equal("1", (string?)mirror.Element(NativeChart + "delete")?.Attribute("val"));
        Assert.All(chart.Descendants(NativeChart + "cat"), categories =>
            Assert.Equal("'Chart data'!$A$2:$A$4", categories.Element(NativeChart + "numRef")?.Element(NativeChart + "f")?.Value));
    }

    [Theory]
    [InlineData("years")]
    [InlineData("early date bounds")]
    public async Task UnqualifiedDualColumnDatesKeepTheChartOmissionDiagnostic(string profile)
    {
        using var source = await WithDualCalendarAsync(profile, MakeDualColumns);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == "Chart1/content.xml"
            && diagnostic.Message.Contains("A dual-scale column date axis requires", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("xl/charts/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("separated", "default spacing and overlapping axis groups")]
    [InlineData("secondary spacing", "default spacing and overlapping axis groups")]
    [InlineData("three series", "one series per axis")]
    [InlineData("secondary first", "must follow the primary columns")]
    [InlineData("mixed line", "use only column series")]
    public async Task UnqualifiedDualColumnsOmitTheChartWithLossPermission(string profile, string message)
    {
        using var source = await AlterChartAsync(document =>
        {
            MakeDualColumns(document);
            var series = document.Descendants(Chart + "series").ToArray();
            switch (profile)
            {
                case "separated":
                    Properties("Plot").SetAttributeValue(Chart + "group-bars-per-axis", "false");
                    break;
                case "secondary spacing":
                    Properties("Index").SetAttributeValue(Chart + "gap-width", "80");
                    break;
                case "three series":
                    var third = new XElement(series[0]);
                    third.SetAttributeValue(Chart + "values-cell-range-address", "'Chart data'.D2:D4");
                    third.SetAttributeValue(Chart + "label-cell-address", "'Chart data'.D1");
                    series[0].AddAfterSelf(third);
                    break;
                case "secondary first":
                    series[1].Remove();
                    series[0].AddBeforeSelf(series[1]);
                    break;
                case "mixed line":
                    var last = new XElement(series[1]);
                    last.SetAttributeValue(Chart + "class", "chart:line");
                    series[1].AddAfterSelf(last);
                    break;
            }

            XElement Properties(string name)
            {
                var style = document.Descendants(Style + "style").Single(item => (string?)item.Attribute(Style + "name") == name);
                return Assert.Single(style.Elements(Style + "chart-properties"));
            }
        });
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == "Chart1/content.xml"
            && diagnostic.Message.Contains(message, StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("xl/charts/", StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
    }

    private static void MakeDualColumns(XDocument document)
    {
        var series = document.Descendants(Chart + "series").ToArray();
        series[1].Remove();
        series[2].SetAttributeValue(Chart + "class", "chart:bar");
        document.Descendants(Style + "style").Single(item => (string?)item.Attribute(Style + "name") == "Third").Remove();
        var second = document.Descendants(Style + "style").Single(item => (string?)item.Attribute(Style + "name") == "Second");
        Assert.Single(second.Elements(Style + "chart-properties")).Remove();
    }

    private static void MakeOrdinaryLines(XDocument document)
    {
        Assert.Single(document.Descendants(Chart + "chart")).SetAttributeValue(Chart + "class", "chart:line");
        var first = document.Descendants(Style + "style").Single(style => (string?)style.Attribute(Style + "name") == "First");
        XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        var paint = Assert.Single(first.Elements(Style + "graphic-properties"));
        paint.Attribute(draw + "fill")?.Remove();
        paint.Attribute(draw + "fill-color")?.Remove();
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

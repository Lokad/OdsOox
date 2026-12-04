using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetDateColumnChartTests
{
    private const string Source = "live-column-charts.ods.xml";
    private const string SourceChart = "Quarterly results/content.xml";
    private const string TargetChart = "xl/charts/chart1.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace CalcChart = "http://openoffice.org/2010/chart";
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    [Fact]
    public async Task AutomaticColumnsKeepLiveNumericDatesAndBetweenCategoryCrossing()
    {
        using var source = await DateColumnSourceAsync("automatic");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(package, TargetChart);
        var plot = Assert.Single(chart.Descendants(C + "barChart"));
        Assert.Equal("col", (string?)plot.Element(C + "barDir")?.Attribute("val"));
        Assert.Equal("clustered", (string?)plot.Element(C + "grouping")?.Attribute("val"));
        Assert.Empty(chart.Descendants(C + "catAx"));
        var date = Assert.Single(chart.Descendants(C + "dateAx"));
        Assert.Equal("1", (string?)date.Element(C + "numFmt")?.Attribute("sourceLinked"));
        Assert.Equal("1", (string?)date.Element(C + "auto")?.Attribute("val"));
        Assert.Null(date.Element(C + "majorUnit"));
        Assert.Null(date.Element(C + "minorUnit"));
        var value = Assert.Single(chart.Descendants(C + "valAx"));
        Assert.Equal("between", (string?)value.Element(C + "crossBetween")?.Attribute("val"));
        Assert.Equal((string?)value.Element(C + "axId")?.Attribute("val"), (string?)date.Element(C + "crossAx")?.Attribute("val"));
        Assert.Equal((string?)date.Element(C + "axId")?.Attribute("val"), (string?)value.Element(C + "crossAx")?.Attribute("val"));
        var series = plot.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "'Chart data'!$B$2:$B$4", "'Chart data'!$C$2:$C$4" },
            series.Select(item => ChartReference(item, "val", "numRef")));
        Assert.Equal(new[] { "'Chart data'!$B$1", "'Chart data'!$C$1" },
            series.Select(item => ChartReference(item, "tx", "strRef")));
        Assert.All(series, item => Assert.Equal("'Chart data'!$A$2:$A$4", ChartReference(item, "cat", "numRef")));
        var worksheet = SpreadsheetConversionTests.ReadXml(package, "xl/worksheets/sheet2.xml");
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var serials = worksheet.Descendants(spreadsheet + "c")
            .Where(cell => (string?)cell.Attribute("r") is "A2" or "A3" or "A4").ToArray();
        Assert.Equal(new[] { "45658", "45660", "45665" },
            serials.Select(cell => (string?)cell.Element(spreadsheet + "v")));
        Assert.All(serials, cell => Assert.True((string?)cell.Attribute("t") is null or "n"));

        static string? ChartReference(XElement series, string field, string carrier) =>
            (string?)series.Element(C + field)?.Element(C + carrier)?.Element(C + "f");
    }

    [Theory]
    [InlineData("2", "days", null, null)]
    [InlineData("3", "days", "1", "days")]
    [InlineData(null, null, "1", "days")]
    [InlineData("3", "months", "1", "months")]
    [InlineData("2", "years", "1", "years")]
    [InlineData("2", "years", "6", "months")]
    public async Task CalendarIntervalsKeepIndependentNativeCountsAndUnits(
        string? major, string? majorUnit, string? minor, string? minorUnit)
    {
        using var source = await DateColumnSourceAsync("automatic", major, majorUnit, minor, minorUnit);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(package, TargetChart);
        var date = Assert.Single(chart.Descendants(C + "dateAx"));
        Assert.Equal(major, (string?)date.Element(C + "majorUnit")?.Attribute("val"));
        Assert.Equal(majorUnit, (string?)date.Element(C + "majorTimeUnit")?.Attribute("val"));
        Assert.Equal(minor, (string?)date.Element(C + "minorUnit")?.Attribute("val"));
        Assert.Equal(minorUnit, (string?)date.Element(C + "minorTimeUnit")?.Attribute("val"));
        Assert.Null(date.Element(C + "baseTimeUnit"));
        Assert.Equal("1", (string?)date.Element(C + "numFmt")?.Attribute("sourceLinked"));
        Assert.Equal(2, chart.Descendants(C + "cat").Elements(C + "numRef").Count());
        Assert.Equal("between", (string?)chart.Descendants(C + "crossBetween").Single().Attribute("val"));
    }

    [Theory]
    [InlineData("foreign unit", "supports automatic spacing or positive whole-day")]
    [InlineData("missing count", "supports automatic spacing or positive whole-day")]
    [InlineData("zero minor", "supports automatic spacing or positive whole-day")]
    [InlineData("horizontal", "requires an automatic clustered column plot")]
    [InlineData("stacked", "requires an automatic clustered column plot")]
    [InlineData("manual", "requires an automatic clustered column plot")]
    public async Task UnqualifiedDateColumnsReportFallbackAndKeepTheCategoryReferences(string profile, string message)
    {
        using var source = await DateColumnSourceAsync(profile);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(message, error.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == SourceChart && diagnostic.Message.Contains(message, StringComparison.Ordinal));
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(package, TargetChart);
        Assert.Empty(chart.Descendants(C + "dateAx"));
        Assert.Single(chart.Descendants(C + "catAx"));
        Assert.Equal(2, chart.Descendants(C + "cat").Elements(C + "strRef").Count());
    }

    private static Task<MemoryStream> DateColumnSourceAsync(string profile) =>
        DateColumnSourceAsync(profile, null, null, null, null);

    private static Task<MemoryStream> DateColumnSourceAsync(string profile,
        string? major, string? majorUnit, string? minor, string? minorUnit) => SpreadsheetChartTests.AlterAsync(zip =>
    {
        var document = SpreadsheetConversionTests.ReadXml(zip, SourceChart);
        var plot = Assert.Single(document.Descendants(Chart + "plot-area"));
        var axis = Assert.Single(plot.Elements(Chart + "axis"), node => (string?)node.Attribute(Chart + "dimension") == "x");
        axis.SetAttributeValue(Chart + "axis-type", "auto");
        axis.SetAttributeValue(CalcChart + "axis-type", "date");
        axis.SetAttributeValue(Chart + "style-name", "DateAxis");
        if (profile == "foreign unit") { (major, majorUnit) = ("2", "quarters"); }
        if (profile == "missing count") { majorUnit = "days"; }
        if (profile == "zero minor") { (major, majorUnit, minor, minorUnit) = ("2", "days", "0", "days"); }
        var scale = new XElement(CalcChart + "date-scale");
        scale.SetAttributeValue(Chart + "major-interval-value", major);
        scale.SetAttributeValue(Chart + "major-interval-unit", majorUnit);
        scale.SetAttributeValue(Chart + "minor-interval-value", minor);
        scale.SetAttributeValue(Chart + "minor-interval-unit", minorUnit);
        if (scale.HasAttributes) { axis.AddFirst(scale); }
        var styles = new XElement(Office + "automatic-styles",
            new XElement(Number + "date-style", new XAttribute(Style + "name", "Dates"),
                new XElement(Number + "year", new XAttribute(Number + "style", "long")), new XElement(Number + "text", "-"),
                new XElement(Number + "month", new XAttribute(Number + "style", "long")), new XElement(Number + "text", "-"),
                new XElement(Number + "day", new XAttribute(Number + "style", "long"))),
            new XElement(Style + "style", new XAttribute(Style + "name", "DateAxis"), new XAttribute(Style + "family", "chart"),
                new XAttribute(Style + "data-style-name", "Dates"),
                new XElement(Style + "chart-properties", new XAttribute(Chart + "display-label", "true"),
                    new XAttribute(Chart + "link-data-style-to-source", "true"))));
        Assert.IsType<XElement>(document.Root).AddFirst(styles);
        if (profile is "horizontal" or "stacked")
        {
            plot.SetAttributeValue(Chart + "style-name", "ColumnPlot");
            styles.Add(new XElement(Style + "style", new XAttribute(Style + "name", "ColumnPlot"),
                new XAttribute(Style + "family", "chart"),
                new XElement(Style + "chart-properties", new XAttribute(Chart + (profile == "horizontal" ? "vertical" : "stacked"), "true"))));
        }
        if (profile == "manual")
        {
            plot.SetAttributeValue(Svg + "x", "2cm");
            plot.SetAttributeValue(Svg + "y", "1cm");
            plot.SetAttributeValue(Svg + "width", "8cm");
            plot.SetAttributeValue(Svg + "height", "6cm");
        }
        SpreadsheetChartTests.Write(zip, SourceChart, document);

        var sheet = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
        var data = Assert.Single(sheet.Descendants(Table + "table"), node => (string?)node.Attribute(Table + "name") == "Chart data");
        var dates = new[] { "2025-01-01", "2025-01-03", "2025-01-08" };
        foreach (var (row, date) in data.Elements(Table + "table-row").Skip(1).Zip(dates))
        {
            var cell = row.Elements(Table + "table-cell").First();
            cell.SetAttributeValue(Office + "string-value", null);
            cell.SetAttributeValue(Office + "value-type", "date");
            cell.SetAttributeValue(Office + "date-value", date);
        }
        SpreadsheetChartTests.Write(zip, "content.xml", sheet);
    }, Source);
}

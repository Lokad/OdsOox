using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetDateLineChartTests
{
    private const string Source = "live-line-charts.ods.xml";
    private const string ChartPart = "LabeledLine/content.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace CalcChart = "http://openoffice.org/2010/chart";
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData(2, "days", null, null)]
    [InlineData(4, "days", 1, "days")]
    [InlineData(null, null, 15, "days")]
    [InlineData(1, "months", null, null)]
    [InlineData(2, "months", 1, "months")]
    [InlineData(2, "months", 15, "days")]
    [InlineData(45, "days", 1, "months")]
    [InlineData(null, null, 1, "months")]
    [InlineData(1, "years", null, null)]
    [InlineData(2, "years", 1, "years")]
    [InlineData(2, "years", 6, "months")]
    [InlineData(24, "months", 1, "years")]
    [InlineData(null, null, 1, "years")]
    public async Task DateAxisSharesLiveNumericCategoriesAcrossLineSeries(
        int? majorCount, string? majorUnit, int? minorCount, string? minorUnit)
    {
        using var source = await DateLineSourceAsync("qualified", majorCount, majorUnit, minorCount, minorUnit, null, null, null);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var date = Assert.Single(target.Descendants(C + "dateAx"));
        Assert.Equal("1", (string?)date.Element(C + "numFmt")?.Attribute("sourceLinked"));
        Assert.Equal("1", (string?)date.Element(C + "auto")?.Attribute("val"));
        Assert.Equal(majorCount, (int?)date.Element(C + "majorUnit")?.Attribute("val"));
        Assert.Equal(majorUnit, (string?)date.Element(C + "majorTimeUnit")?.Attribute("val"));
        Assert.Equal(minorCount, (int?)date.Element(C + "minorUnit")?.Attribute("val"));
        Assert.Equal(minorUnit, (string?)date.Element(C + "minorTimeUnit")?.Attribute("val"));
        Assert.Equal("in", (string?)date.Element(C + "minorTickMark")?.Attribute("val"));
        Assert.Single(date.Elements(C + "minorGridlines"));
        var value = Assert.Single(target.Descendants(C + "valAx"));
        Assert.Equal((string?)value.Element(C + "axId")?.Attribute("val"), (string?)date.Element(C + "crossAx")?.Attribute("val"));
        Assert.Equal((string?)date.Element(C + "axId")?.Attribute("val"), (string?)value.Element(C + "crossAx")?.Attribute("val"));
        var series = target.Descendants(C + "lineChart").Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "'Trend data'!$B$2:$B$4", "'Trend data'!$C$2:$C$4" },
            series.Select(item => (string?)item.Element(C + "val")?.Element(C + "numRef")?.Element(C + "f")));
        Assert.Equal(new[] { "'Trend data'!$B$1", "'Trend data'!$C$1" },
            series.Select(item => (string?)item.Element(C + "tx")?.Element(C + "strRef")?.Element(C + "f")));
        Assert.All(series, item => Assert.Equal("'Trend data'!$A$2:$A$4",
            (string?)item.Element(C + "cat")?.Element(C + "numRef")?.Element(C + "f")));
        Assert.Empty(target.Descendants(C + "catAx"));
    }

    [Theory]
    [InlineData("45658", null)]
    [InlineData(null, "45669")]
    [InlineData("45658", "45669")]
    public async Task DateAxisKeepsIndependentFixedEndpoints(string? minimum, string? maximum)
    {
        using var source = await DateLineSourceAsync("qualified", 2, "days", null, null, minimum, maximum, null);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var date = Assert.Single(target.Descendants(C + "dateAx"));
        var scale = Assert.Single(date.Elements(C + "scaling"));
        Assert.Equal(minimum, (string?)scale.Element(C + "min")?.Attribute("val"));
        Assert.Equal(maximum, (string?)scale.Element(C + "max")?.Attribute("val"));
        Assert.Equal("2", (string?)date.Element(C + "majorUnit")?.Attribute("val"));
        Assert.Equal("days", (string?)date.Element(C + "majorTimeUnit")?.Attribute("val"));
        Assert.Empty(target.Descendants(C + "catAx"));
        Assert.Equal(2, target.Descendants(C + "cat").Elements(C + "numRef").Count());
    }

    [Theory]
    [InlineData("fractional bounds", "Text categories are used", null, null, null, null)]
    [InlineData("short", "equal worksheet ranges", null, null, null, null)]
    [InlineData("trendline", "straight series without trendlines", null, null, null, null)]
    [InlineData("quarters", "positive whole-day, whole-month or whole-year intervals", 1, "quarters", null, null)]
    [InlineData("zero-months", "positive whole-day, whole-month or whole-year intervals", 0, "months", null, null)]
    [InlineData("missing-minor-count", "positive whole-day, whole-month or whole-year intervals", null, null, null, "days")]
    [InlineData("missing-major-unit", "positive whole-day, whole-month or whole-year intervals", 2, null, 1, "months")]
    public async Task UnqualifiedDateAxesFallBackToTextAfterDiagnostics(
        string profile, string message, int? majorCount, string? majorUnit, int? minorCount, string? minorUnit)
    {
        using var source = await DateLineSourceAsync(profile, majorCount, majorUnit, minorCount, minorUnit,
            profile == "fractional bounds" ? "45658.5" : null, null, null);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(message, failure.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, item => item.Part == ChartPart && item.Message.Contains(message, StringComparison.Ordinal));
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Empty(target.Descendants(C + "dateAx"));
        Assert.Single(target.Descendants(C + "catAx"));
        Assert.Equal(2, target.Descendants(C + "cat").Elements(C + "strRef").Count());
    }

    [Theory]
    [InlineData("cubic-spline", null, true)]
    [InlineData("b-spline", null, false)]
    [InlineData("cubic-spline", "45658", false)]
    public async Task AnnualDateLineKeepsItsCalendarOnlyForTheQualifiedCubicSpline(
        string interpolation, string? minimum, bool keepsCalendar)
    {
        using var source = await DateLineSourceAsync(interpolation, 1, "years", null, null, minimum, null, null);
        await AssertCubicCalendarAsync(source, keepsCalendar, "years", null);
    }

    [Theory]
    [InlineData("months", true)]
    [InlineData(null, false)]
    [InlineData("days", false)]
    public async Task MonthlyCubicLineRequiresAnExplicitMonthBase(string? baseUnit, bool keepsCalendar)
    {
        using var source = await DateLineSourceAsync("cubic-spline", 1, "months", null, null, null, null, baseUnit);
        await AssertCubicCalendarAsync(source, keepsCalendar, "months", baseUnit);
    }

    [Theory]
    [InlineData("days", true)]
    [InlineData(null, false)]
    public async Task DailyCubicLineRequiresAnExplicitDayBase(string? baseUnit, bool keepsCalendar)
    {
        using var source = await DateLineSourceAsync("cubic-spline", 1, "days", null, null, null, null, baseUnit);
        await AssertCubicCalendarAsync(source, keepsCalendar, "days", baseUnit);
    }

    private static async Task AssertCubicCalendarAsync(MemoryStream source, bool keepsCalendar, string majorUnit, string? baseUnit)
    {
        const string approximation = "Native chart smoothing approximates the ODF spline.";
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(approximation, failure.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        if (keepsCalendar)
        {
            Assert.Single(diagnostics.Diagnostics);
        }
        else
        {
            Assert.Contains(diagnostics.Diagnostics, item => item.Message.Contains("Text categories are used.", StringComparison.Ordinal));
        }
        Assert.Contains(approximation, diagnostics.Diagnostics[0].Message, StringComparison.Ordinal);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var line = Assert.Single(target.Descendants(C + "lineChart"));
        Assert.All(line.Descendants(C + "smooth"), entry => Assert.Equal("1", (string?)entry.Attribute("val")));
        Assert.Equal(3, line.Descendants(C + "smooth").Count());
        if (keepsCalendar)
        {
            var date = Assert.Single(target.Descendants(C + "dateAx"));
            Assert.Equal("1", (string?)date.Element(C + "majorUnit")?.Attribute("val"));
            Assert.Equal(majorUnit, (string?)date.Element(C + "majorTimeUnit")?.Attribute("val"));
            Assert.Equal(baseUnit, (string?)date.Element(C + "baseTimeUnit")?.Attribute("val"));
            Assert.All(line.Descendants(C + "cat"), entry => Assert.Equal("'Trend data'!$A$2:$A$4",
                entry.Element(C + "numRef")?.Element(C + "f")?.Value));
        }
        else
        {
            Assert.Empty(target.Descendants(C + "dateAx"));
            Assert.Single(target.Descendants(C + "catAx"));
        }
    }

    private static Task<MemoryStream> DateLineSourceAsync(
        string profile, int? majorCount, string? majorUnit, int? minorCount, string? minorUnit,
        string? minimum, string? maximum, string? baseTimeUnit) => SpreadsheetChartTests.AlterAsync(zip =>
    {
        var document = SpreadsheetConversionTests.ReadXml(zip, ChartPart);
        var category = Assert.Single(document.Descendants(Chart + "categories"));
        var axis = Assert.IsType<XElement>(category.Parent);
        axis.SetAttributeValue(CalcChart + "axis-type", "date");
        if (profile != "short") { category.SetAttributeValue(Table + "cell-range-address", "'Trend data'.A2:A4"); }
        if (majorCount.HasValue || majorUnit is not null || minorCount.HasValue || minorUnit is not null)
        {
            axis.AddFirst(new XElement(CalcChart + "date-scale",
                baseTimeUnit is not null ? new XAttribute(Chart + "base-time-unit", baseTimeUnit) : null,
                majorCount.HasValue ? new XAttribute(Chart + "major-interval-value", majorCount.Value) : null,
                majorUnit is not null ? new XAttribute(Chart + "major-interval-unit", majorUnit) : null,
                minorCount.HasValue ? new XAttribute(Chart + "minor-interval-value", minorCount.Value) : null,
                minorUnit is not null ? new XAttribute(Chart + "minor-interval-unit", minorUnit) : null));
        }
        var styles = Assert.Single(document.Descendants(Office + "automatic-styles"));
        if (profile != "trendline")
        {
            document.Descendants(Chart + "regression-curve").Remove();
            styles.Elements(Style + "style").Where(item => (string?)item.Attribute(Style + "name") == "CategoryFit").Remove();
        }
        if (profile is "cubic-spline" or "b-spline")
        {
            var plot = Assert.Single(document.Descendants(Chart + "plot-area"));
            var plotStyle = Assert.Single(styles.Elements(Style + "style"), item =>
                (string?)item.Attribute(Style + "name") == (string?)plot.Attribute(Chart + "style-name"));
            Assert.Single(plotStyle.Elements(Style + "chart-properties")).SetAttributeValue(Chart + "interpolation", profile);
        }

        var axisStyle = Assert.Single(styles.Elements(Style + "style"), item =>
            (string?)item.Attribute(Style + "name") == (string?)axis.Attribute(Chart + "style-name"));
        axisStyle.SetAttributeValue(Style + "data-style-name", "Dates");
        var axisProperties = Assert.Single(axisStyle.Elements(Style + "chart-properties"));
        axisProperties.SetAttributeValue(Chart + "link-data-style-to-source", "true");
        axisProperties.SetAttributeValue(Chart + "minimum", minimum);
        axisProperties.SetAttributeValue(Chart + "maximum", maximum);
        styles.AddFirst(new XElement(Number + "date-style", new XAttribute(Style + "name", "Dates"),
            new XElement(Number + "year", new XAttribute(Number + "style", "long")), new XElement(Number + "text", "-"),
            new XElement(Number + "month", new XAttribute(Number + "style", "long")), new XElement(Number + "text", "-"),
            new XElement(Number + "day", new XAttribute(Number + "style", "long"))));
        SpreadsheetChartTests.Write(zip, ChartPart, document);

        var sheet = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
        var data = Assert.Single(sheet.Descendants(Table + "table"), item => (string?)item.Attribute(Table + "name") == "Trend data");
        var days = new[] { "2025-01-01", "2025-01-03", "2025-01-08" };
        foreach (var (row, day) in data.Elements(Table + "table-row").Skip(1).Zip(days))
        {
            var cell = row.Elements(Table + "table-cell").First();
            cell.SetAttributeValue(Office + "string-value", null);
            cell.SetAttributeValue(Office + "value-type", "date");
            cell.SetAttributeValue(Office + "date-value", day);
        }
        SpreadsheetChartTests.Write(zip, "content.xml", sheet);
    }, Source);
}

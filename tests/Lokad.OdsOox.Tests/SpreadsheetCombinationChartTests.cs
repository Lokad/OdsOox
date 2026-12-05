using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetCombinationChartFixture() : SemanticFeatureFixture("live-column-line-chart.ods.xml",
    "features/live-column-line-chart-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetStackedColumnLineChartFixture() : SemanticFeatureFixture("stacked-column-line-chart.ods.xml",
    "features/stacked-column-line-chart-expectations.json", ["content", "bindings", "layout"]);

public sealed class SpreadsheetCombinationChartTests(SpreadsheetCombinationChartFixture fixture,
    SpreadsheetStackedColumnLineChartFixture stacked) : IClassFixture<SpreadsheetCombinationChartFixture>,
    IClassFixture<SpreadsheetStackedColumnLineChartFixture>
{
    private const string Source = "live-column-line-chart.ods.xml";
    private const string SecondarySource = "secondary-column-line-chart.ods.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace CalcChart = "http://openoffice.org/2010/chart";
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    [Fact]
    public Task AlteredLineGroupingFailsOnlyLayout()
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart1.xml",
            chart => chart.Descendants(C + "lineChart").Single().Element(C + "grouping")!.SetAttributeValue("val", "stacked"),
            "layout", "The chart plot layout differs.");

    [Fact]
    public Task ReboundLineSeriesFailsOnlyBindings()
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart1.xml",
            chart => chart.Descendants(C + "lineChart").Single().Descendants(C + "val").Last()
                .Descendants(C + "f").Single().Value = "'Chart data'!$B$2:$B$4",
            "bindings", "The live chart values reference differs.");

    [Fact]
    public Task UnstackingTheColumnsFailsOnlyLayout()
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(stacked, "xl/charts/chart1.xml",
            chart => chart.Descendants(C + "barChart").Single().Element(C + "grouping")!.SetAttributeValue("val", "clustered"),
            "layout", "The chart plot layout differs.");

    [Fact]
    public Task InvertingNegativeColumnPaintFailsOnlyLayout()
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart1.xml",
            chart => chart.Descendants(C + "invertIfNegative").Single().SetAttributeValue("val", "1"),
            "layout", "The chart plot layout differs.");

    [Fact]
    public async Task ClusteredColumnsAndPrimaryLinesShareTheLiveCategoryHierarchy()
    {
        using var source = await WithCategoryHierarchyAsync(Source, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var area = Assert.Single(chart.Descendants(C + "plotArea"));
        var categoryAxis = Assert.Single(area.Elements(C + "catAx"));
        var valueAxis = Assert.Single(area.Elements(C + "valAx"));
        Assert.Equal("0", (string?)Assert.Single(categoryAxis.Elements(C + "noMultiLvlLbl")).Attribute("val"));
        var axes = new[] { (string?)categoryAxis.Element(C + "axId")?.Attribute("val"), (string?)valueAxis.Element(C + "axId")?.Attribute("val") };
        var columns = Assert.Single(area.Elements(C + "barChart"));
        var lines = Assert.Single(area.Elements(C + "lineChart"));
        Assert.Single(columns.Elements(C + "ser"));
        Assert.Equal(2, lines.Elements(C + "ser").Count());
        Assert.Equal(new[] { "'Chart data'!$B$2:$B$4", "'Chart data'!$C$2:$C$4", "'Chart data'!$D$2:$D$4" },
            area.Descendants(C + "val").Elements(C + "numRef").Elements(C + "f").Select(formula => formula.Value));
        foreach (var group in new[] { columns, lines })
        {
            Assert.Equal(axes, group.Elements(C + "axId").Select(axis => (string?)axis.Attribute("val")));
            foreach (var series in group.Elements(C + "ser"))
            {
                var categories = Assert.Single(series.Elements(C + "cat"));
                var reference = Assert.Single(categories.Elements());
                Assert.Equal(C + "multiLvlStrRef", reference.Name);
                Assert.Equal("'Chart data'!$A$2:$B$4", (string?)reference.Element(C + "f"));
            }
        }
    }

    [Theory]
    [InlineData("stacked-column-line-chart.ods.xml", false, "require clustered columns")]
    [InlineData("secondary-column-line-chart.ods.xml", true, "equally sized worksheet series in one direction")]
    [InlineData(Source, true, "equally sized worksheet series in one direction")]
    public async Task UnqualifiedHierarchicalCombinationsStillRequireLossPermission(string fixturePath, bool shortLine, string message)
    {
        using var source = await WithCategoryHierarchyAsync(fixturePath, shortLine);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(message, failure.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("vertical")]
    [InlineData("percentage")]
    [InlineData("attached-axis")]
    [InlineData("order")]
    public async Task UnqualifiedCombinationsRequireLossPermission(string change)
    {
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Chart1/content.xml";
            var definition = SpreadsheetConversionTests.ReadXml(zip, part);
            var series = definition.Descendants(Chart + "series").ToArray();
            if (change == "attached-axis")
            {
                series[1].SetAttributeValue(Chart + "attached-axis", "other");
            }
            else if (change == "order")
            {
                series[2].AddAfterSelf(new XElement(series[0]));
                series[0].Remove();
            }
            else
            {
                var plot = definition.Descendants(Style + "style").First(element => (string?)element.Attribute(Style + "name") == "Plot");
                plot.Element(Style + "chart-properties")!.SetAttributeValue(Chart + change, "true");
            }
            SpreadsheetChartTests.Write(zip, part, definition);
        }, Source);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == "Chart1/content.xml" &&
            diagnostic.Message.Contains(change == "attached-axis" ? "explicit alternate axes" : "clustered or stacked columns followed by lines",
                StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var target = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.DoesNotContain(target.Entries, entry => entry.FullName.StartsWith("xl/charts/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, null, null)]
    [InlineData(false, 2, 1)]
    [InlineData(true, null, null)]
    public async Task SingleAxisClusteredCombinationsShareTheLiveDateAxis(bool stackedColumns, int? majorYears, int? minorYears)
    {
        using var source = await WithCalendarAsync(Source, stackedColumns, majorYears, minorYears);
        if (stackedColumns)
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Contains("A column date axis requires an automatic clustered column plot", failure.Diagnostic.Message, StringComparison.Ordinal);
            return;
        }

        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var area = Assert.Single(chart.Descendants(C + "plotArea"));
        var category = Assert.Single(area.Elements(C + "dateAx"));
        var value = Assert.Single(area.Elements(C + "valAx"));
        Assert.Empty(area.Elements(C + "catAx"));
        Assert.Equal("1", category.Element(C + "numFmt")?.Attribute("sourceLinked")?.Value);
        Assert.Equal(majorYears, (int?)category.Element(C + "majorUnit")?.Attribute("val"));
        Assert.Equal(minorYears, (int?)category.Element(C + "minorUnit")?.Attribute("val"));
        Assert.Equal(majorYears.HasValue ? "years" : null, category.Element(C + "majorTimeUnit")?.Attribute("val")?.Value);
        Assert.Equal(minorYears.HasValue ? "years" : null, category.Element(C + "minorTimeUnit")?.Attribute("val")?.Value);
        var axisIds = new[] { category.Element(C + "axId")?.Attribute("val")?.Value, value.Element(C + "axId")?.Attribute("val")?.Value };
        Assert.Equal(axisIds[1], category.Element(C + "crossAx")?.Attribute("val")?.Value);
        Assert.Equal(axisIds[0], value.Element(C + "crossAx")?.Attribute("val")?.Value);
        var columns = Assert.Single(area.Elements(C + "barChart"));
        var lines = Assert.Single(area.Elements(C + "lineChart"));
        Assert.Single(columns.Elements(C + "ser"));
        Assert.Equal(2, lines.Elements(C + "ser").Count());
        foreach (var group in new[] { columns, lines })
        {
            Assert.Equal(axisIds, group.Elements(C + "axId").Select(axis => axis.Attribute("val")?.Value));
            Assert.All(group.Elements(C + "ser"), item =>
                Assert.Equal("'Chart data'!$A$2:$A$4", item.Element(C + "cat")?.Element(C + "numRef")?.Element(C + "f")?.Value));
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(2, 1)]
    public async Task SecondaryLinesFollowTheColumnCalendarWhileKeepingTheirValueAxis(int? majorYears, int? minorYears)
    {
        using var source = await WithCalendarAsync(SecondarySource, false, majorYears, minorYears);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var area = Assert.Single(chart.Descendants(C + "plotArea"));
        var visible = Assert.Single(area.Elements(C + "dateAx"));
        var mirror = Assert.Single(area.Elements(C + "catAx"));
        Assert.Equal("1", visible.Element(C + "numFmt")?.Attribute("sourceLinked")?.Value);
        Assert.Equal("1", mirror.Element(C + "delete")?.Attribute("val")?.Value);
        Assert.Equal(majorYears, (int?)visible.Element(C + "majorUnit")?.Attribute("val"));
        Assert.Equal(minorYears, (int?)visible.Element(C + "minorUnit")?.Attribute("val"));
        var values = area.Elements(C + "valAx").ToArray();
        Assert.Equal(new[] { "l", "r" }, values.Select(v => v.Element(C + "axPos")?.Attribute("val")?.Value));
        Assert.Equal(new[] { "0", "500" }, values.Select(v => v.Element(C + "scaling")?.Element(C + "min")?.Attribute("val")?.Value));
        var columns = Assert.Single(area.Elements(C + "barChart"));
        var line = Assert.Single(area.Elements(C + "lineChart"));
        foreach (var (group, horizontal, vertical) in new[] { (columns, visible, values[0]), (line, mirror, values[1]) })
        {
            var horizontalId = horizontal.Element(C + "axId")?.Attribute("val")?.Value;
            var verticalId = vertical.Element(C + "axId")?.Attribute("val")?.Value;
            Assert.Equal(new[] { horizontalId, verticalId }, group.Elements(C + "axId").Select(axis => axis.Attribute("val")?.Value));
            Assert.Equal(horizontalId, vertical.Element(C + "crossAx")?.Attribute("val")?.Value);
            Assert.Equal(verticalId, horizontal.Element(C + "crossAx")?.Attribute("val")?.Value);
            var series = Assert.Single(group.Elements(C + "ser"));
            Assert.Equal("'Chart data'!$A$2:$A$4", series.Element(C + "cat")?.Element(C + "numRef")?.Element(C + "f")?.Value);
        }
    }

    private static Task<MemoryStream> WithCalendarAsync(string fixturePath, bool stackedColumns, int? majorYears, int? minorYears)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Chart1/content.xml";
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var category = Assert.Single(chart.Descendants(Chart + "categories"));
            var axis = Assert.IsType<XElement>(category.Parent);
            axis.SetAttributeValue(CalcChart + "axis-type", "date");
            axis.SetAttributeValue(Chart + "style-name", "DateAxis");
            if (majorYears.HasValue && minorYears.HasValue)
            {
                axis.AddFirst(new XElement(CalcChart + "date-scale",
                    new XAttribute(Chart + "major-interval-unit", "years"), new XAttribute(Chart + "major-interval-value", majorYears.Value),
                    new XAttribute(Chart + "minor-interval-unit", "years"), new XAttribute(Chart + "minor-interval-value", minorYears.Value)));
            }
            var styles = Assert.Single(chart.Descendants(Office + "automatic-styles"));
            styles.AddFirst(new XElement(Number + "date-style", new XAttribute(Style + "name", "Dates"),
                new XElement(Number + "year", new XAttribute(Number + "style", "long"))));
            styles.Add(new XElement(Style + "style", new XAttribute(Style + "name", "DateAxis"),
                new XAttribute(Style + "family", "chart"), new XAttribute(Style + "data-style-name", "Dates"),
                new XElement(Style + "chart-properties", new XAttribute(Chart + "link-data-style-to-source", "true"))));
            if (fixturePath == SecondarySource)
            {
                Assert.Single(chart.Descendants(Chart + "series"), item => (string?)item.Attribute(Chart + "style-name") == "Third").Remove();
                Assert.Single(styles.Elements(Style + "style"), item => (string?)item.Attribute(Style + "name") == "Third").Remove();
                Assert.Single(styles.Elements(Style + "style"), item => (string?)item.Attribute(Style + "name") == "Axis").Remove();
            }
            if (stackedColumns)
            {
                var plot = Assert.Single(styles.Elements(Style + "style"), item => (string?)item.Attribute(Style + "name") == "Plot");
                Assert.Single(plot.Elements(Style + "chart-properties")).SetAttributeValue(Chart + "stacked", "true");
            }
            SpreadsheetChartTests.Write(zip, part, chart);

            var content = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
            var data = Assert.Single(content.Descendants(Table + "table"), item => (string?)item.Attribute(Table + "name") == "Chart data");
            foreach (var (row, day) in data.Elements(Table + "table-row").Skip(1).Zip(new[] { "2020-02-29", "2021-06-07", "2024-02-29" }))
            {
                var cell = row.Elements(Table + "table-cell").First();
                cell.SetAttributeValue(Office + "string-value", null);
                cell.SetAttributeValue(Office + "value-type", "date");
                cell.SetAttributeValue(Office + "date-value", day);
            }
            SpreadsheetChartTests.Write(zip, "content.xml", content);
        }, fixturePath);

    private static Task<MemoryStream> WithCategoryHierarchyAsync(string fixturePath, bool shortLine) => SpreadsheetChartTests.AlterAsync(zip =>
    {
        const string part = "Chart1/content.xml";
        var chart = SpreadsheetConversionTests.ReadXml(zip, part);
        chart.Descendants(Chart + "categories").Single().SetAttributeValue(Table + "cell-range-address", "'Chart data'.A2:B4");
        if (shortLine)
        { chart.Descendants(Chart + "series").Last().SetAttributeValue(Chart + "values-cell-range-address", "'Chart data'.D2:D3"); }
        SpreadsheetChartTests.Write(zip, part, chart);
    }, fixturePath);
}

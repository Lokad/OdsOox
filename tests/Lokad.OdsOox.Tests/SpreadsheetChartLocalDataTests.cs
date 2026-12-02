using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetChartLocalDataTests
{
    private const string Part = "Quarterly results/content.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";

    [Theory]
    [InlineData("Planned & current", "72.125")]
    [InlineData("Rebound plan", "-88.50")]
    public async Task ChartLocalCellsStayEditableAndSeparateFromTheSameNamedWorksheet(string name, string value)
    {
        using var source = await LocalChartAsync(name, value, "complete");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None);
        Assert.Empty(diagnostics.Diagnostics);
        Assert.Equal(0, budget.Current);
        source.Position = 0;
        using var repeated = await SpreadsheetFormulaTests.Convert(source);
        Assert.Equal(output.ToArray(), repeated.ToArray());
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
        Assert.Equal(new[] { "Dashboard", "local-table" }, workbook.Descendants(S + "sheet").Select(s => (string?)s.Attribute("name")));
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var series = chart.Descendants(C + "ser").ToArray();
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Equal(new[] { name, "Actual" }, series.Select(s => s.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.All(series, s => Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(s, "strLit")));
        Assert.Equal(new[] { "10", value, "15" }, Points(series[0], "numLit"));
        Assert.Equal(new[] { "8", "13", "14" }, Points(series[1], "numLit"));
        var ordinary = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
        Assert.Equal("12", ordinary.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B3").Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("foreign-series")]
    [InlineData("surplus-row")]
    [InlineData("repeated-series")]
    [InlineData("formatted-number")]
    [InlineData("formula-cell")]
    [InlineData("escaped-category")]
    public async Task UnrepresentedOrFormattedChartLocalCellsDiagnoseAndOmitTheChart(string mutation)
    {
        using var source = await LocalChartAsync("Planned", "72", mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal(Part, Assert.Single(diagnostics.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
        diagnostics.Diagnostics.Clear();
        output.SetLength(0);
        source.Position = 0;
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(Part, Assert.Single(diagnostics.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
    }

    [Fact]
    public async Task ChartLocalDataRefundsAdmissionsOnFailureAndCancellation()
    {
        using var source = await LocalChartAsync(new string('p', 4096), "72", "complete");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("complete", false)]
    [InlineData("outline", true)]
    public async Task NoOutlineRetainsAnOpaqueWhiteChartArea(string mutation, bool hasPaint)
    {
        using var source = await LocalChartAsync("Planned", "72", mutation);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var root = Assert.IsType<XElement>(chart.Root);
        Assert.Equal(2, root.Descendants(C + "numLit").Count());
        var paint = root.Element(C + "spPr");
        if (hasPaint)
        {
            Assert.NotNull(paint);
            Assert.Equal("FFFFFF", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
            Assert.NotNull(paint.Element(A + "ln")?.Element(A + "noFill"));
            Assert.Equal("0", (string?)paint.Element(A + "ln")?.Attribute("w"));
        }
        else { Assert.Null(paint); }
        Assert.Null(root.Descendants(C + "plotArea").Single().Element(C + "spPr"));
    }

    [Theory]
    [InlineData("outline-colored", "Only worksheet-linked")]
    [InlineData("outline-linked-y", "A chart-local table requires")]
    [InlineData("outline-text-properties", "text-properties")]
    public async Task OutlineOnlyAdmissionKeepsTheOtherChartDiagnostics(string mutation, string expectedMessage)
    {
        using var source = await LocalChartAsync("Planned", "72", mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var diagnostic = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Part, diagnostic.Part);
        Assert.Contains(expectedMessage, diagnostic.Message);
        Assert.Equal(0, budget.Current);
    }

    private static IEnumerable<string> Points(XElement series, string kind)
        => Assert.Single(series.Descendants(C + kind)).Elements(C + "pt").Select(p => p.Element(C + "v")?.Value ?? "");

    private static Task<MemoryStream> LocalChartAsync(string name, string value, string mutation)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            var book = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
            book.Descendants(Table + "table").Last().SetAttributeValue(Table + "name", "local-table");
            SpreadsheetChartTests.Write(zip, "content.xml", book);
            var document = SpreadsheetConversionTests.ReadXml(zip, Part);
            var chart = Assert.Single(document.Descendants(OdfChart + "chart"));
            chart.SetAttributeValue(Xlink + "href", ".");
            if (mutation.StartsWith("outline", StringComparison.Ordinal))
            {
                chart.SetAttributeValue(OdfChart + "style-name", "Outline");
                var graphics = new XElement(Style + "graphic-properties", new XAttribute(Draw + "stroke", "none"));
                if (mutation == "outline-colored")
                {
                    graphics.SetAttributeValue(Draw + "fill", "solid");
                    graphics.SetAttributeValue(Draw + "fill-color", "#71b9d2");
                }
                var style = new XElement(Style + "style", new XAttribute(Style + "name", "Outline"),
                    new XAttribute(Style + "family", "chart"), graphics);
                if (mutation == "outline-text-properties") { style.Add(new XElement(Style + "text-properties")); }
                Assert.IsType<XElement>(document.Root).AddFirst(new XElement(Office + "automatic-styles", style));
                if (mutation == "outline-linked-y")
                {
                    var y = Assert.Single(chart.Descendants(OdfChart + "axis"), a => (string?)a.Attribute(OdfChart + "dimension") == "y");
                    SpreadsheetChartTests.StyleProperties(document, y, "LocalAxis")
                        .SetAttributeValue(OdfChart + "link-data-style-to-source", "true");
                }
            }
            var categories = Assert.Single(chart.Descendants(OdfChart + "categories"));
            categories.SetAttributeValue(Table + "cell-range-address", "local-table.$A$2:.$A$4");
            var series = chart.Descendants(OdfChart + "series").ToArray();
            series[0].SetAttributeValue(OdfChart + "label-cell-address", "local-table.$B$1");
            series[0].SetAttributeValue(OdfChart + "values-cell-range-address",
                mutation == "foreign-series" ? "'Dashboard'.$B$2:.$B$4" : "local-table.$B$2:.$B$4");
            series[1].SetAttributeValue(OdfChart + "label-cell-address", "local-table.$C$1");
            series[1].SetAttributeValue(OdfChart + "values-cell-range-address",
                mutation == "repeated-series" ? "local-table.$B$2:.$B$4" : "local-table.$C$2:.$C$4");
            var specimen = Number(value);
            if (mutation == "formatted-number") { Assert.IsType<XElement>(specimen.Element(Text + "p")).Value = value + ".00"; }
            if (mutation == "formula-cell") { specimen.SetAttributeValue(Table + "formula", "of:=72"); }
            var rows = new XElement(Table + "table-rows",
                Row(String("Q1"), Number("10"), Number("8")),
                Row(String(mutation == "escaped-category" ? "East _x000D_ & été" : "Edited quarter"), specimen, Number("13")),
                Row(String("Q3"), Number("15"), Number("14")));
            if (mutation == "surplus-row") { rows.Add(Row(String("Unmapped"), Number("1"), Number("2"))); }
            chart.Add(new XElement(Table + "table", new XAttribute(Table + "name", "local-table"),
                new XElement(Table + "table-header-columns", new XElement(Table + "table-column")),
                new XElement(Table + "table-columns",
                    new XElement(Table + "table-column", new XAttribute(Table + "number-columns-repeated", "2"))),
                new XElement(Table + "table-header-rows",
                    Row(new XElement(Table + "table-cell", new XElement(Text + "p")), String(name), String("Actual"))),
                rows));
            SpreadsheetChartTests.Write(zip, Part, document);

            static XElement Row(params XElement[] cells) => new(Table + "table-row", cells);
            static XElement String(string text) => new(Table + "table-cell",
                new XAttribute(Office + "value-type", "string"), new XElement(Text + "p", text));
            static XElement Number(string text) => new(Table + "table-cell",
                new XAttribute(Office + "value-type", "float"), new XAttribute(Office + "value", text), new XElement(Text + "p", text));
        });
}

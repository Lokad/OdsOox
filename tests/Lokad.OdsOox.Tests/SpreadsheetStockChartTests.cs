using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetStockChartTests
{
    private const string Source = "live-column-line-chart.ods.xml";
    private const string Embedded = "Chart1/content.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    [Fact]
    public async Task CandlesKeepTheirWorksheetRolesAndSeparateGlyphPaint()
    {
        using var source = await SourceAsync("qualified");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var stock = Assert.Single(chart.Descendants(C + "stockChart"));
        Assert.Equal(new[] { "ser", "ser", "ser", "ser", "hiLowLines", "upDownBars", "axId", "axId" },
            stock.Elements().Select(item => item.Name.LocalName));
        var columns = new[] { "B", "D", "C", "E" };
        Assert.Equal(columns.SelectMany(col => new[]
        {
            $"'Chart data'!${col}$1", "'Chart data'!$A$2:$A$4", $"'Chart data'!${col}$2:${col}$4"
        }), stock.Descendants(C + "f").Select(formula => formula.Value));
        var wick = Assert.Single(stock.Descendants(C + "hiLowLines")).Element(C + "spPr")!.Element(A + "ln")!;
        Assert.Equal("11880", (string?)wick.Attribute("w"));
        Assert.Equal("7638E7", Rgb(wick));
        var up = Assert.Single(stock.Descendants(C + "upBars")).Element(C + "spPr")!;
        var down = Assert.Single(stock.Descendants(C + "downBars")).Element(C + "spPr")!;
        Assert.Equal("2BB673", Rgb(up));
        Assert.Equal("CC432E", Rgb(down));
        Assert.Equal("234567", Rgb(down.Element(A + "ln")!));
        Assert.Empty(chart.Descendants(C + "numLit"));
    }

    [Theory]
    [InlineData("hlc", "four equally sized role ranges")]
    [InlineData("volume", "Mixed series and explicit alternate axes")]
    [InlineData("opacity", "no qualified native paint")]
    [InlineData("short", "four equally sized role ranges")]
    [InlineData("legend", "and no legend")]
    public async Task UnqualifiedStockChartIsOmittedWithDiagnostic(string profile, string message)
    {
        using var source = await SourceAsync(profile);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(message, failure.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == Embedded
            && diagnostic.Message.Contains(message, StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
    }

    private static string? Rgb(XElement parent) =>
        (string?)parent.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val");

    private static Task<MemoryStream> SourceAsync(string profile) => SpreadsheetChartTests.AlterAsync(zip =>
    {
        var document = SpreadsheetConversionTests.ReadXml(zip, Embedded);
        var chart = Assert.Single(document.Descendants(Chart + "chart"));
        chart.SetAttributeValue(Chart + "class", "chart:stock");
        if (profile != "legend") { chart.Element(Chart + "legend")!.Remove(); }
        var styles = Assert.Single(document.Descendants(Office + "automatic-styles"));
        foreach (var old in styles.Elements().Skip(2).ToArray()) { old.Remove(); }
        var plot = Assert.Single(chart.Elements(Chart + "plot-area"));
        var plotProperties = SpreadsheetChartTests.StyleProperties(document, plot, "Plot");
        plotProperties.RemoveAttributes();
        if (profile != "hlc") { plotProperties.SetAttributeValue(Chart + "japanese-candle-stick", "true"); }
        plot.Elements(Chart + "series").Remove();
        foreach (var role in profile == "hlc" ? "CDE" : "BCDE")
        {
            var series = new XElement(Chart + "series", new XAttribute(Chart + "attached-axis", "quantity"),
                new XAttribute(Chart + "label-cell-address", $"'Chart data'.{role}1"),
                new XAttribute(Chart + "values-cell-range-address", $"'Chart data'.{role}2:{role}{(profile == "short" && role == 'E' ? 3 : 4)}"));
            if (profile == "volume" && role == 'B') { series.SetAttributeValue(Chart + "class", "chart:bar"); }
            plot.Add(series);
        }
        foreach (var (member, name, fill, outline) in new[]
        {
            ("stock-gain-marker", "Gain", "#2bb673", "#2bb673"),
            ("stock-loss-marker", "Loss", "#cc432e", "#234567"),
            ("stock-range-line", "Wick", null, "#7638e7")
        })
        {
            var properties = new XElement(Style + "graphic-properties", new XAttribute(Svg + "stroke-color", outline));
            if (fill is not null) { properties.SetAttributeValue(Draw + "fill-color", fill); }
            else { properties.SetAttributeValue(Svg + "stroke-width", "0.033cm"); }
            if (profile == "opacity" && name == "Gain") { properties.SetAttributeValue(Draw + "opacity", "50%"); }
            styles.Add(new XElement(Style + "style", new XAttribute(Style + "name", name),
                new XAttribute(Style + "family", "chart"), properties));
            plot.Add(new XElement(Chart + member, new XAttribute(Chart + "style-name", name)));
        }
        SpreadsheetChartTests.Write(zip, Embedded, document);

        var sheet = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
        var data = sheet.Descendants(Table + "table").Single(item => (string?)item.Attribute(Table + "name") == "Chart data");
        data.Element(Table + "table-column")!.SetAttributeValue(Table + "number-columns-repeated", 5);
        var first = true;
        foreach (var row in data.Elements(Table + "table-row"))
        {
            row.Add(new XElement(Table + "table-cell", new XAttribute(Office + "value-type", first ? "string" : "float"),
                new XAttribute(Office + (first ? "string-value" : "value"), first ? "Close" : "13")));
            first = false;
        }
        SpreadsheetChartTests.Write(zip, "content.xml", sheet);
    }, Source);
}

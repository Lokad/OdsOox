using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentTableCascadeTests
{
    private const string Common = "<office:styles><style:default-style style:family=\"table-cell\"><style:text-properties fo:font-size=\"8pt\" fo:color=\"#111111\"/></style:default-style></office:styles>";
    private const string ColumnStyle = "<style:style style:name=\"Column\" style:family=\"table-cell\"><style:table-cell-properties fo:border-left=\"0.75pt solid #123456\" fo:padding-left=\"3pt\"/><style:text-properties fo:font-size=\"13pt\" fo:font-weight=\"bold\" fo:color=\"#1234ab\"/></style:style>";
    private const string RowStyle = "<style:style style:name=\"Row\" style:family=\"table-cell\"><style:table-cell-properties fo:padding-top=\"2pt\"/><style:text-properties fo:font-style=\"italic\"/></style:style>";
    private const string Columns = "<table:table-column table:number-columns-repeated=\"3\" table:default-cell-style-name=\"Column\"/>";
    private static string Style(string name, string properties) => "<style:style style:name=\"" + name + "\" style:family=\"table-cell\">" + properties + "</style:style>";
    private static string Cell(string name, string body) => "<table:table-cell table:style-name=\"" + name + "\">" + body + "</table:table-cell>";
    private static MemoryStream Source(string automatic, string columns, string rows) => Package("<table:table>" + columns + rows + "</table:table>", ColumnStyle + RowStyle + automatic, Common);
    private static string Row(string cells) => "<table:table-row table:default-cell-style-name=\"Row\">" + cells + "</table:table-row>";
    private static XElement Properties(XElement cell) => cell.Descendants(W + "rPr").Last();
    private static string? Value(XElement properties, string name) => (string?)properties.Element(W + name)?.Attribute(W + "val");

    [Fact]
    public async Task CellRowColumnAndFamilyPropertiesCascadeWithExplicitResets()
    {
        var own = Style("Own", "<style:table-cell-properties fo:background-color=\"#ffffff\" fo:border-right=\"0.75pt solid #abcdef\"/><style:text-properties fo:font-weight=\"normal\" fo:color=\"#cc0000\"/>");
        using var source = Source(own, Columns, Row(Cell("Own", "<text:p>kept</text:p>")));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source))); var cell = Read(zip, "word/document.xml").Descendants(W + "tc").First(); var font = Properties(cell);
        Assert.Equal("0", Value(font, "b")); Assert.Equal("1", Value(font, "i")); Assert.Equal("26", Value(font, "sz")); Assert.Equal("CC0000", Value(font, "color"));
        var properties = cell.Element(W + "tcPr");
        Assert.Equal("FFFFFF", (string?)properties?.Element(W + "shd")?.Attribute(W + "fill"));
        Assert.Equal("123456", (string?)properties?.Element(W + "tcBorders")?.Element(W + "left")?.Attribute(W + "color"));
        Assert.Equal("ABCDEF", (string?)properties?.Element(W + "tcBorders")?.Element(W + "right")?.Attribute(W + "color"));
        Assert.Equal("60", (string?)properties?.Element(W + "tcMar")?.Element(W + "left")?.Attribute(W + "w"));
        Assert.Equal("40", (string?)properties?.Element(W + "tcMar")?.Element(W + "top")?.Attribute(W + "w"));
        Assert.Equal("kept", Text(cell));
    }

    [Fact]
    public async Task EmptyDeclarationsAndExplicitNormalPropertiesRemainDistinct()
    {
        var automatic = Style("Plain", "") + Style("Reset", "<style:text-properties fo:font-weight=\"normal\" fo:color=\"#000000\"/>");
        using var source = Source(automatic, Columns, Row(Cell("Plain", "<text:p>absent</text:p>") + Cell("Reset", "<text:p>reset</text:p>")));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source))); var cells = Read(zip, "word/document.xml").Descendants(W + "tc").ToArray();
        Assert.Equal(["1", "0", "1"], cells.Select(c => Value(Properties(c), "b")));
        Assert.Equal(["1234AB", "000000", "1234AB"], cells.Select(c => Value(Properties(c), "color")));
        Assert.All(cells, c => { Assert.Equal("1", Value(Properties(c), "i")); Assert.Equal("26", Value(Properties(c), "sz")); });
    }

    [Fact]
    public async Task ParagraphAndSpanDeclarationsOverrideCellFallbackProperties()
    {
        var automatic = Style("Plain", "") + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties fo:font-size=\"15pt\" fo:font-weight=\"normal\"/></style:style>"
            + "<style:style style:name=\"T\" style:family=\"text\"><style:text-properties fo:font-style=\"normal\" fo:color=\"#cc0000\"/></style:style>";
        using var source = Source(automatic, Columns, Row(Cell("Plain", "<text:p text:style-name=\"P\">a<text:span text:style-name=\"T\">b</text:span>c</text:p>")));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source))); var runs = Read(zip, "word/document.xml").Descendants(W + "tc").First().Descendants(W + "r").Where(r => r.Element(W + "t") is not null).ToArray();
        Assert.Equal(["a", "b", "c"], runs.Select(r => r.Element(W + "t")?.Value));
        Assert.Equal(["1", "0", "1"], runs.Select(r => Value(r.Element(W + "rPr") ?? throw new InvalidDataException(), "i")));
        Assert.Equal(["1234AB", "CC0000", "1234AB"], runs.Select(r => Value(r.Element(W + "rPr") ?? throw new InvalidDataException(), "color")));
        Assert.All(runs, r => { var font = r.Element(W + "rPr") ?? throw new InvalidDataException(); Assert.Equal("0", Value(font, "b")); Assert.Equal("30", Value(font, "sz")); });
    }

    [Fact]
    public async Task RepeatedAndImplicitCellsUseTheirOwnColumnFallback()
    {
        var automatic = Style("Plain", "") + Style("Other", "<style:text-properties fo:font-size=\"15pt\" fo:font-weight=\"normal\" fo:color=\"#cc0000\"/>");
        var columns = "<table:table-column table:default-cell-style-name=\"Column\"/><table:table-column table:default-cell-style-name=\"Other\"/><table:table-column table:default-cell-style-name=\"Column\"/>";
        var row = "<table:table-row table:default-cell-style-name=\"Row\" table:number-rows-repeated=\"2\"><table:table-cell table:style-name=\"Plain\" table:number-columns-repeated=\"2\"><text:p>x</text:p></table:table-cell></table:table-row>";
        using var source = Source(automatic, columns, row); using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source))); var cells = Read(zip, "word/document.xml").Descendants(W + "tc").ToArray();
        Assert.Equal(6, cells.Length); Assert.Equal(["1234AB", "CC0000", "1234AB", "1234AB", "CC0000", "1234AB"], cells.Select(c => Value(Properties(c), "color")));
        Assert.Equal(["26", "30", "26", "26", "30", "26"], cells.Select(c => Value(Properties(c), "sz")));
        Assert.All(cells, c => Assert.Equal("1", Value(Properties(c), "i"))); Assert.Equal("xxxx", string.Concat(cells.Select(Text)));
    }

    [Fact]
    public async Task SolidTableShadingFillsInheritedCellsAndKeepsRowAndCellOverrides()
    {
        const string styles = """
            <style:style style:name="Table" style:family="table"><style:table-properties fo:background-color="#aa2200"/></style:style>
            <style:style style:name="Row" style:family="table-row"><style:table-row-properties fo:background-color="#22cc55"/></style:style>
            <style:style style:name="Own" style:family="table-cell"><style:table-cell-properties fo:background-color="#1122bb"/></style:style>
            <style:style style:name="Clear" style:family="table-cell"><style:table-cell-properties fo:background-color="transparent"/></style:style>
            """;
        const string body = """
            <table:table table:style-name="Table"><table:table-column table:number-columns-repeated="3"/>
              <table:table-row table:style-name="Row">
                <table:table-cell table:style-name="Own"/><table:table-cell table:style-name="Clear"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell table:style-name="Own"/><table:table-cell table:style-name="Clear"/>
              </table:table-row>
            </table:table>
            """;
        using var source = Package(body, styles, "");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var doc = Read(zip, "word/document.xml");
        var shading = doc.Descendants(W + "tcPr").Elements(W + "shd").Select(node => (string?)node.Attribute(W + "fill"));
        Assert.Equal(["1122BB", "22CC55", "22CC55", "1122BB", "AA2200", "AA2200"], shading);
    }

    [Fact]
    public async Task ReusedPropertyCombinationsDoNotRetainProcessedRows()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 2000 })
        {
            var row = Row(Cell("Plain", "<text:p>x</text:p>")); using var source = Source(Style("Plain", ""), Columns, string.Concat(Enumerable.Repeat(row, count)));
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(0, budget.Current); peaks.Add(budget.Peak);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }
}

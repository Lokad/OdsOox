using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetCascadeTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private const string Defaults = "<office:styles><style:default-style style:family=\"table-cell\"><style:text-properties fo:font-size=\"11pt\" fo:font-weight=\"normal\" fo:color=\"#000000\"/></style:default-style></office:styles>";
    private const string Column = "<style:style style:name=\"Column\" style:family=\"table-cell\"><style:table-cell-properties fo:background-color=\"#ffff00\" fo:border-left=\"0.75pt solid #123456\"/><style:text-properties fo:font-size=\"13pt\" fo:font-weight=\"bold\" fo:color=\"#1234ab\"/></style:style>";
    private const string RowStyle = "<style:style style:name=\"Row\" style:family=\"table-cell\"><style:paragraph-properties fo:text-align=\"center\"/><style:text-properties fo:font-style=\"italic\"/></style:style>";
    private static MemoryStream Source(string common, string automatic, string rows) => SpreadsheetStyleTests.Package(common,
        "<office:automatic-styles>" + automatic + "</office:automatic-styles>", SpreadsheetConditionalTests.Table(
            "<table:table-column table:number-columns-repeated=\"3\" table:default-cell-style-name=\"Column\"/>", rows));

    [Fact]
    public async Task CellRowColumnAndFamilyPropertiesCascadeIndividuallyWithExplicitResets()
    {
        var own = "<style:style style:name=\"Own\" style:family=\"table-cell\"><style:table-cell-properties fo:background-color=\"transparent\" fo:border-top=\"0.75pt solid #aabbcc\"/><style:text-properties fo:font-weight=\"normal\" fo:color=\"#cc0000\"/></style:style>";
        using var input = Source(Defaults, Column + RowStyle + own, SpreadsheetConditionalTests.Row("table:default-cell-style-name=\"Row\"",
            SpreadsheetConditionalTests.Cell("table:style-name=\"Own\" office:value-type=\"float\" office:value=\"42\"")));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var sheet = SpreadsheetPrintTests.Sheet(zip); var styles = ReadStyles(zip); var cell = sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "A1");
            var format = Format(styles, cell); var font = Font(styles, format);
            Assert.Equal("0", (string?)font.Element(S + "b")?.Attribute("val")); Assert.Equal("1", (string?)font.Element(S + "i")?.Attribute("val"));
            Assert.Equal("13", (string?)font.Element(S + "sz")?.Attribute("val")); Assert.Equal("FFCC0000", (string?)font.Element(S + "color")?.Attribute("rgb"));
            Assert.Equal("center", (string?)format.Element(S + "alignment")?.Attribute("horizontal"));
            var fill = styles.Root?.Element(S + "fills")?.Elements().ElementAt((int?)format.Attribute("fillId") ?? 0);
            Assert.Equal("none", (string?)fill?.Element(S + "patternFill")?.Attribute("patternType"));
            var border = styles.Root?.Element(S + "borders")?.Elements().ElementAt((int?)format.Attribute("borderId") ?? 0);
            Assert.Equal("thin", (string?)border?.Element(S + "left")?.Attribute("style")); Assert.Equal("thin", (string?)border?.Element(S + "top")?.Attribute("style"));
            Assert.Equal("42", cell.Element(S + "v")?.Value);
        });
    }

    [Fact]
    public async Task EmptyAutomaticStylesDoNotResetColumnFormattingForNumbersStringsOrBlanks()
    {
        using var input = Source(Defaults, Column + SpreadsheetConditionalTests.Style("Plain", ""), SpreadsheetConditionalTests.Row("table:default-cell-style-name=\"Plain\"",
            SpreadsheetConditionalTests.Cell("table:style-name=\"Plain\" office:value-type=\"float\" office:value=\"42\"")
            + "<table:table-cell table:style-name=\"Plain\" office:value-type=\"string\"><text:p>text</text:p></table:table-cell>"
            + SpreadsheetConditionalTests.Cell("table:style-name=\"Plain\"")));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var sheet = SpreadsheetPrintTests.Sheet(zip); var styles = ReadStyles(zip);
            foreach (var cell in sheet.Descendants(S + "c"))
            {
                var font = Font(styles, Format(styles, cell)); Assert.Equal("1", (string?)font.Element(S + "b")?.Attribute("val"));
                Assert.Equal("FF1234AB", (string?)font.Element(S + "color")?.Attribute("rgb")); Assert.Equal("13", (string?)font.Element(S + "sz")?.Attribute("val"));
            }
            Assert.Null(sheet.Descendants(S + "row").Single().Attribute("s"));
            Assert.DoesNotContain(sheet.Descendants(S + "c"), n => (string?)n.Attribute("r") == "C1" && n.Elements().Any());
        });
    }

    [Fact]
    public async Task EqualStandaloneFormatsKeepAbsentPropertiesDistinctFromExplicitResets()
    {
        var automatic = Column + SpreadsheetConditionalTests.Style("Plain", "")
            + SpreadsheetConditionalTests.Style("Reset", "<style:text-properties fo:font-weight=\"normal\" fo:color=\"#000000\"/>");
        var cells = SpreadsheetConditionalTests.Cell("table:style-name=\"Plain\" office:value-type=\"float\" office:value=\"1\"")
            + SpreadsheetConditionalTests.Cell("table:style-name=\"Reset\" office:value-type=\"float\" office:value=\"1\"");
        using var input = Source(Defaults, automatic, SpreadsheetConditionalTests.Row("", cells));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var styles = ReadStyles(zip); var actual = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").ToArray();
            var fonts = actual.Select(n => Font(styles, Format(styles, n))).ToArray();
            Assert.Equal(["1", "0"], fonts.Select(n => (string?)n.Element(S + "b")?.Attribute("val")));
            Assert.Equal(["FF1234AB", "FF000000"], fonts.Select(n => (string?)n.Element(S + "color")?.Attribute("rgb")));
            Assert.All(fonts, n => Assert.Equal("13", (string?)n.Element(S + "sz")?.Attribute("val")));
            Assert.All(actual, n => Assert.Equal("1", n.Element(S + "v")?.Value));
        });
    }

    [Fact]
    public async Task BlankIntersectionsKeepCombinedRowAndColumnPropertiesWithoutInventedValues()
    {
        using var input = Source(Defaults, Column + RowStyle, SpreadsheetConditionalTests.Row("table:default-cell-style-name=\"Row\" table:number-rows-repeated=\"2\"", ""));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var styles = ReadStyles(zip); var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").ToArray();
            Assert.Equal(["A1", "B1", "C1", "A2", "B2", "C2"], cells.Select(n => (string?)n.Attribute("r")));
            foreach (var cell in cells)
            {
                Assert.Empty(cell.Elements()); Assert.Null(cell.Attribute("t")); var format = Format(styles, cell); var font = Font(styles, format);
                Assert.Equal("1", (string?)font.Element(S + "b")?.Attribute("val")); Assert.Equal("1", (string?)font.Element(S + "i")?.Attribute("val"));
                Assert.Equal("13", (string?)font.Element(S + "sz")?.Attribute("val")); Assert.Equal("FF1234AB", (string?)font.Element(S + "color")?.Attribute("rgb"));
                Assert.Equal("center", (string?)format.Element(S + "alignment")?.Attribute("horizontal"));
            }
        });
    }

    [Fact]
    public async Task NumberFormatsFallBackThroughRowsAndColumnsAndExplicitFormatsStillOverride()
    {
        var common = "<office:styles><number:number-style style:name=\"Two\"><number:number number:decimal-places=\"2\"/></number:number-style><number:number-style style:name=\"Integer\"><number:number number:decimal-places=\"0\"/></number:number-style></office:styles>";
        var automatic = "<style:style style:name=\"Column\" style:family=\"table-cell\" style:data-style-name=\"Two\"/>"
            + RowStyle + SpreadsheetConditionalTests.Style("Plain", "") + "<style:style style:name=\"Integer\" style:family=\"table-cell\" style:data-style-name=\"Integer\"/>";
        using var input = Source(common, automatic, SpreadsheetConditionalTests.Row("table:default-cell-style-name=\"Row\"",
            SpreadsheetConditionalTests.Cell("table:style-name=\"Plain\" office:value-type=\"float\" office:value=\"1.25\"") + SpreadsheetConditionalTests.Cell("table:style-name=\"Integer\" office:value-type=\"float\" office:value=\"1.25\"")));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var styles = ReadStyles(zip); var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Where(n => n.Element(S + "v") is not null).ToArray();
            var codes = styles.Descendants(S + "numFmt").ToDictionary(n => (string?)n.Attribute("numFmtId") ?? "", n => (string?)n.Attribute("formatCode"));
            Assert.Equal(["0.00", "0"], cells.Select(n => codes[(string?)Format(styles, n).Attribute("numFmtId") ?? ""]));
            Assert.All(cells, n => Assert.Equal("1.25", n.Element(S + "v")?.Value));
        });
    }

    internal static XDocument ReadStyles(ZipArchive zip) => SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
    internal static XElement Format(XDocument styles, XElement cell) => styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt((int?)cell.Attribute("s") ?? 0) ?? throw new InvalidDataException("Missing cell format.");
    internal static XElement Font(XDocument styles, XElement format) => styles.Root?.Element(S + "fonts")?.Elements().ElementAt((int?)format.Attribute("fontId") ?? 0) ?? throw new InvalidDataException("Missing font.");
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetHyperlinkTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";

    [Theory]
    [InlineData("https://example.invalid/a%20b?q=1&b=2#section", "https://example.invalid/a%20b?q=1&b=2#section")]
    [InlineData("mailto:info@example.invalid?subject=One%20two", "mailto:info@example.invalid?subject=One%20two")]
    [InlineData("../manuals/guide%20fr.pdf#page=2", "./manuals/guide%20fr.pdf#page=2")]
    [InlineData("../../manuals/guide.pdf#page=2", "./../manuals/guide.pdf#page=2")]
    [InlineData("./../../guide.pdf", "./../guide.pdf")]
    [InlineData("../..", "./..")]
    [InlineData("..", ".")]
    [InlineData("/manuals/guide.pdf", "/manuals/guide.pdf")]
    [InlineData("//example.invalid/guide.pdf", "//example.invalid/guide.pdf")]
    [InlineData("https://example.invalid/路径/_x0041_?q=%2f", "https://example.invalid/路径/_x0041_?q=%2f")]
    public async Task ExternalTargetsRetainTheirIdentityAfterOdfPackageBaseResolution(string source, string target)
    {
        var cell = Cell(source, "Guide", "Tip _x0041_ 🧮");
        using var input = Package(cell.ToString(SaveOptions.DisableFormatting));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var link = Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "hyperlink"));
        Assert.Equal("A1", link.Attribute("ref")?.Value);
        Assert.Equal("Tip _x0041_ 🧮", System.Xml.XmlConvert.DecodeName(link.Attribute("tooltip")?.Value ?? ""));
        Assert.Null(link.Attribute("location"));
        var relationship = Assert.Single(Read(zip, "xl/worksheets/_rels/sheet1.xml.rels").Descendants(P + "Relationship"));
        Assert.Equal(target, relationship.Attribute("Target")?.Value);
        Assert.Equal("External", relationship.Attribute("TargetMode")?.Value);
        Assert.Equal(R.NamespaceName + "/hyperlink", (string?)relationship.Attribute("Type"));
        Assert.Equal(relationship.Attribute("Id")?.Value, link.Attribute(R + "id")?.Value);
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("#Sheet2.A1", "'Sheet2'!A1")]
    [InlineData("#'Data O''Brien'.$B$2", "'Data O''Brien'!$B$2")]
    [InlineData("#%27Data%20O%27%27Brien%27.A1", "'Data O''Brien'!A1")]
    [InlineData("#Sheet2.A1:Sheet2.B2", "'Sheet2'!A1:B2")]
    [InlineData("#Sheet2.$A$1:.$B$2", "'Sheet2'!$A$1:$B$2")]
    [InlineData("#.A1", "A1")]
    [InlineData("#A1", "A1")]
    [InlineData("#My_Range", "My_Range")]
    [InlineData("#'Other'.My_Range", "'Other'!My_Range")]
    public async Task InternalTargetsUseLocationsWithoutPackageRelationships(string source, string expected)
    {
        using var input = Package(Cell(source, "Jump", null).ToString(SaveOptions.DisableFormatting));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var link = Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "hyperlink"));
        Assert.Equal(expected, link.Attribute("location")?.Value);
        Assert.Null(link.Attribute(R + "id"));
        Assert.Null(zip.GetEntry("xl/worksheets/_rels/sheet1.xml.rels"));
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Fact]
    public async Task LinksKeepNestedFontsWhitespaceAndAdjacentSpanBoundaries()
    {
        const string styles = """
            <office:automatic-styles><style:style style:name="Link" style:family="text"><style:text-properties fo:color="#0000ff" style:text-underline-style="solid"/></style:style>
            <style:style style:name="Bold" style:family="text"><style:text-properties fo:font-weight="bold"/></style:style></office:automatic-styles>
            """;
        using var input = SpreadsheetStyleTests.Package("", styles, """
            <table:table table:name="Links"><table:table-row><table:table-cell office:value-type="string"><text:p>
            <text:a xlink:href="https://example.invalid/" text:style-name="Link">  Guide <text:span text:style-name="Bold">bold</text:span>  end  </text:a>
            </text:p></table:table-cell></table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Equal("Guide bold end", string.Concat(sheet.Descendants(S + "t").Select(t => t.Value)));
        var bold = sheet.Descendants(S + "r").Single(r => r.Element(S + "t")?.Value == "bold");
        Assert.Equal("FF0000FF", bold.Element(S + "rPr")?.Element(S + "color")?.Attribute("rgb")?.Value);
        Assert.NotNull(bold.Element(S + "rPr")?.Element(S + "b"));
        Assert.NotNull(bold.Element(S + "rPr")?.Element(S + "u"));
        Assert.Single(sheet.Descendants(S + "hyperlink"));
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Fact]
    public async Task RepeatedBlocksAndConsecutiveRowsCoalesceWithoutLinkingInterveningCells()
    {
        var cell = Cell("https://example.invalid/", "repeat", null);
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        cell.Add(new XAttribute(table + "number-columns-repeated", "2"));
        var text = cell.ToString(SaveOptions.DisableFormatting);
        using var input = SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Links\">"
            + "<table:table-row table:number-rows-repeated=\"3\">" + text + "</table:table-row><table:table-row>" + text
            + "</table:table-row><table:table-row/><table:table-row>" + text + "</table:table-row></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Equal(new[] { "A1:B4", "A6:B6" }, sheet.Descendants(S + "hyperlink").Select(h => h.Attribute("ref")?.Value));
        Assert.Single(Read(zip, "xl/worksheets/_rels/sheet1.xml.rels").Descendants(P + "Relationship"));
        Assert.Equal(10, sheet.Descendants(S + "c").Count());
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("prefix <text:a xlink:href=\"https://example.invalid/first\">link</text:a>")]
    [InlineData("<text:a xlink:href=\"https://example.invalid/first\">first</text:a><text:a xlink:href=\"https://example.invalid/second\">second</text:a>")]
    public async Task PartialAndMultipleAnchorsHaveExplicitWholeCellLossPolicy(string paragraph)
    {
        using var input = Package("<table:table-cell office:value-type=\"string\"><text:p>" + paragraph + "</text:p></table:table-cell>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget, sink, CancellationToken.None));
        input.Position = 0; sink.Diagnostics.Clear();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("Partial-cell or multiple", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("https://example.invalid/first", Assert.Single(Read(zip, "xl/worksheets/_rels/sheet1.xml.rels").Descendants(P + "Relationship")).Attribute("Target")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("#Sheet.XFE1")]
    [InlineData("#Sheet.A0")]
    [InlineData("#Heading|outline")]
    [InlineData("")]
    [InlineData("content.xml#part")]
    [InlineData("manuals/inside-package.pdf")]
    [InlineData("?query")]
    public async Task UnmappedFragmentsKeepTextAndReportDroppedTargets(string target)
    {
        using var input = Package(Cell(target, "text", null).ToString(SaveOptions.DisableFormatting));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Empty(sheet.Descendants(S + "hyperlink"));
        Assert.Equal("text", sheet.Descendants(S + "t").Single().Value);
    }

    internal static MemoryStream Package(string cells) => SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Links\"><table:table-row>" + cells + "</table:table-row></table:table>");
    internal static XElement Cell(string target, string text, string? tooltip)
    {
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace t = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
        XNamespace x = "http://www.w3.org/1999/xlink";
        return new(table + "table-cell", new XAttribute(office + "value-type", "string"),
            new XElement(t + "p", new XElement(t + "a", new XAttribute(x + "href", target), tooltip is null ? null : new XAttribute(office + "title", tooltip), text)));
    }
    private static XDocument Read(ZipArchive zip, string name) => SpreadsheetConversionTests.ReadXml(zip, name);
}

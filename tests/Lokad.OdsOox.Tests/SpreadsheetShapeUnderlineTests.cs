using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetShapeUnderlineTests
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private const string Shapes = """
        <table:shapes><draw:frame draw:style-name="Shape" svg:x="1in" svg:y="1in" svg:width="4in" svg:height="2in">
          <draw:text-box>
            <text:p text:style-name="Inherited">Red<text:span text:style-name="Follow">Follow</text:span>Back</text:p>
            <text:p text:style-name="ParagraphReset">Cleared<text:span text:style-name="Equal">Equal</text:span></text:p>
          </draw:text-box>
        </draw:frame></table:shapes>
        """;
    private const string Styles = """
        <office:styles xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
          <style:style style:name="Shape" style:family="graphic">
            <style:graphic-properties draw:fill="none" draw:stroke="none" fo:wrap-option="wrap"/>
            <style:text-properties fo:color="#14328c" style:text-underline-style="solid" style:text-underline-color="#cc2222"/>
          </style:style>
          <style:style style:name="Inherited" style:family="paragraph">
            <style:text-properties fo:font-size="16pt"/>
          </style:style>
          <style:style style:name="ParagraphReset" style:family="paragraph">
            <style:text-properties style:text-underline-color="font-color"/>
          </style:style>
          <style:style style:name="Follow" style:family="text">
            <style:text-properties style:text-underline-color="font-color"/>
          </style:style>
          <style:style style:name="Equal" style:family="text">
            <style:text-properties fo:color="#14328c" style:text-underline-style="solid" style:text-underline-color="#14328c"/>
          </style:style>
        </office:styles>
        """;

    [Fact]
    public async Task FixedAndFollowTextColorsStayDistinctAcrossShapeInheritance()
    {
        using var source = Package(Styles, Shapes, "");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = Drawing(package);

        Assert.Equal("CC2222", Fill(drawing.Descendants(A + "defPPr").Single().Element(A + "defRPr")));
        var paragraphs = drawing.Descendants(A + "p").ToArray();
        Assert.Equal(2, paragraphs.Length);
        Assert.Equal("CC2222", Fill(paragraphs[0].Element(A + "pPr")?.Element(A + "defRPr")));
        Assert.Equal("follow", Fill(paragraphs[1].Element(A + "pPr")?.Element(A + "defRPr")));
        Assert.Equal(
            [("Red", "CC2222"), ("Follow", "follow"), ("Back", "CC2222"), ("Cleared", null), ("Equal", "14328C")],
            drawing.Descendants(A + "r").Select(run => (run.Element(A + "t")!.Value, Fill(run.Element(A + "rPr")))));
        Assert.All(drawing.Descendants(A + "rPr"), properties =>
        {
            Assert.Equal("sng", (string?)properties.Attribute("u"));
            Assert.Equal("14328C", (string?)properties.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        });
    }

    [Theory]
    [InlineData(false, "worksheet cells")]
    [InlineData(true, "Excel notes")]
    public async Task AStyleSharedWithNonShapeTextKeepsTheNativeShapeAndDiagnosesTheOtherUse(bool note, string story)
    {
        const string span = """<text:p><text:span text:style-name="Equal">Keep</text:span></text:p>""";
        var cell = note
            ? "<table:table-cell><office:annotation>" + span + "</office:annotation></table:table-cell>"
            : """<table:table-cell office:value-type="string">""" + span + "</table:table-cell>";
        using var source = Package(Styles, Shapes, cell);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Contains("Separate underline color in " + story, Assert.Single(diagnostics.Diagnostics).Message);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Contains("Keep", note ? SpreadsheetConversionTests.ReadXml(package, "xl/comments1.xml").Root!.Value
            : SpreadsheetPrintTests.Sheet(package).Value);
        Assert.Contains(Drawing(package).Descendants(A + "uFill"), fill => (string?)fill.Descendants(A + "srgbClr").Single().Attribute("val") == "14328C");
    }

    [Theory]
    [InlineData("double", "dbl", "Label")]
    [InlineData("single", "sng", "")]
    public async Task UnqualifiedPatternOrEmptyLabelRetainsTheExistingUnderlineFallback(string sourceType, string nativeType, string text)
    {
        var styles = Styles.Replace(
            """style:text-underline-color="#cc2222" """.TrimEnd(),
            $"""style:text-underline-color="#cc2222" style:text-underline-type="{sourceType}" """.TrimEnd(),
            StringComparison.Ordinal);
        using var source = Package(styles, $"""
            <table:shapes><draw:frame draw:style-name="Shape" svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
              <draw:text-box><text:p>{text}</text:p></draw:text-box>
            </draw:frame></table:shapes>
            """, "");
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Contains("requires a single underline on editable label text", Assert.Single(diagnostics.Diagnostics).Message);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = Drawing(package);
        Assert.Empty(drawing.Descendants(A + "uFill"));
        var paragraphFont = drawing.Descendants(A + "endParaRPr").Single();
        Assert.Equal(nativeType, (string?)paragraphFont.Attribute("u"));
        Assert.Equal(text, string.Concat(drawing.Descendants(A + "t").Select(node => node.Value)));
    }

    private static MemoryStream Package(string styles, string shapes, string cell) => SpreadsheetStyleTests.Package(styles, "", $"""
        <table:table table:name="Shapes" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
          {shapes}<table:table-row>{cell}</table:table-row>
        </table:table>
        """);

    private static XDocument Drawing(ZipArchive package) => SpreadsheetConversionTests.ReadXml(package, "xl/drawings/drawing1.xml");

    private static string? Fill(XElement? properties) => properties?.Element(A + "uFillTx") is not null ? "follow"
        : (string?)properties?.Element(A + "uFill")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val");
}

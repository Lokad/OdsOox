using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentPageBorderTests
{
    [Theory]
    [InlineData("72pt", "6pt", "text", 1600, 6)]
    [InlineData("14pt", "36pt", "page", 1040, 14)]
    [InlineData("14pt", "6.5pt", "page", 450, 14)]
    public async Task PageBordersUseTheOffsetThatKeepsBothTheStrokeAndBodyMargin(string margin, string padding,
        string origin, int inset, int space)
    {
        using var input = Input($"""fo:margin="{margin}" fo:border="2pt solid #A72638" fo:padding="{padding}" """, "all");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var section = ReadSection(path);
            Assert.All(new[] { "top", "left", "bottom", "right" }, side => Assert.Equal(inset, Margin(section, side)));
            var borders = Assert.Single(section.Elements(W + "pgBorders"));
            Assert.Equal(origin, (string?)borders.Attribute(W + "offsetFrom"));
            Assert.Equal(new[] { "top", "left", "bottom", "right" }, borders.Elements().Select(edge => edge.Name.LocalName));
            Assert.All(borders.Elements(), edge => Assert.Equal(("single", 16, space, "A72638"), Stroke(edge)));
        });
    }

    [Fact]
    public async Task PaddingSetsPartialBorderEndpointsWithoutDrawingPhantomEdges()
    {
        using var input = Input("""
            fo:border-left="2pt solid #A72638" fo:padding="6pt" fo:padding-top="8pt" fo:padding-bottom="4pt"
            """, "all");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var section = ReadSection(path);
            Assert.Equal((1600, 1600, 1520, 1560), (Margin(section, "top"), Margin(section, "left"),
                Margin(section, "bottom"), Margin(section, "right")));
            var borders = Assert.Single(section.Elements(W + "pgBorders"));
            Assert.Equal(("single", 16, 6, "A72638"), Stroke(borders.Element(W + "left")));
            Assert.Equal(("none", null, 8, null), Stroke(borders.Element(W + "top")));
            Assert.Equal(("none", null, 4, null), Stroke(borders.Element(W + "bottom")));
            Assert.Null(borders.Element(W + "right"));
        });
    }

    [Fact]
    public async Task ResetsClearInheritedPaintAndKeepPagePadding()
    {
        const string layouts = """
            <office:styles><style:default-page-layout><style:page-layout-properties
            fo:border="2pt solid #A72638" fo:padding="6pt"/></style:default-page-layout></office:styles>
            <office:automatic-styles><style:page-layout style:name="Frame">
              <style:page-layout-properties fo:border="none" fo:padding-right="4pt"/>
            </style:page-layout></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Standard" style:page-layout-name="Frame"/></office:master-styles>
            """;
        using var input = Package("<text:p>Keep</text:p><text:p>Keep too</text:p>", "", layouts);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var section = ReadSection(path);
            Assert.Equal((1560, 1560, 1560, 1520), (Margin(section, "top"), Margin(section, "left"),
                Margin(section, "bottom"), Margin(section, "right")));
            Assert.Null(section.Element(W + "pgBorders"));
        });
    }

    [Fact]
    public async Task AsymmetricDoubleStrokesFollowPhysicalOrderAndSetTheBodyInsets()
    {
        using var input = Input("""
            fo:border="6pt double #A72638" style:border-line-width="0.75pt 0.75pt 2pt" fo:padding="6pt"
            """, "all");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var section = ReadSection(path);
            var borders = Assert.Single(section.Elements(W + "pgBorders"));
            foreach (var side in new[] { "top", "left", "bottom", "right" })
            {
                Assert.Equal(1630, Margin(section, side));
                var style = side is "left" or "top" ? "thinThickSmallGap" : "thickThinSmallGap";
                Assert.Equal((style, 16, 6, "A72638"), Stroke(borders.Element(W + side)));
            }
        });
    }

    [Theory]
    [InlineData("all", "fo:margin-left=\"14pt\" fo:padding-left=\"36pt\"", "one exact native offset", 1040, 31)]
    [InlineData("all", "fo:padding-left=\"6.5pt\"", "one exact native offset", 1610, 7)]
    [InlineData("mirrored", "fo:padding-left=\"12pt\"", "mirror with the margins", 1720, 12)]
    public async Task UnrepresentableOffsetsKeepTheAuthoredBodyInsetsUnderTheLossPolicy(string usage, string properties,
        string message, int inset, int distance)
    {
        using var input = Input($"""fo:border="2pt solid #A72638" fo:padding="6pt" {properties}""", usage);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(message, error.Diagnostic.Message);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
        sink.Diagnostics.Clear();
        input.Position = 0;
        var bytes = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            var section = ReadSection(path);
            Assert.Equal(inset, Margin(section, "left"));
            Assert.Equal(1600, Margin(section, "right"));
            var borders = Assert.Single(section.Elements(W + "pgBorders"));
            Assert.Equal("text", (string?)borders.Attribute(W + "offsetFrom"));
            Assert.Equal(("single", 16, distance, "A72638"), Stroke(borders.Element(W + "left")));
        });
    }

    [Fact]
    public async Task PaddingCannotConsumeTheBodyArea()
    {
        using var input = Input("""fo:page-width="144.5pt" fo:padding="1pt" """, "all");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Contains("no positive body area", error.Diagnostic.Message);
    }

    private static MemoryStream Input(string properties, string usage) => Package("<text:p>Keep</text:p><text:p>Keep too</text:p>", "", $"""
        <office:automatic-styles>
          <style:page-layout style:name="Frame" style:page-usage="{usage}">
            <style:page-layout-properties {properties}/>
          </style:page-layout>
        </office:automatic-styles>
        <office:master-styles><style:master-page style:name="Standard" style:page-layout-name="Frame"/></office:master-styles>
        """);

    private static XElement ReadSection(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var document = Read(zip, "word/document.xml");
        Assert.Equal(new[] { "Keep", "Keep too" }, document.Descendants(W + "p").Select(Text));
        return Assert.Single(document.Descendants(W + "sectPr"));
    }

    private static int? Margin(XElement section, string side) => (int?)section.Element(W + "pgMar")?.Attribute(W + side);

    private static (string? Style, int? Size, int? Space, string? Color) Stroke(XElement? edge) =>
        ((string?)edge?.Attribute(W + "val"), (int?)edge?.Attribute(W + "sz"),
            (int?)edge?.Attribute(W + "space"), (string?)edge?.Attribute(W + "color"));
}

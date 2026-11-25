using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentPageShadowTests
{
    [Theory]
    [InlineData("72pt", "6pt", "2pt solid", "2pt", "text", 6, 1600, 1640)]
    [InlineData("14pt", "36pt", "2pt solid", "2pt", "page", 14, 1040, 1080)]
    [InlineData("72pt", "6pt", "3pt double", "3pt", "text", 6, 1620, 1680)]
    [InlineData("72pt", "6pt", "2pt dotted", "2pt", "text", 6, 1600, 1640)]
    public async Task ShadowMarginsAndNativeOffsetsCompose(string margin, string padding, string line, string shadow,
        string origin, int space, int baseInset, int shadowInset)
    {
        using var source = Input($"""fo:margin="{margin}" fo:padding="{padding}" fo:border="{line} #163D85" style:shadow="#000000 {shadow} {shadow}" """);
        var section = Section(await ConvertBytes(source));
        Assert.Equal((baseInset, baseInset, shadowInset, shadowInset), Insets(section));
        var borders = Assert.Single(section.Elements(W + "pgBorders"));
        Assert.Equal(origin, (string?)borders.Attribute(W + "offsetFrom"));
        Assert.All(borders.Elements(), side => Assert.Equal(space, (int?)side.Attribute(W + "space")));
        Assert.Equal(new[] { "bottom", "right" }, ShadowEdges(borders));
    }

    [Theory]
    [InlineData("2.01pt", "0.028in", 1641, true)]
    [InlineData("2.025pt", "2.025pt", 1641, true)]
    [InlineData("2pt", "2.026pt", 1641, false)]
    [InlineData("2.026pt", "2pt", 1641, false)]
    public async Task RoundedShadowAndStrokeMustBothFitTheNativeWidth(string width, string shadow, int inset, bool native)
    {
        using var source = Input($"""fo:padding="6pt" fo:border="{width} solid #163D85" style:shadow="#000000 {shadow} {shadow}" """);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!native)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() =>
                DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.Strict, sink));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Contains("black lower-right offsets", error.Diagnostic.Message);
            Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        var handling = native ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy;
        var section = Section(await DocumentInsertionBoundaryTests.Convert(source, handling, sink));
        Assert.Equal((inset, inset), (Insets(section).Item3, Insets(section).Item4));
        var borders = Assert.Single(section.Elements(W + "pgBorders"));
        Assert.All(borders.Elements(), side => Assert.Equal(16, (int?)side.Attribute(W + "sz")));
        Assert.Equal(native ? new[] { "bottom", "right" } : [], ShadowEdges(borders));
        if (native) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity); }
    }

    [Fact]
    public async Task RightAndBottomStrokesCanCarryTheShadowWithoutInventingOtherStrokes()
    {
        using var source = Input("""
            fo:padding="6pt" fo:border-right="2pt solid #163D85" fo:border-bottom="2pt solid #163D85" style:shadow="#000000 2pt 2pt"
            """);
        var section = Section(await ConvertBytes(source));
        Assert.Equal((1560, 1560, 1640, 1640), Insets(section));
        var borders = Assert.Single(section.Elements(W + "pgBorders"));
        Assert.Equal(new[] { "bottom", "right" }, ShadowEdges(borders));
        Assert.Equal("none", (string?)borders.Element(W + "top")?.Attribute(W + "val"));
        Assert.Equal("none", (string?)borders.Element(W + "left")?.Attribute(W + "val"));
    }

    [Fact]
    public async Task MirroredGeometryUsesTheCombinedBorderAndShadowInsets()
    {
        using var source = Input("""
            fo:margin-left="70pt" fo:margin-right="100pt" fo:padding="6pt" fo:padding-right="4pt"
            fo:border="2pt solid #163D85" style:shadow="#000000 2pt 2pt"
            """, "mirrored", "");
        var section = Section(await ConvertBytes(source));
        Assert.Equal((1600, 1560, 1640, 2160), Insets(section));
        Assert.Equal(new[] { "bottom", "right" }, ShadowEdges(Assert.Single(section.Elements(W + "pgBorders"))));
    }

    [Theory]
    [InlineData("", 1640, true)]
    [InlineData("""style:shadow="none" """, 1600, false)]
    [InlineData("""style:shadow="#163D85 0pt 0pt" """, 1600, false)]
    public async Task ExplicitResetsClearTheInheritedShadowButKeepTheBorder(string local, int bottom, bool shaded)
    {
        const string defaults = """
            <office:styles><style:default-page-layout><style:page-layout-properties fo:padding="6pt"
              fo:border="2pt solid #163D85" style:shadow="#000000 2pt 2pt"/>
            </style:default-page-layout></office:styles>
            """;
        using var source = Input(local, "all", defaults);
        var section = Section(await ConvertBytes(source));
        Assert.Equal((1600, 1600, bottom, bottom), Insets(section));
        var borders = Assert.Single(section.Elements(W + "pgBorders"));
        Assert.Equal(4, borders.Elements().Count());
        Assert.Equal(shaded ? new[] { "bottom", "right" } : [], ShadowEdges(borders));
    }

    [Theory]
    [InlineData("#000000 -2pt -2pt", true, 1640, 1640, 1600, 1600)]
    [InlineData("#702A98 2pt 2pt", true, 1600, 1600, 1640, 1640)]
    [InlineData("#000000 3pt 4pt", true, 1600, 1600, 1680, 1660)]
    [InlineData("#000000 2pt 2pt", false, 1560, 1560, 1600, 1600)]
    [InlineData("#000000 2px 2px", true, 1600, 1600, 1600, 1600)]
    public async Task UnsupportedShadowsWarnAndRetainTheirKnownPhysicalInsets(string shadow, bool border,
        int top, int left, int bottom, int right)
    {
        var line = border ? """fo:border="2pt solid #163D85" """ : "";
        using var source = Input($"""fo:padding="6pt" {line} style:shadow="{shadow}" """);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("black lower-right offsets", error.Diagnostic.Message);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
        source.Position = 0;
        sink.Diagnostics.Clear();
        var section = Section(await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal((top, left, bottom, right), Insets(section));
        var borders = section.Element(W + "pgBorders");
        Assert.Equal(border, borders is not null);
        if (borders is not null) { Assert.Empty(ShadowEdges(borders)); }
    }

    private static IEnumerable<string> ShadowEdges(XElement borders) =>
        borders.Elements().Where(e => (string?)e.Attribute(W + "shadow") == "1").Select(e => e.Name.LocalName);

    private static (int?, int?, int?, int?) Insets(XElement section)
    {
        var margins = Assert.Single(section.Elements(W + "pgMar"));
        return ((int?)margins.Attribute(W + "top"), (int?)margins.Attribute(W + "left"),
            (int?)margins.Attribute(W + "bottom"), (int?)margins.Attribute(W + "right"));
    }

    private static XElement Section(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = Read(zip, "word/document.xml");
        Assert.Equal("Keep", Text(Assert.Single(document.Descendants(W + "p"))));
        return Assert.Single(document.Descendants(W + "sectPr"));
    }

    private static MemoryStream Input(string properties) => Input(properties, "all", "");

    private static MemoryStream Input(string properties, string usage, string defaults) => Package("<text:p>Keep</text:p>", "", $"""
        {defaults}
        <office:automatic-styles><style:page-layout style:name="Paper" style:page-usage="{usage}">
          <style:page-layout-properties {properties}/>
        </style:page-layout></office:automatic-styles>
        <office:master-styles><style:master-page style:name="Standard" style:page-layout-name="Paper"/></office:master-styles>
        """);
}

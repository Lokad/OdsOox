using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentColumnSeparatorTests
{
    [Theory]
    [InlineData(2, """style:width="0pt" style:style="dotted" """)]
    [InlineData(2, """style:width="1pt" style:style="none" """)]
    [InlineData(2, """style:width="1pt" style:height="0%" """)]
    [InlineData(1, """style:width="1pt" """)]
    public async Task InactiveSeparatorsKeepColumnsWithoutADrawing(int count, string separator)
    {
        using var source = Page(Columns(count, $"<style:column-sep {separator}/>"), "", "<text:p>Keep</text:p>");
        var document = ReadDocument(await ConvertBytes(source));
        var columns = Assert.Single(document.Descendants(W + "cols"));
        Assert.Equal(count, (int?)columns.Attribute(W + "num"));
        Assert.Equal(720, (int?)columns.Attribute(W + "space"));
        Assert.Null(columns.Attribute(W + "sep"));
    }

    [Theory]
    [InlineData("""style:width="0.75pt" """)]
    [InlineData("""style:width="2pt" style:style="dashed" style:height="65%" style:vertical-align="middle" style:color="#a64330" """)]
    public async Task ActiveSeparatorsUseAnEditableNativeRuleOnlyUnderLossPermission(string separator)
    {
        using var source = Page(Columns(2, $"<style:column-sep {separator}/>"), "", "<text:p>Keep me</text:p>");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("between occupied columns", error.Diagnostic.Message);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));

        source.Position = 0;
        sink.Diagnostics.Clear();
        var document = ReadDocument(await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal("Keep me", Text(Assert.Single(document.Descendants(W + "p"))));
        var columns = Assert.Single(document.Descendants(W + "cols"));
        Assert.Equal("1", (string?)columns.Attribute(W + "sep"));
        Assert.Equal(2, (int?)columns.Attribute(W + "num"));
        Assert.Equal(720, (int?)columns.Attribute(W + "space"));
    }

    [Fact]
    public async Task InheritedSectionRuleEndsWhenTheOriginalPageColumnsResume()
    {
        var columns = Columns(2, """<style:column-sep style:width="0.75pt"/>""");
        var styles = $"""
            <style:style style:name="Parent" style:family="section">
              <style:section-properties>{columns}</style:section-properties>
            </style:style>
            <style:style style:name="Child" style:family="section" style:parent-style-name="Parent"/>
            """;
        const string body = """
            <text:p>Before</text:p>
            <text:section text:name="Zone" text:style-name="Child"><text:p>Inside</text:p></text:section>
            <text:p>After</text:p>
            """;
        using var source = Page(Columns(2, ""), styles, body);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var document = ReadDocument(await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal("styles.xml", Assert.Single(sink.Diagnostics).Part);
        Assert.Equal(new string?[] { null, "1", null }, document.Descendants(W + "cols").Select(c => (string?)c.Attribute(W + "sep")));
        Assert.Equal(new[] { "Before", "Inside", "After" }, document.Descendants(W + "p").Select(Text).Where(t => t.Length != 0));
    }

    [Fact]
    public async Task AColumnBreakSurvivesAConflictingSeparatorOnlyChange()
    {
        var columns = Columns(2, """<style:column-sep style:width="0.75pt"/>""");
        var styles = $"""
            <style:style style:name="Region" style:family="section"><style:section-properties>{columns}</style:section-properties></style:style>
            <style:style style:name="Jump" style:family="paragraph"><style:paragraph-properties fo:break-before="column"/></style:style>
            """;
        const string body = """
            <text:p>Before</text:p>
            <text:section text:name="Zone" text:style-name="Region">
              <text:p text:style-name="Jump">After break</text:p><text:p>Next</text:p>
            </text:section>
            """;
        using var source = Page(Columns(2, ""), styles, body);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var document = ReadDocument(await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("retains the break", StringComparison.Ordinal));
        var paragraph = Assert.Single(document.Descendants(W + "p"), node =>
            string.Concat(node.Descendants(W + "t").Select(text => text.Value)) == "After break");
        Assert.Equal("column", (string?)Assert.Single(paragraph.Descendants(W + "br")).Attribute(W + "type"));
    }

    [Theory]
    [InlineData("""<style:column-sep style:width="0pt"/><style:column-sep style:width="0pt"/>""", "duplicated")]
    [InlineData("""<style:column-sep style:width="0pt" style:height="101%"/>""", "height")]
    [InlineData("""<style:column-sep style:width="0pt" style:style="waves"/>""", "line style")]
    [InlineData("""<style:column-sep style:width="0pt" style:color="#wrong"/>""", "color")]
    [InlineData("""<style:column-sep/>""", "width")]
    public async Task InvalidSeparatorDeclarationsFailEvenWithLossPermission(string separator, string message)
    {
        using var source = Page(Columns(2, separator), "", "<text:p>Keep</text:p>");
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Contains(message, error.Diagnostic.Message);
    }

    private static string Columns(int count, string children) =>
        $"""<style:columns fo:column-count="{count}" fo:column-gap="36pt">{children}</style:columns>""";

    private static MemoryStream Page(string columns, string styles, string body) => Package(body, "", $"""
        <office:styles>{styles}</office:styles>
        <office:automatic-styles>
          <style:page-layout style:name="Page"><style:page-layout-properties>{columns}</style:page-layout-properties></style:page-layout>
        </office:automatic-styles>
        <office:master-styles><style:master-page style:name="Standard" style:page-layout-name="Page"/></office:master-styles>
        """);

    private static XDocument ReadDocument(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        return Read(zip, "word/document.xml");
    }
}

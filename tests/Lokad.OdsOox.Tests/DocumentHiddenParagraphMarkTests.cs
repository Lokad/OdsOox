using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentHiddenParagraphMarkTests
{
    private const string Extension = "xmlns:lo=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\"";
    private const string Mark = Extension + " lo:marker-style-name=\"Hidden\"";
    private const string Styles = """
        <style:style style:name="Hidden" style:family="text"><style:text-properties text:display="none"/></style:style>
        <style:style style:name="Large" style:family="text"><style:text-properties fo:font-size="36pt"/></style:style>
        <style:style style:name="Visible" style:family="text"><style:text-properties text:display="true"/></style:style>
        <style:style style:name="A" style:family="paragraph"><style:paragraph-properties fo:line-height="42pt"><style:tab-stops>
          <style:tab-stop style:position="100pt" style:type="left"/>
        </style:tab-stops></style:paragraph-properties></style:style>
        <style:style style:name="B" style:family="paragraph"><style:paragraph-properties fo:line-height="42pt"><style:tab-stops>
          <style:tab-stop style:position="100pt" style:type="left"/>
        </style:tab-stops></style:paragraph-properties></style:style>
        <style:style style:name="C" style:family="paragraph"><style:paragraph-properties fo:line-height="24pt"><style:tab-stops>
          <style:tab-stop style:position="140pt" style:type="left"/>
        </style:tab-stops></style:paragraph-properties></style:style>
        """;

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("true")]
    public async Task EquivalentIndependentlyDeclaredLayoutsKeepTheirHiddenMark(string? value)
    {
        using var input = Source($"""
            <text:p text:style-name="A" {Mark}>first</text:p><text:p text:style-name="B">next</text:p>
            """, value);
        using var document = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var paragraphs = Read(document, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(new[] { "first", "next" }, paragraphs.Select(Text));
        Assert.Equal(new string?[] { "1", null }, paragraphs.Select(MarkVisibility));
        Assert.Empty(paragraphs[0].Elements(W + "r").Descendants(W + "vanish"));
        Assert.Null(document.GetEntry("word/settings.xml"));
    }

    [Theory]
    [InlineData("false", "the source paragraph properties")]
    [InlineData("true", "Writer's per-line properties")]
    public async Task DifferentLayoutsRequireLossPermissionAndKeepBothAuthoredParagraphs(string value, string differingLayout)
    {
        using var input = Source($"""
            <text:p text:style-name="A" {Mark}>first</text:p><text:p text:style-name="C">next</text:p>
            """, value);
        using var document = new ZipArchive(new MemoryStream(await ConvertLossy(input, 1, differingLayout)));
        var paragraphs = Read(document, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(new[] { "first", "next" }, paragraphs.Select(Text));
        Assert.Equal(new string?[] { "1", null }, paragraphs.Select(MarkVisibility));
        Assert.Equal(new[] { "840", "480" }, paragraphs.Select(p => (string?)p.Descendants(W + "spacing").Single().Attribute(W + "line")));
    }

    [Fact]
    public async Task NativeParagraphHostsKeepAnchorsAndVisibilityLocal()
    {
        using var input = Source($"""
            <text:p text:style-name="A" {Mark}>before</text:p>
            <table:table table:name="T"><table:table-column table:number-columns-repeated="2"/><table:table-row>
              <table:table-cell><text:p text:style-name="A" {Mark}>first cell</text:p></table:table-cell>
              <table:table-cell><text:p text:style-name="C">second cell</text:p></table:table-cell>
            </table:table-row></table:table>
            <text:p text:style-name="C" {Mark}/><text:p text:style-name="C">after empty</text:p>
            <text:p {Mark}>end</text:p>
            """, "true");
        using var document = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var paragraphs = Read(document, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(new[] { "before", "first cell", "second cell", "", "after empty", "end" }, paragraphs.Select(Text));
        Assert.Equal(new string?[] { "1", "1", null, "1", null, "1" }, paragraphs.Select(MarkVisibility));
    }

    [Fact]
    public async Task PlainSectionBoundariesAreDiagnosedWithTheMarksStillEditable()
    {
        using var input = Source($"""
            <text:p {Mark}>before</text:p><text:section text:name="Group">
              <text:p>in</text:p><text:p {Mark}>last</text:p>
            </text:section><text:p>after</text:p>
            """, null);
        using var document = new ZipArchive(new MemoryStream(await ConvertLossy(input, 2, "a source section boundary")));
        var body = Read(document, "word/document.xml");
        var paragraphs = body.Descendants(W + "p").ToArray();
        Assert.Equal(new[] { "before", "in", "last", "after" }, paragraphs.Select(Text));
        Assert.Equal(new string?[] { "1", null, "1", null }, paragraphs.Select(MarkVisibility));
        Assert.Equal("Group", (string?)Assert.Single(body.Descendants(W + "bookmarkStart")).Attribute(W + "name"));
    }

    [Fact]
    public async Task HiddenMarksPreserveTheListCounterAndItsParagraphs()
    {
        const string numbers = """
            <text:list-style style:name="N"><text:list-level-style-number text:level="1" style:num-format="1" style:num-suffix=")"/>
            </text:list-style>
            """;
        using var input = Package($"""
            <text:list text:style-name="N"><text:list-item><text:p {Mark}>one</text:p></text:list-item>
              <text:list-item><text:p>two</text:p></text:list-item><text:list-item><text:p>three</text:p></text:list-item>
            </text:list>
            """, Styles + numbers, "");
        using var document = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var body = Read(document, "word/document.xml");
        var paragraphs = body.Descendants(W + "p").ToArray();
        Assert.Equal(new string?[] { "1", null, null }, paragraphs.Select(MarkVisibility));
        Assert.Single(paragraphs.Select(p => (string?)p.Descendants(W + "numId").Single().Attribute(W + "val")).Distinct());
        Assert.Equal(new[] { "1)", "2)", "3)" }, DocumentNumbering.Labels(body, Read(document, "word/numbering.xml")));
    }

    [Fact]
    public async Task RunVisibilityAndParagraphMarkVisibilityAreIndependent()
    {
        using var input = Source($"""
            <text:p {Extension} lo:marker-style-name="Visible"><text:span text:style-name="Hidden">run</text:span></text:p>
            <text:p>next</text:p>
            """, "false");
        using var document = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var paragraphs = Read(document, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(new string?[] { "0", null }, paragraphs.Select(MarkVisibility));
        var run = Assert.Single(paragraphs[0].Elements(W + "r"));
        Assert.Equal("1", (string?)Assert.Single(run.Descendants(W + "vanish")).Attribute(W + "val"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task StyledWhitespaceBeforeAHiddenMarkCanAlterFontDependentLineSpacing(bool spaces, bool fixedHeight)
    {
        var style = fixedHeight ? "text:style-name=\"A\"" : "";
        var whitespace = spaces ? "<text:s text:c=\"2\"/>" : "";
        using var input = Source($"""
            <text:p {style} {Mark}>before<text:span text:style-name="Large"><text:line-break/>{whitespace}</text:span></text:p>
            <text:p {style}>next</text:p>
            """, "true");
        var bytes = spaces && !fixedHeight ? await ConvertLossy(input, 1, "styled whitespace before a hidden paragraph mark") : await ConvertBytes(input);
        using var document = new ZipArchive(new MemoryStream(bytes));
        var paragraph = Read(document, "word/document.xml").Descendants(W + "p").First();
        Assert.Equal(spaces ? "before\n  " : "before\n", Text(paragraph));
        Assert.Equal("1", MarkVisibility(paragraph));
        var run = Assert.Single(paragraph.Descendants(W + "br")).Parent!;
        Assert.Equal("72", (string?)run.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
    }

    private static MemoryStream Source(string body, string? value)
    {
        var input = Package(body, Styles, "");
        if (value is not null)
        {
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
                DocumentSettingsTests.Item("HiddenParagraphMarkPerLineProperties", "boolean", value)));
        }
        return input;
    }

    private static string? MarkVisibility(XElement paragraph) =>
        (string?)paragraph.Element(W + "pPr")?.Element(W + "rPr")?.Element(W + "vanish")?.Attribute(W + "val");

    private static async Task<byte[]> ConvertLossy(MemoryStream input, int diagnostics, string expected)
    {
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("content.xml", failure.Diagnostic.Part);
        Assert.Contains(expected, failure.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(diagnostics, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, note => Assert.Contains(expected, note.Message, StringComparison.Ordinal));
        return bytes;
    }
}

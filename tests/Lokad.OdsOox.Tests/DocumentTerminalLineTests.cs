using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentTerminalLineTests
{
    private const string Mark = "xmlns:lo=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\" lo:marker-style-name=\"Marker\"";
    private const string Styles = """
        <style:style style:name="Marker" style:family="text"><style:text-properties fo:font-size="52pt"/></style:style>
        <style:style style:name="Break" style:family="text"><style:text-properties fo:font-size="36pt"/></style:style>
        <style:style style:name="Fixed" style:family="paragraph"><style:paragraph-properties fo:line-height="28pt"/></style:style>
        """;

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("false", "false", true)]
    [InlineData("false", "1", false)]
    [InlineData("true", "false", true)]
    [InlineData("true", "true", true)]
    public async Task AStyledTerminalBreakUsesTheSelectedSourceMetrics(string? breakFont, string? markFont, bool diagnose)
    {
        using var input = MakeSource("", "", breakFont, markFont);
        using var package = new ZipArchive(new MemoryStream(await Convert(input, diagnose)));
        var paragraph = Read(package, "word/document.xml").Descendants(W + "p").First();
        var mark = paragraph.Element(W + "pPr")?.Element(W + "rPr");
        Assert.Equal("104", (string?)mark?.Element(W + "sz")?.Attribute(W + "val"));
        var lineBreak = Assert.Single(paragraph.Descendants(W + "br"));
        Assert.Equal("72", (string?)lineBreak.Parent?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
        Assert.Null(package.GetEntry("word/settings.xml"));
    }

    [Theory]
    [InlineData("<text:s text:c=\"3\"/>", "", true)]
    [InlineData("<text:tab/>", "", true)]
    [InlineData("visible", "", false)]
    [InlineData("<text:s text:c=\"3\"/>", "text:style-name=\"Fixed\"", false)]
    [InlineData("<text:bookmark text:name=\"AfterBreak\"/>", "", false)]
    public async Task TrailingContentAndFixedHeightControlWhetherTheDifferenceIsActive(string tail, string paragraphStyle, bool diagnose)
    {
        using var input = MakeSource(tail, paragraphStyle, "true", "true");
        using var package = new ZipArchive(new MemoryStream(await Convert(input, diagnose)));
        var paragraph = Read(package, "word/document.xml").Descendants(W + "p").First();
        Assert.Single(paragraph.Descendants(W + "br"));
        Assert.Equal(tail.Contains("<text:tab", StringComparison.Ordinal) ? 1 : 0, paragraph.Descendants(W + "tab").Count());
        Assert.Equal(tail.Contains("<text:bookmark", StringComparison.Ordinal) ? 1 : 0, paragraph.Descendants(W + "bookmarkStart").Count());
        var text = tail switch { "<text:s text:c=\"3\"/>" => "   ", "<text:tab/>" => "\t", "visible" => "visible", _ => "" };
        Assert.Equal("before\n" + text, Text(paragraph));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<text:span text:style-name=\"Break\"><text:s text:c=\"3\"/></text:span>")]
    public async Task WriterUsesOrdinaryMetricsForABlankParagraphWithoutABreak(string body)
    {
        using var input = Package($"<text:p {Mark}>{body}</text:p><text:p>after</text:p>", Styles, "");
        AddPolicies(input, "true", "true");
        using var package = new ZipArchive(new MemoryStream(await Convert(input, true)));
        var paragraph = Read(package, "word/document.xml").Descendants(W + "p").First();
        Assert.Empty(paragraph.Descendants(W + "br"));
        Assert.Equal(body.Length == 0 ? "" : "   ", Text(paragraph));
        Assert.Equal("104", (string?)paragraph.Element(W + "pPr")?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
    }

    [Fact]
    public async Task WhitespaceWithTheSameFaceCanMatchTheMarkAtItsLargestSize()
    {
        using var input = MakeSource("<text:s/><text:span text:style-name=\"Marker\"><text:s/></text:span>", "", "false", "false");
        using var package = new ZipArchive(new MemoryStream(await Convert(input, false)));
        Assert.Equal("before\n  ", Text(Read(package, "word/document.xml").Descendants(W + "p").First()));
    }

    private static MemoryStream MakeSource(string tail, string paragraphStyle, string? breakFont, string? markFont)
    {
        var input = Package($"""
            <text:p {Mark} {paragraphStyle}>before<text:span text:style-name="Break"><text:line-break/></text:span>{tail}</text:p>
            <text:p>after</text:p>
            """, Styles, "");
        if (breakFont is not null && markFont is not null)
        {
            AddPolicies(input, breakFont, markFont);
        }
        return input;
    }

    private static void AddPolicies(MemoryStream input, string breakFont, string markFont)
        => DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            DocumentSettingsTests.Item("ApplyTextAttrToEmptyLineAtEndOfParagraph", "boolean", breakFont) +
            DocumentSettingsTests.Item("ApplyParagraphMarkFormatToEmptyLineAtEndOfParagraph", "boolean", markFont)));

    private static async Task<byte[]> Convert(MemoryStream input, bool diagnose)
    {
        const string message = "Word uses paragraph-mark metrics for the final empty line.";
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!diagnose) { return await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink); }
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("content.xml", failure.Diagnostic.Part);
        Assert.StartsWith(message, failure.Diagnostic.Message);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.StartsWith(message, Assert.Single(sink.Diagnostics).Message);
        return bytes;
    }
}

using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentParagraphMarkTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private const string Mark = "xmlns:lo=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\" lo:marker-style-name=\"Marker\"";
    private const string MarkStyle = "fo:font-weight=\"bold\" fo:color=\"#c02060\"";

    [Theory]
    [InlineData("1")]
    [InlineData("false")]
    public async Task ConfigurationWithoutMarkerReferencesAddsNoNativeSetting(string value)
    {
        using var baseline = Source(null, false, false, "", MarkStyle);
        using var input = Source(value, false, false, "", MarkStyle);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task ActiveMarkerFormatsTheMarkWithoutChangingBodyOrNumbering()
    {
        using var input = Source("true", false, true, Mark, MarkStyle);
        await DocumentLayoutSettingsTests.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            using var package = ZipFile.OpenRead(path);
            var paragraphs = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(new[] { "Marked", "Next", "Heading", "Plain" }, paragraphs.Select(TextDocumentConversionTests.Text));
            foreach (var paragraph in new[] { paragraphs[0], paragraphs[2], paragraphs[3] })
            {
                var mark = ParaMark(paragraph);
                Assert.Equal("1", (string?)mark?.Element(W + "b")?.Attribute(W + "val"));
                Assert.Equal("C02060", (string?)mark?.Element(W + "color")?.Attribute(W + "val"));
                Assert.DoesNotContain(paragraph.Elements(W + "r").Descendants(W + "color"), color => (string?)color.Attribute(W + "val") == "C02060");
            }
            Assert.Null(paragraphs[1].Element(W + "pPr")?.Element(W + "rPr"));
            var numbers = paragraphs.Take(2).Select(p => p.Descendants(W + "numId").Single().Attribute(W + "val")?.Value).ToArray();
            Assert.False(string.IsNullOrEmpty(numbers[0]));
            Assert.Equal(numbers[0], numbers[1]);
            Assert.Equal("0", (string?)paragraphs[2].Descendants(W + "outlineLvl").Single().Attribute(W + "val"));
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public async Task DisabledCouplingKeepsPlainMarkAndDiagnosesUnprotectedLabel(string? setting)
    {
        using var input = Source(setting, false, false, Mark, MarkStyle);
        const string warning = "Word applies paragraph-mark formatting to numbering even when the Writer flag is off.";
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("content.xml", failure.Diagnostic.Part);
        Assert.StartsWith(warning, failure.Diagnostic.Message);

        input.Position = 0;
        sink = new();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.StartsWith(warning, Assert.Single(sink.Diagnostics).Message);
        using var package = new ZipArchive(new MemoryStream(bytes));
        var paragraphs = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(new[] { "Marked", "Next", "Plain" }, paragraphs.Select(TextDocumentConversionTests.Text));
        Assert.Null(paragraphs[0].Element(W + "pPr")?.Element(W + "rPr"));
        Assert.Equal("C02060", (string?)ParaMark(paragraphs[2])?.Element(W + "color")?.Attribute(W + "val"));
    }

    [Fact]
    public async Task DisabledCouplingRetainsMarkWhenTheLevelControlsColorAndWeight()
    {
        using var input = Source("false", true, false, Mark, MarkStyle);
        await DocumentLayoutSettingsTests.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            using var package = ZipFile.OpenRead(path);
            var paragraph = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p").First();
            Assert.Equal("C02060", (string?)ParaMark(paragraph)?.Element(W + "color")?.Attribute(W + "val"));
            var level = TextDocumentConversionTests.Read(package, "word/numbering.xml").Descendants(W + "lvl").First();
            Assert.Equal("224466", (string?)level.Descendants(W + "color").Single().Attribute(W + "val"));
            Assert.Equal("0", (string?)level.Descendants(W + "b").Single().Attribute(W + "val"));
        });
    }

    [Fact]
    public async Task NumberedSuperscriptMarkerKeepsItsColorUnderLossPermission()
    {
        using var input = Source("true", false, false, Mark, MarkStyle + " style:text-position=\"super 58%\"");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.StartsWith("Some paragraph-mark text properties", failure.Diagnostic.Message);
        input.Position = 0;
        sink = new();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.StartsWith("Some paragraph-mark text properties", Assert.Single(sink.Diagnostics).Message);
        using var package = new ZipArchive(new MemoryStream(bytes));
        var paragraph = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p").First();
        Assert.Equal("C02060", (string?)ParaMark(paragraph)?.Element(W + "color")?.Attribute(W + "val"));
        Assert.Empty(paragraph.Descendants(W + "vertAlign"));
    }

    [Fact]
    public async Task NativeMarkerRetainsFixedUnderlineColor()
    {
        using var input = Source("false", false, false, Mark,
            "style:text-underline-style=\"solid\" style:text-underline-color=\"#226644\"");
        await DocumentLayoutSettingsTests.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            using var package = ZipFile.OpenRead(path);
            var first = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p").First();
            var underline = ParaMark(first)?.Element(W + "u");
            Assert.Equal("single", (string?)underline?.Attribute(W + "val"));
            Assert.Equal("226644", (string?)underline?.Attribute(W + "color"));
        });
    }

    [Fact]
    public async Task EquivalentWesternAndAsianMarkerMetricsShareTheNativeProperties()
    {
        using var input = Source("true", false, false, Mark,
            "fo:font-size=\"14pt\" style:font-size-asian=\"14pt\" fo:font-weight=\"bold\" style:font-weight-asian=\"bold\"");
        using var package = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var first = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p").First();
        Assert.Equal("28", (string?)ParaMark(first)?.Element(W + "sz")?.Attribute(W + "val"));
        Assert.Equal("1", (string?)ParaMark(first)?.Element(W + "b")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("fo:font-weight=\"bold\"", "b")]
    [InlineData("fo:font-style=\"italic\"", "i")]
    public async Task NativeBulletDiagnosesIgnoredMarkFormattingAndRetainsTheEditableMark(string property, string wordProperty)
    {
        using var input = TextDocumentConversionTests.Package(
            $"<text:list text:style-name=\"L\"><text:list-item><text:p {Mark}>Bullet</text:p></text:list-item></text:list>",
            $"<style:style style:name=\"Marker\" style:family=\"text\"><style:text-properties {property}/></style:style>",
            "<office:styles><text:list-style style:name=\"L\"><text:list-level-style-bullet text:level=\"1\" text:bullet-char=\"x\"/></text:list-style></office:styles>");
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            DocumentSettingsTests.Item("ApplyParagraphMarkFormatToNumbering", "boolean", "true")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.StartsWith("Word ignores paragraph-mark weight and posture", failure.Diagnostic.Message);
        input.Position = 0;
        sink = new();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.StartsWith("Word ignores paragraph-mark weight and posture", Assert.Single(sink.Diagnostics).Message);
        using var package = new ZipArchive(new MemoryStream(bytes));
        var paragraph = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "p").Single();
        Assert.Equal("1", (string?)ParaMark(paragraph)?.Element(W + wordProperty)?.Attribute(W + "val"));
        Assert.Equal("Bullet", TextDocumentConversionTests.Text(paragraph));
    }

    private static XElement? ParaMark(XElement paragraph) => paragraph.Element(W + "pPr")?.Element(W + "rPr");

    private static MemoryStream Source(string? setting, bool levelStyle, bool heading, string mark, string markerProperties)
    {
        var input = TextDocumentConversionTests.Package(
            $"<text:list text:style-name=\"L\"><text:list-item><text:p {mark}>Marked</text:p></text:list-item><text:list-item><text:p>Next</text:p></text:list-item></text:list>"
            + (heading ? $"<text:h text:outline-level=\"1\" {mark}>Heading</text:h>" : "") + $"<text:p {mark}>Plain</text:p>",
            $"<style:style style:name=\"Marker\" style:family=\"text\"><style:text-properties {markerProperties}/></style:style>",
            $"""
            <office:styles>
              <style:style style:name="Override" style:family="text"><style:text-properties fo:font-weight="normal" fo:color="#224466"/></style:style>
              <text:list-style style:name="L"><text:list-level-style-number text:level="1" style:num-format="1" {(levelStyle ? "text:style-name=\"Override\"" : "")}/></text:list-style>
              <text:outline-style style:name="Outline"><text:outline-level-style text:level="1" style:num-format="1"/></text:outline-style>
            </office:styles>
            """);
        if (setting is not null)
        {
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
                DocumentSettingsTests.Item("ApplyParagraphMarkFormatToNumbering", "boolean", setting)));
        }
        return input;
    }
}

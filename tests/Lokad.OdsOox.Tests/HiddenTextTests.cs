using System.IO.Compression;
using System.Text.Json;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class HiddenTextTests
{
    [Theory]
    [InlineData("text:display=\"none\"", true)]
    [InlineData("text:display=\"true\"", false)]
    [InlineData("text:display=\"condition\" text:condition=\"none\"", true)]
    [InlineData("text:condition=\" none \" text:display=\" condition \"", true)]
    [InlineData("text:display=\" \ttrue\r\n\"", false)]
    public async Task FixedVisibilityUsesNativeHiddenWithoutRemovingStoredText(string attributes, bool hidden)
    {
        using var input = Source(attributes);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => Check(path, "KEEP 世界 🧮", hidden));
    }

    [Theory]
    [InlineData("text:display=\"\"")] [InlineData("text:display=\"false\"")]
    [InlineData("text:display=\"1\"")] [InlineData("text:display=\"NONE\"")]
    [InlineData("text:display=\" none \"")] [InlineData("text:display=\"condition\"")]
    [InlineData("text:display=\"condition\" text:condition=\"\"")]
    [InlineData("text:display=\"condition\" text:condition=\"of:=1\"")]
    [InlineData("text:condition=\"none\"")]
    [InlineData("text:display=\"true\" text:condition=\"none\"")]
    [InlineData("text:display=\"none\" text:condition=\"none\"")]
    public async Task MalformedKnownPoliciesFailEvenInUnusedStylesUnderBothLossPolicies(string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:p>UNUSED</text:p>", Style("P", "paragraph", null, attributes), "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite);
        }
    }

    [Fact]
    public async Task MissingVisibilityDoesNotInventAnExplicitNativePolicy()
    {
        using var input = Source(""); using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        foreach (var part in new[] { "word/document.xml", "word/styles.xml" }) { Assert.Empty(Read(zip, part).Descendants(W + "vanish")); }
    }

    [Theory]
    [InlineData("none", true)] [InlineData("true", false)]
    public async Task NamespaceAliasesRetainTheSamePolicyAndForeignAttributesKeepTheirLossBoundary(string value, bool hidden)
    {
        using var original = Source("text:display=\"" + value + "\"");
        using var alias = Source("xmlns:t=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" t:display=\"" + value + "\"");
        Assert.Equal(await ConvertBytes(original), await ConvertBytes(alias));
        using var foreign = Source("xmlns:x=\"urn:other\" x:display=\"none\" text:display=\"" + value + "\"");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(foreign, UnsupportedContentHandling.AllowLossy, sink), path => Check(path, "KEEP 世界 🧮", hidden)); Assert.Single(sink.Diagnostics);
    }

    [Fact]
    public async Task ParagraphDefaultsAndNestedVisibleResetsComposeWithoutNativeToggleCancellation()
    {
        using var input = Package("<text:p>FIRSTSECRET <text:span text:style-name=\"V\">FIRSTVISIBLE <text:span text:style-name=\"H\">SECONDSECRET</text:span> LASTVISIBLE</text:span> LASTSECRET</text:p>", "",
            "<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties text:display=\"none\"/></style:default-style>"
            + Style("V", "text", null, "text:display=\"true\"") + Style("H", "text", null, "text:display=\"none\"") + "</office:styles>");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            foreach (var text in new[] { "FIRSTSECRET", "SECONDSECRET", "LASTSECRET" }) { Check(path, text, true); }
            Check(path, "FIRSTVISIBLE", false); Check(path, "LASTVISIBLE", false);
        });
    }

    [Fact]
    public async Task RepeatedCellsRetainHiddenDefaultsAndExplicitCharacterResets()
    {
        using var input = Package("<table:table><table:table-column/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:style-name=\"Cell\"><text:p>SECRET<text:span text:style-name=\"V\">SHOW</text:span></text:p></table:table-cell></table:table-row></table:table>", "",
            "<office:styles>" + Style("Cell", "table-cell", null, "text:display=\"none\"") + Style("V", "text", null, "text:display=\"true\"") + "</office:styles>");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "SECRET", hidden = true, paragraph = 0 }, new { text = "SHOW", hidden = false, paragraph = 0 }, new { text = "SECRET", hidden = true, paragraph = 1 }, new { text = "SHOW", hidden = false, paragraph = 1 } })));
        });
    }

    [Theory]
    [InlineData("header")] [InlineData("note")] [InlineData("comment")]
    public async Task SecondaryStoriesRetainStoredTextAndIndependentVisibilityResets(string story)
    {
        var common = "<office:styles>" + Style("H", "text", null, "text:display=\"none\"") + Style("V", "text", "H", "text:display=\"true\"")
            + "<style:style style:name=\"Main\" style:family=\"paragraph\" style:master-page-name=\"A\"/></office:styles>";
        const string inner = "<text:p><text:span text:style-name=\"H\">SECRET<text:span text:style-name=\"V\">SHOW</text:span></text:span></text:p>";
        var body = "<text:p" + (story == "header" ? " text:style-name=\"Main\"" : "") + ">MAIN";
        if (story == "header") { common += TextDocumentHeaderFooterTests.Styles("<style:header>" + inner + "</style:header>", "", ""); }
        else if (story == "note") { body += TextDocumentNoteTests.Note("footnote", "1", inner, ""); }
        else { body += "<office:annotation>" + inner + "</office:annotation>"; }
        using var input = Package(body + "</text:p>", "", common); using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var xml = Read(zip, story == "header" ? "word/header1.xml" : story == "note" ? "word/footnotes.xml" : "word/comments.xml");
        foreach (var (text, hidden) in new[] { ("SECRET", true), ("SHOW", false) })
        {
            var run = xml.Descendants(W + "r").Single(r => r.Elements(W + "t").Any(t => t.Value == text));
            Assert.Equal(hidden ? "1" : "0", (string?)run.Element(W + "rPr")?.Element(W + "vanish")?.Attribute(W + "val"));
        }
    }

    private static MemoryStream Source(string attributes) => Package("<text:p text:style-name=\"P\">KEEP 世界 🧮</text:p>", Style("P", "paragraph", null, attributes), "");
    private static string Style(string name, string family, string? parent, string attributes)
        => "<style:style style:name=\"" + name + "\" style:family=\"" + family + "\"" + (parent is null ? "" : " style:parent-style-name=\"" + parent + "\"") + "><style:text-properties " + attributes + "/></style:style>";
    private static void Check(string path, string text, bool hidden) => Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text, hidden } })));
}

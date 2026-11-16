using System.IO.Compression;
using System.Text.Json;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class CapitalHyphenationTests
{
    private const string Loext = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";

    [Theory]
    [InlineData("true", true)] [InlineData("false", false)]
    [InlineData(" \ttrue\r\n", true)] [InlineData(" \tfalse\r\n", false)]
    public async Task ExactPoliciesKeepStoredCaseAndTheParagraphMask(string token, bool expected)
    {
        using var input = Package("<text:p text:style-name=\"P\">INTERNATIONALIZATION mixed</text:p>", Style("P", null, token, "2", true), "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            Check(path, expected, 2); Assert.True(Assert.Single(DocumentHyphenation.Read(path).Paragraphs));
            using var zip = ZipFile.OpenRead(path); Assert.Equal("INTERNATIONALIZATION mixed", Text(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
        });
    }

    [Theory]
    [InlineData("")] [InlineData("1")] [InlineData("0")] [InlineData("TRUE")]
    [InlineData("False")] [InlineData("yes")] [InlineData("inherit")] [InlineData(" true ")]
    public async Task InvalidKnownPoliciesFailInUnusedStylesUnderBothLossModes(string token)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:p>KEEP</text:p>", Style("Unused", null, token, null, true), "");
            Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new()))).Failure);
        }
    }

    [Fact]
    public async Task NamedParentsAutomaticOverridesAndUnusedStylesResolveBeforeGlobalSelection()
    {
        var common = "<office:styles>" + Style("Parent", null, "true", "2", true)
            + Style("Child", "Parent", null, null, null) + Style("Unused", null, "false", "1", true) + "</office:styles>";
        using var input = Package("<text:p text:style-name=\"Child\">INHERITED</text:p><text:p text:style-name=\"A\">AUTOMATIC</text:p>", Style("A", "Parent", "true", null, null), common);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => Check(path, true, 2));
    }

    [Fact]
    public async Task AnExplicitFalseResetOverridesItsUnusedTrueParent()
    {
        using var input = Package("<text:p text:style-name=\"Reset\">ALLOW CAPS</text:p>", "",
            "<office:styles>" + Style("Parent", null, "true", null, true) + Style("Reset", "Parent", "false", null, null) + "</office:styles>");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { Check(path, false, 0); Assert.True(DocumentHyphenation.Read(path).Automatic); });
    }

    [Theory]
    [InlineData("caps", false)] [InlineData("caps", true)]
    [InlineData("ladder", false)] [InlineData("ladder", true)]
    [InlineData("both", false)] [InlineData("both", true)]
    public async Task ConflictingPoliciesOmitOnlyTheirOwnSettingInEitherSourceOrder(string conflict, bool reverse)
    {
        var paragraphs = new[] { "<text:p text:style-name=\"P\">FIRST</text:p>", "<text:p text:style-name=\"Q\">SECOND</text:p>" };
        if (reverse) { Array.Reverse(paragraphs); }
        var styles = Style("P", null, "true", "2", true) + Style("Q", null, conflict == "ladder" ? "true" : "false", conflict == "caps" ? "2" : "3", true);
        using var strict = Package(string.Concat(paragraphs), styles, "");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(strict))).Failure);
        using var lossy = Package(string.Concat(paragraphs), styles, ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            Check(path, conflict == "ladder", conflict == "caps" ? 2 : 0); Assert.Equal(new[] { true, true }, DocumentHyphenation.Read(path).Paragraphs);
            using var zip = ZipFile.OpenRead(path); var settings = Read(zip, "word/settings.xml");
            Assert.Equal(conflict == "caps" ? 1 : 0, settings.Descendants(W + "consecutiveHyphenLimit").Count());
            Assert.Equal(conflict == "ladder" ? 1 : 0, settings.Descendants(W + "doNotHyphenateCaps").Count());
            Assert.Equal(reverse ? new[] { "SECOND", "FIRST" } : new[] { "FIRST", "SECOND" }, Read(zip, "word/document.xml").Descendants(W + "p").Select(Text));
        });
        Assert.Equal(conflict == "both" ? 2 : 1, sink.Diagnostics.Count);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MissingPolicyOnAnEnabledNeighborDoesNotBecomeAnImplicitRestriction(bool reverse)
    {
        var paragraphs = new[] { "<text:p text:style-name=\"P\">RESTRICTED</text:p>", "<text:p text:style-name=\"Q\">ALLOW CAPS</text:p>" };
        if (reverse) { Array.Reverse(paragraphs); }
        using var input = Package(string.Concat(paragraphs), Style("P", null, "true", null, true) + Style("Q", null, null, null, true), "");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input))).Failure);
    }

    [Fact]
    public async Task DisabledDeclaredDefaultsKeepThePolicyWithoutEnablingHyphenation()
    {
        using var input = Package("<text:p>DISABLED</text:p>", "", "<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties xmlns:l=\"" + Loext + "\" l:hyphenation-no-caps=\"true\" fo:hyphenate=\"false\"/></style:default-style></office:styles>");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { Check(path, true, 0); Assert.False(DocumentHyphenation.Read(path).Automatic); });
    }

    [Theory]
    [InlineData("text")] [InlineData("table-cell")] [InlineData("label")]
    public async Task NonParagraphPoliciesKeepTheirLossBoundary(string family)
    {
        var styles = family == "label"
            ? "<text:list-style style:name=\"L\"><text:list-level-style-bullet text:level=\"1\" text:bullet-char=\"*\"><style:text-properties xmlns:l=\"" + Loext + "\" l:hyphenation-no-caps=\"true\"/></text:list-level-style-bullet></text:list-style>"
            : "<style:style style:name=\"C\" style:family=\"" + family + "\"><style:text-properties xmlns:l=\"" + Loext + "\" l:hyphenation-no-caps=\"true\"/></style:style>";
        using var strict = Package("<text:p>KEEP</text:p>", styles, "");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(strict))).Failure);
        using var lossy = Package("<text:p>KEEP</text:p>", styles, ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path => Check(path, false, 0));
        Assert.Single(sink.Diagnostics);
    }

    [Fact]
    public async Task PrefixAndAttributeOrderHaveIdenticalNativeMeaning()
    {
        using var first = Package("<text:p text:style-name=\"P\">CAPS</text:p>", Style("P", null, "true", "2", true), "");
        var spelling = Style("P", null, "true", "2", true).Replace("xmlns:l=", "xmlns:other=", StringComparison.Ordinal).Replace("l:hyphenation-no-caps", "other:hyphenation-no-caps", StringComparison.Ordinal);
        spelling = spelling.Replace("other:hyphenation-no-caps=\"true\" fo:hyphenate=\"true\"", "fo:hyphenate=\"true\" other:hyphenation-no-caps=\"true\"", StringComparison.Ordinal);
        using var second = Package("<text:p text:style-name=\"P\">CAPS</text:p>", spelling, ""); Assert.Equal(await ConvertBytes(first), await ConvertBytes(second));
    }

    [Theory]
    [InlineData("header")] [InlineData("note")] [InlineData("comment")]
    public async Task SecondaryStoriesCannotSilentlyChangeTheMainCapitalPolicy(string story)
    {
        var common = "<office:styles>" + Style("Main", null, "true", "2", true) + Style("Other", null, "false", "2", true) + "</office:styles>";
        var inner = "<text:p text:style-name=\"Other\">OTHER CAPS</text:p>";
        var body = "<text:p text:style-name=\"" + (story == "header" ? "A" : "Main") + "\">MAIN CAPS";
        if (story == "note") { body += TextDocumentNoteTests.Note("footnote", "1", inner, ""); }
        if (story == "comment") { body += "<office:annotation>" + inner + "</office:annotation>"; }
        body += "</text:p>";
        var automatic = story == "header" ? "<style:style style:name=\"A\" style:family=\"paragraph\" style:parent-style-name=\"Main\" style:master-page-name=\"A\"/>" : "";
        if (story == "header") { common += TextDocumentHeaderFooterTests.Styles("<style:header>" + inner + "</style:header>", "", ""); }
        using var strict = Package(body, automatic, common);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(strict))).Failure);
        using var lossy = Package(body, automatic, common); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path => Check(path, false, 2)); Assert.Single(sink.Diagnostics);
    }

    private static string Style(string name, string? parent, string? caps, string? limit, bool? enabled)
        => "<style:style style:name=\"" + name + "\" style:family=\"paragraph\"" + (parent is null ? "" : " style:parent-style-name=\"" + parent + "\"") + ">"
            + (limit is null ? "" : "<style:paragraph-properties fo:hyphenation-ladder-count=\"" + limit + "\"/>")
            + "<style:text-properties xmlns:l=\"" + Loext + "\"" + (caps is null ? "" : " l:hyphenation-no-caps=\"" + caps + "\"")
            + (enabled is null ? "" : " fo:hyphenate=\"" + (enabled.Value ? "true" : "false") + "\"") + "/></style:style>";

    internal static void Check(string path, bool caps, int limit) => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { doNotHyphenateCaps = caps, consecutiveHyphenLimit = limit })));
    private static async Task<byte[]> Convert(MemoryStream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }
}

using System.IO.Compression;
using System.Text.Json;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class HyphenationLadderTests
{
    [Theory]
    [InlineData("no-limit", 0)] [InlineData("1", 1)] [InlineData("2", 2)]
    [InlineData("+0002", 2)] [InlineData(" \t2\r\n", 2)]
    [InlineData("32767", 32767)] [InlineData("32768", 32768)] [InlineData("65535", 65535)]
    public async Task ExactLadderCountsMapWithoutChangingTheParagraphMask(string count, int expected)
    {
        using var input = Package("<text:p text:style-name=\"P\">internationalization</text:p>", Style("P", null, count, true), "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            Check(path, expected); Assert.True(Assert.Single(DocumentHyphenation.Read(path).Paragraphs));
            using var zip = ZipFile.OpenRead(path); Assert.Equal("internationalization", Text(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
        });
    }

    [Theory]
    [InlineData("")] [InlineData("0")] [InlineData("+0")] [InlineData("-0")] [InlineData("-1")]
    [InlineData("1.0")] [InlineData("1e1")] [InlineData("NO-LIMIT")] [InlineData("no limit")] [InlineData(" 2 ")]
    public async Task InvalidKnownCountsFailUnderBothPoliciesIncludingUnusedStyles(string count)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:p>keep</text:p>", Style("Unused", null, count, false), "");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy)); Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Theory]
    [InlineData("65536")] [InlineData("2147483648")] [InlineData("999999999999999999999999999999999999999999999999999999")]
    public async Task CountsOutsideNativeStorageFailWithoutClampingOrLossySuccess(string count)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:p>keep</text:p>", Style("Unused", null, count, false), "");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy)); Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        }
    }

    [Fact]
    public async Task DefaultsParentsAutomaticOverridesAndRepeatedCellsShareOneResolvedPolicy()
    {
        var common = "<office:styles><style:default-style style:family=\"paragraph\"><style:paragraph-properties fo:hyphenation-ladder-count=\"2\"/></style:default-style>"
            + Style("On", null, null, true) + Style("Child", "On", null, null) + Style("Unused", null, "1", true) + "</office:styles>";
        using var input = Package("<text:p text:style-name=\"Child\">inherited</text:p><text:p text:style-name=\"A\">automatic</text:p>"
            + "<table:table><table:table-column/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell><text:p text:style-name=\"Child\">repeated</text:p></table:table-cell></table:table-row></table:table><text:p>disabled</text:p>",
            Style("A", "On", "+02", true), common);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { Check(path, 2); Assert.Equal(new[] { true, true, true, true, false }, DocumentHyphenation.Read(path).Paragraphs); });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DifferingPoliciesRequireLossAndNeverPickAnOrderDependentGlobalLimit(bool reverse)
    {
        var body = new[] { "<text:p text:style-name=\"P\">first</text:p>", "<text:p text:style-name=\"Q\">second</text:p>" };
        if (reverse) { Array.Reverse(body); }
        var styles = Style("P", null, "1", true) + Style("Q", null, "2", true);
        using var strict = Package(string.Concat(body), styles, "");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(strict))).Failure);
        using var lossy = Package(string.Concat(body), styles, ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            Check(path, 0); Assert.Equal(new[] { true, true }, DocumentHyphenation.Read(path).Paragraphs);
            using var zip = ZipFile.OpenRead(path); Assert.Empty(Read(zip, "word/settings.xml").Descendants(W + "consecutiveHyphenLimit"));
            Assert.Equal(reverse ? new[] { "second", "first" } : new[] { "first", "second" }, Read(zip, "word/document.xml").Descendants(W + "p").Select(Text));
        });
        Assert.Single(sink.Diagnostics); Assert.Contains("Different paragraph hyphenation ladder counts", sink.Diagnostics[0].Message);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AnEnabledParagraphWithNoDeclaredLimitDoesNotAcquireItsNeighborsConstraint(bool reverse)
    {
        var paragraphs = new[] { "<text:p text:style-name=\"P\">limited</text:p>", "<text:p text:style-name=\"Q\">unlimited</text:p>" };
        if (reverse) { Array.Reverse(paragraphs); }
        using var input = Package(string.Concat(paragraphs),
            Style("P", null, "2", true) + Style("Q", null, null, true), "");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input))).Failure);
    }

    [Fact]
    public async Task AnExplicitNoLimitResetOverridesItsUnusedFiniteParent()
    {
        using var input = Package("<text:p text:style-name=\"Reset\">unlimited</text:p>", "",
            "<office:styles>" + Style("Parent", null, "2", true) + Style("Reset", "Parent", "no-limit", null) + "</office:styles>");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { Check(path, 0); Assert.True(Assert.Single(DocumentHyphenation.Read(path).Paragraphs)); });
    }

    [Theory]
    [InlineData("header")] [InlineData("note")] [InlineData("comment")]
    public async Task SecondaryStoriesParticipateBeforeTheSettingsPartIsWritten(string story)
    {
        var styles = "<office:styles>" + Style("Main", null, "1", true) + Style("Other", null, "2", true) + "</office:styles>";
        var inner = "<text:p text:style-name=\"Other\">other story</text:p>";
        var body = "<text:p text:style-name=\"" + (story == "header" ? "A" : "Main") + "\">main";
        if (story == "note") { body += TextDocumentNoteTests.Note("footnote", "1", inner, ""); }
        if (story == "comment") { body += "<office:annotation>" + inner + "</office:annotation>"; }
        body += "</text:p>";
        var automatic = story == "header" ? "<style:style style:name=\"A\" style:family=\"paragraph\" style:parent-style-name=\"Main\" style:master-page-name=\"A\"/>" : "";
        if (story == "header") { styles += TextDocumentHeaderFooterTests.Styles("<style:header>" + inner + "</style:header>", "", ""); }
        using var input = Package(body, automatic, styles);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input))).Failure);
    }

    [Fact]
    public async Task InactiveDeclaredDefaultsKeepTheirNativeLimitWithoutEnablingHyphenation()
    {
        using var input = Package("<text:p>disabled</text:p>", "", "<office:styles><style:default-style style:family=\"paragraph\"><style:paragraph-properties fo:hyphenation-ladder-count=\"2\"/><style:text-properties fo:hyphenate=\"false\"/></style:default-style></office:styles>");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { Check(path, 2); Assert.False(DocumentHyphenation.Read(path).Automatic); });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RequiredNativeCellParagraphsDoNotSelectUnusedDefaultPolicies(bool sourceParagraph)
    {
        const string common = "<office:styles><style:default-style style:family=\"paragraph\"><style:paragraph-properties fo:hyphenation-ladder-count=\"1\"/><style:text-properties fo:hyphenate=\"false\"/></style:default-style></office:styles>";
        using var input = Package("<table:table><table:table-column/><table:table-row><table:table-cell>" + (sourceParagraph ? "<text:p/>" : "")
            + "</table:table-cell></table:table-row></table:table><text:p text:style-name=\"P\">CAPS</text:p>", Style("P", null, "2", true), common);
        if (sourceParagraph) { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input))).Failure); }
        else { await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { Check(path, 2); Assert.Equal(new[] { false, true }, DocumentHyphenation.Read(path).Paragraphs); }); }
    }

    private static string Style(string name, string? parent, string? count, bool? enabled)
        => "<style:style style:name=\"" + name + "\" style:family=\"paragraph\"" + (parent is null ? "" : " style:parent-style-name=\"" + parent + "\"") + ">"
            + (count is null ? "" : "<style:paragraph-properties fo:hyphenation-ladder-count=\"" + count + "\"/>")
            + (enabled is null ? "" : "<style:text-properties fo:hyphenate=\"" + (enabled.Value ? "true" : "false") + "\"/>") + "</style:style>";

    internal static void Check(string path, int expected) => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { consecutiveHyphenLimit = expected })));
    private static async Task<byte[]> Convert(MemoryStream input, UnsupportedContentHandling policy)
        => await Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink());
    private static async Task<byte[]> Convert(MemoryStream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }
}

using System.IO.Compression;
using System.Text.Json;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class HyphenationZoneTests
{
    private const string Loext = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";

    [Theory]
    [InlineData("no-limit", 0)] [InlineData("1", 1)] [InlineData("720", 720)]
    [InlineData("+001440", 1440)] [InlineData(" \t1440\r\n", 1440)] [InlineData("31680", 31680)]
    public async Task AuthoredTwipsKeepTheirExactNativeValue(string value, int expected)
    {
        using var input = Package("<text:p text:style-name=\"P\">HYPHENATION</text:p>", Style("P", null, value, true, "2", "true"), "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { Check(path, expected, true, 2); Assert.True(Assert.Single(DocumentHyphenation.Read(path).Paragraphs)); });
    }

    [Theory]
    [InlineData("")] [InlineData("0")] [InlineData("-1")] [InlineData("1.0")]
    [InlineData("1pt")] [InlineData("NO-LIMIT")] [InlineData(" 1 ")]
    public async Task MalformedKnownValuesFailInUnusedStylesUnderBothPolicies(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:p>KEEP</text:p>", Style("Unused", null, value, true, null, null), "");
            Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new()))).Failure);
        }
    }

    [Theory]
    [InlineData("31681")] [InlineData("65535")] [InlineData("999999999999999999999999999999999999")]
    public async Task ValuesBeyondTheWordZoneBoundNeverClampOrBecomeLossySuccess(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:p>KEEP</text:p>", Style("Unused", null, value, true, null, null), "");
            Assert.Equal(ConversionFailure.UnsupportedInput, (await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new()))).Failure);
        }
    }

    [Fact]
    public async Task EnabledUnspecifiedParagraphsRetainZeroInsteadOfThePackageDefault()
    {
        using var input = Package("<text:p text:style-name=\"P\">ENABLED</text:p>", Style("P", null, null, true, "2", "true"), "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => Check(path, 0, true, 2));
    }

    [Fact]
    public async Task AnUnusedEnabledStyleDoesNotSelectItsZone()
    {
        using var input = Package("<text:p>DISABLED</text:p>", Style("Unused", null, "720", true, null, null), "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { Check(path, 360, false, 0); Assert.False(Assert.Single(DocumentHyphenation.Read(path).Paragraphs)); });
    }

    [Fact]
    public async Task AnExplicitNoLimitResetOverridesItsUnusedFiniteParent()
    {
        using var input = Package("<text:p text:style-name=\"Reset\">RESET</text:p>", "", "<office:styles>" + Style("Parent", null, "720", true, "2", "true")
            + Style("Reset", "Parent", "no-limit", null, null, null) + "</office:styles>");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => Check(path, 0, true, 2));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task TextAndParagraphPropertyGroupsComposeIndependentlyOfOrder(bool textFirst)
    {
        const string paragraph = "<style:paragraph-properties fo:hyphenation-ladder-count=\"2\"/>";
        var text = "<style:text-properties xmlns:l=\"" + Loext + "\" l:hyphenation-zone=\"720\" l:hyphenation-no-caps=\"false\" fo:hyphenate=\"true\"/>";
        using var input = Package("<text:p text:style-name=\"P\">WORDS</text:p>", "<style:style style:name=\"P\" style:family=\"paragraph\">" + (textFirst ? text + paragraph : paragraph + text) + "</style:style>", "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { Check(path, 720, false, 2); Assert.True(DocumentHyphenation.Read(path).Automatic); });
    }

    [Fact]
    public async Task AutomaticStylesAndRepeatedCellsKeepTheInheritedZone()
    {
        var common = "<office:styles>" + Style("Parent", null, "720", true, "2", "true") + "</office:styles>";
        using var input = Package("<table:table><table:table-column/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell><text:p text:style-name=\"A\">REPEATED</text:p></table:table-cell></table:table-row></table:table><text:p text:style-name=\"A\">END</text:p>", Style("A", "Parent", null, null, null, null), common);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { Check(path, 720, true, 2); Assert.Equal(new[] { true, true, true }, DocumentHyphenation.Read(path).Paragraphs); });
    }

    [Theory]
    [InlineData("header")] [InlineData("note")] [InlineData("comment")]
    public async Task SecondaryStoriesParticipateInTheIndependentZonePolicy(string story)
    {
        var common = "<office:styles>" + Style("Main", null, "720", true, "2", "true") + Style("Other", null, "1440", true, "2", "true") + "</office:styles>";
        const string inner = "<text:p text:style-name=\"Other\">OTHER</text:p>";
        var body = "<text:p text:style-name=\"" + (story == "header" ? "A" : "Main") + "\">MAIN";
        if (story == "note") { body += TextDocumentNoteTests.Note("footnote", "1", inner, ""); }
        if (story == "comment") { body += "<office:annotation>" + inner + "</office:annotation>"; }
        body += "</text:p>";
        var automatic = story == "header" ? "<style:style style:name=\"A\" style:family=\"paragraph\" style:parent-style-name=\"Main\" style:master-page-name=\"A\"/>" : "";
        if (story == "header") { common += TextDocumentHeaderFooterTests.Styles("<style:header>" + inner + "</style:header>", "", ""); }
        using var strict = Package(body, automatic, common);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(strict))).Failure);
        using var lossy = Package(body, automatic, common); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path => Check(path, 360, true, 2)); Assert.Single(sink.Diagnostics);
    }

    [Theory]
    [InlineData("text")] [InlineData("table-cell")] [InlineData("label")]
    public async Task NonParagraphZonesKeepTheirExplicitLossBoundary(string family)
    {
        var properties = "<style:text-properties xmlns:l=\"" + Loext + "\" l:hyphenation-zone=\"720\"/>";
        var style = family == "label" ? "<text:list-style style:name=\"L\"><text:list-level-style-bullet text:level=\"1\" text:bullet-char=\"*\">" + properties + "</text:list-level-style-bullet></text:list-style>"
            : "<style:style style:name=\"C\" style:family=\"" + family + "\">" + properties + "</style:style>";
        using var strict = Package("<text:p>KEEP</text:p>", style, ""); Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(strict))).Failure);
        using var lossy = Package("<text:p>KEEP</text:p>", style, ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path => Check(path, 360, false, 0)); Assert.Single(sink.Diagnostics);
    }

    [Theory]
    [InlineData("zone", false)] [InlineData("zone", true)] [InlineData("caps", false)] [InlineData("caps", true)]
    [InlineData("ladder", false)] [InlineData("ladder", true)] [InlineData("all", false)] [InlineData("all", true)]
    public async Task ConflictsOmitOnlyAffectedPoliciesInEitherSourceOrder(string conflict, bool reverse)
    {
        var paragraphs = new[] { "<text:p text:style-name=\"P\">FIRST</text:p>", "<text:p text:style-name=\"Q\">SECOND</text:p>" };
        if (reverse) { Array.Reverse(paragraphs); }
        var capsConflict = conflict is "caps" or "all"; var ladderConflict = conflict is "ladder" or "all";
        var styles = Style("P", null, "720", true, "2", "true") + Style("Q", null, "1440", true, ladderConflict ? "3" : "2", capsConflict ? "false" : "true");
        using var strict = Package(string.Concat(paragraphs), styles, "");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(strict))).Failure);
        using var lossy = Package(string.Concat(paragraphs), styles, ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            Check(path, 360, !capsConflict, ladderConflict ? 0 : 2); Assert.Equal(new[] { true, true }, DocumentHyphenation.Read(path).Paragraphs);
            using var zip = ZipFile.OpenRead(path); Assert.Empty(Read(zip, "word/settings.xml").Descendants(W + "hyphenationZone"));
            Assert.Equal(reverse ? new[] { "SECOND", "FIRST" } : new[] { "FIRST", "SECOND" }, Read(zip, "word/document.xml").Descendants(W + "p").Select(Text));
        });
        Assert.Equal(1 + (capsConflict ? 1 : 0) + (ladderConflict ? 1 : 0), sink.Diagnostics.Count);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MissingEnabledNeighborZonesDoNotAcquireADeclaredConstraint(bool reverse)
    {
        var body = new[] { "<text:p text:style-name=\"P\">FINITE</text:p>", "<text:p text:style-name=\"Q\">UNLIMITED</text:p>" };
        if (reverse) { Array.Reverse(body); }
        using var input = Package(string.Concat(body), Style("P", null, "720", true, null, null) + Style("Q", null, null, true, null, null), "");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input))).Failure);
    }

    [Theory]
    [InlineData("72pt", true)] [InlineData("1in", true)] [InlineData("25.4mm", true)] [InlineData("2.54cm", true)]
    [InlineData("6pc", true)] [InlineData("6pi", true)] [InlineData("71.99999999999999999999999999999999999pt", false)]
    public async Task NativeMeasurementsUseExactIndependentUnitsWithoutDecimalRounding(string value, bool equivalent)
    {
        using var input = Package("<text:p text:style-name=\"P\">TEXT</text:p>", Style("P", null, "1440", true, "2", "true"), "");
        using var stream = new MemoryStream(); stream.Write(await ConvertBytes(input));
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            const string part = "word/settings.xml"; var xml = Read(zip, part); xml.Descendants(W + "hyphenationZone").Single().SetAttributeValue(W + "val", value);
            zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output);
        }
        await DocumentOutputAssertions.Inspect(stream.ToArray(), path => Assert.Equal(equivalent, DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { hyphenationZone = 1440 })).Count == 0));
    }

    internal static void Check(string path, int zone, bool caps, int count)
        => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { hyphenationZone = zone, doNotHyphenateCaps = caps, consecutiveHyphenLimit = count })));
    private static string Style(string name, string? parent, string? zone, bool? enabled, string? count, string? caps)
        => "<style:style style:name=\"" + name + "\" style:family=\"paragraph\"" + (parent is null ? "" : " style:parent-style-name=\"" + parent + "\"") + ">"
            + (count is null ? "" : "<style:paragraph-properties fo:hyphenation-ladder-count=\"" + count + "\"/>")
            + "<style:text-properties xmlns:l=\"" + Loext + "\"" + (zone is null ? "" : " l:hyphenation-zone=\"" + zone + "\"")
            + (caps is null ? "" : " l:hyphenation-no-caps=\"" + caps + "\"") + (enabled is null ? "" : " fo:hyphenate=\"" + (enabled.Value ? "true" : "false") + "\"") + "/></style:style>";
    private static async Task<byte[]> Convert(MemoryStream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }
}

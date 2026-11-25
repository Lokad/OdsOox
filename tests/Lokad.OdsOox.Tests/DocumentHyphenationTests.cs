using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentHyphenationTests
{
    private const string DefaultLimits = """
        fo:hyphenation-remain-char-count="+002" fo:hyphenation-push-char-count="2"
        loext:hyphenation-no-last-word="0" loext:hyphenation-word-char-count="5"
        loext:hyphenation-compound-remain-char-count="2" loext:hyphenation-compound-push-char-count="2"
        """;
    private const string UrlParagraph = """
        <text:p text:style-name="Url">Read <text:a xlink:type="simple" xlink:href="https://example.com/">https://example.com/internationalization</text:a>.</text:p>
        """;

    [Fact]
    public async Task InheritedEnablingAndExplicitResetsLeaveUnselectedParagraphsDisabled()
    {
        using var input = Package("<text:p>default</text:p><text:p text:style-name=\"On\">enabled</text:p><text:p text:style-name=\"Child\">inherited</text:p><text:p text:style-name=\"Off\">reset</text:p><text:p text:style-name=\"Auto\">automatic reset</text:p>",
            Style("Auto", "On", "false"), "<office:styles>" + Style("On", null, "true") + Style("Child", "On", null) + Style("Off", "On", "false") + "</office:styles>");
        await Inspect(input, path =>
        { var found = DocumentHyphenation.Read(path); Assert.Empty(found.Errors); Assert.True(found.Automatic); Assert.Equal(new[] { false, true, true, false, false }, found.Paragraphs); });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ParagraphDefaultsApplyAcrossUnstyledAndStyledParagraphs(bool enabled)
    {
        using var input = Package("<text:p>plain</text:p><text:p text:style-name=\"P\">styled</text:p>", Style("P", null, null),
            "<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties fo:hyphenate=\"" + (enabled ? "true" : "false") + "\"/></style:default-style></office:styles>");
        await Inspect(input, path => { var found = DocumentHyphenation.Read(path); Assert.Empty(found.Errors); Assert.Equal(enabled, found.Automatic); Assert.Equal(new[] { enabled, enabled }, found.Paragraphs); });
    }

    [Fact]
    public async Task AnUnusedEnabledStyleDoesNotEnableTheDefaultParagraph()
    {
        using var input = Package("<text:p>keep disabled</text:p>", Style("Unused", null, "true"), "");
        await Inspect(input, path => { var found = DocumentHyphenation.Read(path); Assert.Empty(found.Errors); Assert.True(found.Automatic); Assert.False(Assert.Single(found.Paragraphs)); });
    }

    [Theory]
    [InlineData("false", "false")]
    [InlineData("true", null)]
    public async Task UrlHyphenationIsInactiveWithoutAutomaticHyphenation(string flag, string? hyphenate)
    {
        var style = Style("Url", null, hyphenate);
        using var baseline = Package(UrlParagraph, style, "");
        using var input = Package(UrlParagraph, style, "");
        AddUrlHyphenationSetting(input, flag);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(input));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task UrlHyphenationWithAutomaticHyphenationRequiresLossPermission(string flag)
    {
        var style = Style("Url", "Editable", null);
        var named = "<office:styles>" + Style("Editable", null, "true") + "</office:styles>";
        using var input = Package(UrlParagraph, style, named);
        AddUrlHyphenationSetting(input, flag);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("HyphenateURLs", error.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var baseline = Package(UrlParagraph, style, named);
        Assert.Equal(await ConvertBytes(baseline), await Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task TextAndParagraphPropertyOrderComposeWithTabsAndSpacing(bool textFirst)
    {
        const string text = "<style:text-properties fo:hyphenate=\"true\"/>";
        const string paragraph = "<style:paragraph-properties fo:margin-top=\"2pt\"><style:tab-stops><style:tab-stop style:position=\"1in\"/></style:tab-stops></style:paragraph-properties>";
        using var input = Package("<text:p text:style-name=\"P\">text<text:tab/>end</text:p>", "<style:style style:name=\"P\" style:family=\"paragraph\">" + (textFirst ? text + paragraph : paragraph + text) + "</style:style>", "");
        await Inspect(input, path => Assert.True(Assert.Single(DocumentHyphenation.Read(path).Paragraphs)));
    }

    [Theory]
    [InlineData("true", " \ttrue\r\n")]
    [InlineData("false", " \tfalse\r\n")]
    public async Task XmlTokenWhitespaceDoesNotChangeTheNativePackage(string first, string second)
    {
        using var a = Package("<text:p text:style-name=\"P\">word</text:p>", Style("P", null, first), "");
        using var b = Package("<text:p text:style-name=\"P\">word</text:p>", Style("P", null, second), "");
        Assert.Equal(await ConvertBytes(a), await ConvertBytes(b));
    }

    [Theory]
    [InlineData("")] [InlineData("yes")] [InlineData("TRUE")] [InlineData("inherit")] [InlineData(" true ")]
    public async Task MalformedKnownPoliciesFailUnderBothLossModes(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:p text:style-name=\"P\">word</text:p>", Style("P", null, value), "");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Fact]
    public async Task CharacterStyleHyphenationRequiresLossPermissionWithoutChangingItsText()
    {
        var styles = "<style:style style:name=\"C\" style:family=\"text\"><style:text-properties fo:hyphenate=\"false\"/></style:style>";
        using var strict = Package("<text:p>before<text:span text:style-name=\"C\">word</text:span>after</text:p>", styles, "");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(strict))).Failure);
        using var lossy = Package("<text:p>before<text:span text:style-name=\"C\">word</text:span>after</text:p>", styles, ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        { using var zip = ZipFile.OpenRead(path); Assert.Equal("beforewordafter", Text(Read(zip, "word/document.xml").Descendants(W + "p").Single())); });
        Assert.Single(sink.Diagnostics);
    }

    [Fact]
    public async Task HeadersNotesAndCommentsShareTheParagraphMaskWithoutEnablingMainText()
    {
        const string paragraphs = "<text:p text:style-name=\"On\">enabled</text:p><text:p text:style-name=\"Off\">reset</text:p>";
        var named = "<office:styles>" + Style("On", null, "true") + Style("Off", "On", "false") + "</office:styles>"
            + TextDocumentHeaderFooterTests.Styles("<style:header>" + paragraphs + "</style:header><style:header-left><text:p>even</text:p></style:header-left>", "", "");
        using var input = Package("<text:p text:style-name=\"A\">main" + TextDocumentNoteTests.Note("footnote", "1", paragraphs, "")
            + "<office:annotation>" + paragraphs + "</office:annotation></text:p>", TextDocumentHeaderFooterTests.BodyStyles, named);
        await Inspect(input, path =>
        {
            Assert.False(Assert.Single(DocumentHyphenation.Read(path).Paragraphs));
            Assert.Equal(new[] { true, false, false, false }, DocumentHyphenation.Read(path, "word/header1.xml").Paragraphs);
            Assert.Equal(new[] { false, false, true, false }, DocumentHyphenation.Read(path, "word/footnotes.xml").Paragraphs);
            Assert.Equal(new[] { true, false }, DocumentHyphenation.Read(path, "word/comments.xml").Paragraphs);
        });
    }

    [Fact]
    public async Task RepeatedCellsKeepTheirPolicyAndDoNotLeakItToFollowingParagraphs()
    {
        using var input = Package("<table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-columns-repeated=\"2\"><text:p text:style-name=\"On\">repeated</text:p></table:table-cell></table:table-row></table:table><text:p>tail</text:p>", Style("On", null, "true"), "");
        await Inspect(input, path => Assert.Equal(new[] { true, true, true, true, false }, DocumentHyphenation.Read(path).Paragraphs));
    }

    [Fact]
    public async Task UnmappedCharacterLimitsRequireLossPermissionWhileKeepingTheSupportedFlagAndText()
    {
        const string style = "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties fo:hyphenate=\"true\" fo:hyphenation-remain-char-count=\"3\"/></style:style>";
        using var strict = Package("<text:p text:style-name=\"P\">internationalization</text:p>", style, "");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(strict))).Failure);
        using var lossy = Package("<text:p text:style-name=\"P\">internationalization</text:p>", style, ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            Assert.True(Assert.Single(DocumentHyphenation.Read(path).Paragraphs));
            using var zip = ZipFile.OpenRead(path); Assert.Equal("internationalization", Text(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
        });
        Assert.Single(sink.Diagnostics);
    }

    [Fact]
    public async Task DisabledDefaultLimitsMatchOmissionAcrossParagraphs()
    {
        const string body = "<text:p>internationalization</text:p><text:p text:style-name=\"P\">configuration</text:p>";
        using var input = Package(body, Style("P", null, null), DefaultStyle(DefaultLimits));
        using var omitted = Package(body, Style("P", null, null), DefaultStyle(""));
        Assert.Equal(await ConvertBytes(omitted), await ConvertBytes(input));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStyleThatEnablesHyphenationKeepsTheDefaultLimitDiagnostics(bool graphic)
    {
        var style = graphic
            ? "<style:style style:name=\"P\" style:family=\"graphic\"><style:text-properties fo:hyphenate=\"true\"/></style:style>"
            : Style("P", null, "true");
        const string body = "<text:p>internationalization</text:p>";
        using var input = Package(body, style, DefaultStyle(DefaultLimits));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("hyphenation-remain-char-count", error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        using var omitted = Package(body, style, DefaultStyle(""));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await ConvertBytes(omitted), await Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(6, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, warning => Assert.Equal("styles.xml", warning.Part));
    }

    [Fact]
    public async Task ACustomLimitOnTheDisabledDefaultRemainsDiagnosed()
    {
        using var input = Package("<text:p>internationalization</text:p>", "", DefaultStyle("fo:hyphenation-remain-char-count=\"3\""));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("hyphenation-remain-char-count", error.Diagnostic.Message, StringComparison.Ordinal);
    }

    private static string DefaultStyle(string limits) =>
        "<office:styles xmlns:loext=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\">"
        + "<style:default-style style:family=\"paragraph\"><style:text-properties fo:hyphenate=\"false\" "
        + limits + "/></style:default-style></office:styles>";

    [Fact]
    public async Task HyphenationStylesAndSettingsRefundRefusalAndCancellation()
    { var fixture = await FeatureFixtureSource.CreateAsync("hyphenation.odt.xml"); await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024); }

    private static void AddUrlHyphenationSetting(MemoryStream input, string flag)
        => DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", DocumentSettingsTests.Item("HyphenateURLs", "boolean", flag)));

    private static string Style(string name, string? parent, string? hyphenate)
        => "<style:style style:name=\"" + name + "\" style:family=\"paragraph\"" + (parent is null ? "" : " style:parent-style-name=\"" + parent + "\"") + ">"
            + (hyphenate is null ? "" : "<style:text-properties fo:hyphenate=\"" + hyphenate + "\"/>") + "</style:style>";
    private static async Task Inspect(MemoryStream input, Action<string> inspect) => await DocumentOutputAssertions.Inspect(await ConvertBytes(input), inspect);
    private static async Task<byte[]> Convert(MemoryStream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }
}

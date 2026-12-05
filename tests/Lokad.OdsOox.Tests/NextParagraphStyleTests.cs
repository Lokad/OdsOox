using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class NextParagraphStyleFixture() : SemanticFeatureFixture("next-paragraph-style.odt.xml", "features/next-paragraph-style-expectations.json", ["next-paragraph-style"]) { }

public sealed class NextParagraphStyleTests(NextParagraphStyleFixture fixture) : IClassFixture<NextParagraphStyleFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public async Task ForwardCyclicSelfAndDefaultLinksRetainTheirLiveParagraphBindings()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "next-paragraph-style"))); }

    [Theory]
    [InlineData("footnote", "FootnoteText", "Follow")]
    [InlineData("endnote", "EndnoteText", "Follow")]
    [InlineData("footnote", "FootnoteText", "Create")]
    public async Task NoteInsertionRoleKeepsItsDistinctNamedContinuation(string kind, string roleId, string next)
    {
        var named = $"""
            <style:style style:name="Create" style:family="paragraph" style:next-style-name="{next}">
                <style:text-properties fo:font-size="20pt"/>
            </style:style>
            <style:style style:name="Follow" style:family="paragraph">
                <style:text-properties fo:font-size="12pt"/>
            </style:style>
            <text:notes-configuration text:note-class="{kind}" text:default-style-name="Create"/>
            """;
        using var input = Package(named, "", "<text:p>future note</text:p>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, _ => { });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
        string? Id(XElement item) => (string?)item.Attribute(W + "styleId");
        XElement NamedStyle(string name) =>
            Assert.Single(styles.Descendants(W + "style"), item => (string?)item.Element(W + "name")?.Attribute(W + "val") == name);
        var parent = NamedStyle("Create");
        var continuation = NamedStyle("Follow");
        var role = Assert.Single(styles.Descendants(W + "style"), item => Id(item) == roleId);
        Assert.Equal(Id(parent), (string?)role.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(next == "Follow" ? Id(continuation) : null, (string?)role.Element(W + "next")?.Attribute(W + "val"));
        Assert.Equal(next == "Follow" ? Id(continuation) : Id(parent), (string?)parent.Element(W + "next")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("footnote", "FootnoteText", false)]
    [InlineData("endnote", "EndnoteText", false)]
    [InlineData("footnote", "FootnoteText", true)]
    public async Task NoteInsertionKeepsNamedMinimumSeparateFromContinuationMargin(string kind, string roleId, bool masked)
    {
        var local = masked ? """style:line-height-at-least="21pt" """ : "";
        var named = $"""
            <style:style style:name="Create" style:next-style-name="Follow" style:family="paragraph"/>
            <style:style style:name="Pitch" style:family="paragraph">
                <style:paragraph-properties style:line-height-at-least="18pt"/>
            </style:style>
            <style:style style:name="Follow" style:parent-style-name="Pitch" style:family="paragraph">
                <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="0pt" style:contextual-spacing="false" {local}/>
            </style:style>
            <text:notes-configuration text:note-class="{kind}" text:default-style-name="Create"/>
            """;
        using var input = Package(named, "", "<text:p>future note</text:p>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, _ => { });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
        var pitch = Style(styles, "Pitch");
        var follow = Style(styles, "Follow");
        var role = Assert.Single(styles.Descendants(W + "style"), item => (string?)item.Attribute(W + "styleId") == roleId);
        Assert.Equal((string?)pitch.Attribute(W + "styleId"), (string?)follow.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal((string?)follow.Attribute(W + "styleId"), (string?)role.Element(W + "next")?.Attribute(W + "val"));
        var ownerSpacing = pitch.Element(W + "pPr")?.Element(W + "spacing");
        Assert.Equal("360", (string?)ownerSpacing?.Attribute(W + "line"));
        Assert.Equal("atLeast", (string?)ownerSpacing?.Attribute(W + "lineRule"));
        var spacing = follow.Element(W + "pPr")?.Element(W + "spacing");
        Assert.Equal("160", (string?)spacing?.Attribute(W + "before"));
        Assert.Equal("0", (string?)spacing?.Attribute(W + "after"));
        Assert.Equal(masked ? "420" : null, (string?)spacing?.Attribute(W + "line"));
        Assert.Equal(masked ? "atLeast" : null, (string?)spacing?.Attribute(W + "lineRule"));
    }

    [Theory]
    [InlineData("footnote", "FootnoteText", false, false)]
    [InlineData("endnote", "EndnoteText", false, false)]
    [InlineData("footnote", "FootnoteText", true, false)]
    [InlineData("endnote", "EndnoteText", false, true)]
    public Task NoteInsertionRetainsNamedTabAndIndentOwnersInAnUnusedContinuation(
        string kind, string roleId, bool masked, bool roleCollision)
        => VerifyFutureNoteTabOwners(kind, roleId, masked, roleCollision, paired: true, relative: false, emphasis: false, localMargins: false);

    [Theory]
    [InlineData("footnote", "FootnoteText", false)]
    [InlineData("endnote", "EndnoteText", false)]
    [InlineData("footnote", "FootnoteText", true)]
    public Task NoteInsertionKeepsASingleAbsoluteStopAndNamedIndents(string kind, string roleId, bool relative)
        => VerifyFutureNoteTabOwners(kind, roleId, masked: false, roleCollision: false, paired: false, relative: relative, emphasis: false, localMargins: false);

    [Theory]
    [InlineData("footnote", "FootnoteText", false)]
    [InlineData("endnote", "EndnoteText", false)]
    [InlineData("footnote", "FootnoteText", true)]
    public Task NoteInsertionKeepsNamedTabsAndIndentsWithLocalEmphasis(string kind, string roleId, bool masked)
        => VerifyFutureNoteTabOwners(kind, roleId, masked, roleCollision: false, paired: true, relative: false, emphasis: true, localMargins: false);

    [Theory]
    [InlineData("footnote", "FootnoteText", false, false)]
    [InlineData("endnote", "EndnoteText", false, false)]
    [InlineData("footnote", "FootnoteText", true, false)]
    [InlineData("endnote", "EndnoteText", false, true)]
    public Task NoteInsertionKeepsASingleAbsoluteStopWithIndependentLocalMargins(
        string kind, string roleId, bool masked, bool paired)
        => VerifyFutureNoteTabOwners(kind, roleId, masked, roleCollision: false, paired: paired,
            relative: false, emphasis: false, localMargins: true);

    private static async Task VerifyFutureNoteTabOwners(
        string kind, string roleId, bool masked, bool roleCollision, bool paired, bool relative, bool emphasis, bool localMargins)
    {
        var localIndent = masked ? """fo:margin-right="13pt" """ : "";
        var marginPair = localMargins ? """fo:margin-top="8pt" fo:margin-bottom="0pt" style:contextual-spacing="false" """ : "";
        var local = masked || localMargins ? $"<style:paragraph-properties {localIndent}{marginPair}/>" : "";
        if (emphasis)
        { local += """<style:text-properties fo:font-weight="bold" fo:font-style="italic" fo:color="#5d1b42"/>"""; }
        var collision = roleCollision ? """<style:style style:name="Existing" style:display-name="Endnote Text" style:family="paragraph"/>""" : "";
        var secondStop = paired ? """<style:tab-stop style:position="330pt" style:type="center" style:leader-text="."/>""" : "";
        var origin = relative ? "true" : "false";
        var named = $"""
            <office:styles>
                <style:default-style style:family="paragraph">
                    <style:paragraph-properties text:relative-tab-stop-position="{origin}"/>
                </style:default-style>
                <style:style style:name="Standard" style:family="paragraph"/>
                <style:style style:name="Create" style:family="paragraph" style:next-style-name="Follow">
                    <style:text-properties fo:font-size="20pt"/>
                </style:style>
                <style:style style:name="Indents" style:family="paragraph" style:parent-style-name="Standard">
                    <style:paragraph-properties fo:margin-left="14.4pt" fo:margin-right="7.2pt" fo:text-indent="3.6pt"/>
                </style:style>
                <style:style style:name="Bridge" style:family="paragraph" style:parent-style-name="Indents"/>
                <style:style style:name="Tabs" style:family="paragraph" style:parent-style-name="Bridge">
                    <style:paragraph-properties><style:tab-stops>
                        <style:tab-stop style:position="144pt"/>
                        {secondStop}
                    </style:tab-stops></style:paragraph-properties>
                </style:style>
                <style:style style:name="Follow" style:family="paragraph" style:parent-style-name="Tabs">{local}</style:style>
                {collision}
                <text:notes-configuration text:note-class="{kind}" text:default-style-name="Create"/>
            </office:styles>
            <office:automatic-styles><style:page-layout style:name="Layout"/></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Page" style:page-layout-name="Layout"/></office:master-styles>
            """;
        using var input = TextDocumentConversionTests.Package("<text:p>future note</text:p>", "", named);
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
            var follows = Style(styles, "Follow");
            if (emphasis)
            {
                var run = follows.Element(W + "rPr");
                Assert.Equal("1", (string?)run?.Element(W + "b")?.Attribute(W + "val"));
                Assert.Equal("1", (string?)run?.Element(W + "i")?.Attribute(W + "val"));
                Assert.Equal("5D1B42", (string?)run?.Element(W + "color")?.Attribute(W + "val"));
            }
            var tabOwner = Style(styles, "Tabs");
            var bridge = Style(styles, "Bridge");
            var indentOwner = Style(styles, "Indents");
            var qualifies = !masked && !roleCollision && !relative && !(localMargins && paired);
            if (localMargins)
            {
                var properties = follows.Element(W + "pPr");
                Assert.Equal("160", (string?)properties?.Element(W + "spacing")?.Attribute(W + "before"));
                Assert.Equal("0", (string?)properties?.Element(W + "spacing")?.Attribute(W + "after"));
                Assert.Equal("0", (string?)properties?.Element(W + "contextualSpacing")?.Attribute(W + "val"));
            }
            Assert.Equal("288", (string?)Indent(indentOwner)?.Attribute(W + "left"));
            Assert.Equal("144", (string?)Indent(indentOwner)?.Attribute(W + "right"));
            Assert.Equal("72", (string?)Indent(indentOwner)?.Attribute(W + "firstLine"));
            var ownerPositions = tabOwner.Descendants(W + "tab").Select(t => (string?)t.Attribute(W + "pos")).ToArray();
            if (relative) { Assert.Single(ownerPositions); }
            else { Assert.Equal(paired ? ["2880", "6600"] : ["2880"], ownerPositions); }
            Assert.Equal(qualifies ? [] : ownerPositions, follows.Descendants(W + "tab").Select(t => (string?)t.Attribute(W + "pos")));
            Assert.All(new[] { follows, tabOwner, bridge }, style =>
                Assert.Equal(qualifies ? null : "288", (string?)Indent(style)?.Attribute(W + "left")));
            if (masked) { Assert.Equal("260", (string?)Indent(follows)?.Attribute(W + "right")); }

            if (roleCollision)
            {
                Assert.DoesNotContain(styles.Descendants(W + "style"), item => (string?)item.Attribute(W + "styleId") == roleId);
            }
            else
            {
                var role = Assert.Single(styles.Descendants(W + "style"), item => (string?)item.Attribute(W + "styleId") == roleId);
                Assert.Equal((string?)follows.Attribute(W + "styleId"), (string?)role.Element(W + "next")?.Attribute(W + "val"));
            }
        });

        static XElement? Indent(XElement style) => style.Element(W + "pPr")?.Element(W + "ind");
    }

    [Theory]
    [InlineData("footnote", "FootnoteText", true, false)]
    [InlineData("endnote", "EndnoteText", true, false)]
    [InlineData("footnote", "FootnoteText", false, false)]
    [InlineData("endnote", "EndnoteText", true, true)]
    public async Task NoteInsertionUsesTheNamedContextualContinuationWithLossPermission(
        string kind, string roleId, bool pairedMargins, bool changesStyleAgain)
    {
        var bottom = pairedMargins ? "fo:margin-bottom=\"18pt\"" : "";
        var next = changesStyleAgain ? "style:next-style-name=\"Create\"" : "";
        var named = $"""
            <style:style style:name="Create" style:family="paragraph" style:next-style-name="Follow">
                <style:text-properties fo:font-size="20pt"/>
            </style:style>
            <style:style style:name="Follow" style:family="paragraph" {next}>
                <style:paragraph-properties style:contextual-spacing="true" fo:margin-top="12pt" {bottom}/>
                <style:text-properties fo:font-size="12pt"/>
            </style:style>
            <text:notes-configuration text:note-class="{kind}" text:default-style-name="Create"/>
            """;
        var qualifies = pairedMargins && !changesStyleAgain;
        using var input = Package(named, "", "<text:p>future note</text:p>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var message = $"Writer can retain direct spacing from the second consecutive continuation paragraph of an already saved {kind} after a later edit to its named continuation style.";
        if (qualifies)
        {
            using var strict = new MemoryStream();
            var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(
                input, strict, budget, strictSink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            var refusal = Assert.Single(strictSink.Diagnostics);
            Assert.Equal(ConversionDiagnosticSeverity.Error, refusal.Severity);
            Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, refusal.Code);
            Assert.Equal("styles.xml", refusal.Part);
            Assert.Equal(message, refusal.Message);
            Assert.Equal(0, budget.Current);
            input.Position = 0;
        }

        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        if (qualifies)
        {
            var warning = Assert.Single(sink.Diagnostics);
            Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
            Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, warning.Code);
            Assert.Equal("styles.xml", warning.Part);
            Assert.Equal(message, warning.Message);
        }
        else { Assert.Empty(sink.Diagnostics); }

        var bytes = output.ToArray();
        await Inspect(bytes, _ => { });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
        string? Id(XElement item) => (string?)item.Attribute(W + "styleId");
        var role = Assert.Single(styles.Descendants(W + "style"), item => Id(item) == roleId);
        var continuation = Style(styles, "Follow");
        var companion = Style(styles, "Follow (contextual spacing)");
        Assert.Equal(Id(Style(styles, "Create")), (string?)role.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(qualifies ? Id(continuation) : null, (string?)role.Element(W + "next")?.Attribute(W + "val"));
        Assert.Equal(Id(companion), (string?)Style(styles, "Create").Element(W + "next")?.Attribute(W + "val"));
        Assert.Equal("1", (string?)continuation.Element(W + "pPr")?.Element(W + "contextualSpacing")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("footnote", "FootnoteText", 0, 0, false)]
    [InlineData("endnote", "EndnoteText", 0, 0, false)]
    [InlineData("footnote", "FootnoteText", 6, 0, false)]
    [InlineData("endnote", "EndnoteText", 0, 6, false)]
    [InlineData("footnote", "FootnoteText", 0, 0, true)]
    public async Task NoteInsertionUsesANamedContextualStepBeforeAnOrdinaryTerminalStyle(
        string kind, string roleId, int creationAfter, int terminalBefore, bool terminalContextual)
    {
        var named = $"""
            <style:style style:name="Create" style:family="paragraph" style:next-style-name="Follow">
                <style:paragraph-properties fo:margin-bottom="{creationAfter}pt"/>
                <style:text-properties fo:font-size="20pt"/>
            </style:style>
            <style:style style:name="Follow" style:family="paragraph" style:next-style-name="Tail">
                <style:paragraph-properties style:contextual-spacing="true" fo:margin-top="12pt" fo:margin-bottom="18pt"/>
                <style:text-properties fo:font-size="12pt"/>
            </style:style>
            <style:style style:name="Tail" style:family="paragraph">
                <style:paragraph-properties style:contextual-spacing="{(terminalContextual ? "true" : "false")}" fo:margin-top="{terminalBefore}pt" fo:margin-bottom="8pt"/>
                <style:text-properties fo:font-size="10pt"/>
            </style:style>
            <text:notes-configuration text:note-class="{kind}" text:default-style-name="Create"/>
            """;
        using var input = Package(named, "", "<text:p>future note</text:p>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var qualifies = creationAfter == 0 && terminalBefore == 0 && !terminalContextual;
        var message = $"Writer can retain direct spacing on the last paragraph of a saved {kind} and copy it to a new paragraph after a later edit to the named terminal style.";
        if (qualifies)
        {
            using var strict = new MemoryStream();
            var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(
                input, strict, budget, strictSink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            var refusal = Assert.Single(strictSink.Diagnostics);
            Assert.Equal(ConversionDiagnosticSeverity.Error, refusal.Severity);
            Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, refusal.Code);
            Assert.Equal("styles.xml", refusal.Part);
            Assert.Equal(message, refusal.Message);
            Assert.Equal(0, budget.Current);
            input.Position = 0;
        }

        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        if (qualifies)
        {
            var warning = Assert.Single(sink.Diagnostics);
            Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
            Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, warning.Code);
            Assert.Equal("styles.xml", warning.Part);
            Assert.Equal(message, warning.Message);
        }
        else { Assert.Empty(sink.Diagnostics); }

        var bytes = output.ToArray();
        await Inspect(bytes, _ => { });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
        string? Id(XElement item) => (string?)item.Attribute(W + "styleId");
        var role = Assert.Single(styles.Descendants(W + "style"), item => Id(item) == roleId);
        var continuation = Style(styles, "Follow");
        var contextual = Style(styles, "Follow (contextual spacing)");
        var terminal = Style(styles, terminalContextual ? "Tail (contextual spacing)" : "Tail");
        Assert.Equal(qualifies ? Id(continuation) : null, (string?)role.Element(W + "next")?.Attribute(W + "val"));
        Assert.Equal(Id(contextual), (string?)Style(styles, "Create").Element(W + "next")?.Attribute(W + "val"));
        Assert.Equal(Id(terminal), (string?)continuation.Element(W + "next")?.Attribute(W + "val"));
        Assert.Null(terminal.Element(W + "next"));
    }

    [Theory]
    [InlineData("missing", "")]
    [InlineData("", "")]
    [InlineData("B", "<style:style style:name=\"B\" style:family=\"text\"/>")]
    public async Task MissingOrWrongFamilyTargetsFailUnderBothPoliciesEvenWhenUnused(string next, string target)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<style:style style:name=\"A\" style:family=\"paragraph\" style:next-style-name=\"" + next + "\"/>" + target, "", "<text:p>keep</text:p>");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("styles.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task AutomaticShadowNamesCannotRetargetNamedEditingLinks()
    {
        using var input = Package("<style:style style:name=\"A\" style:family=\"paragraph\" style:next-style-name=\"B\"/><style:style style:name=\"B\" style:display-name=\"Named target\" style:family=\"paragraph\"/>",
            "<style:style style:name=\"B\" style:family=\"paragraph\"/>", "<text:p text:style-name=\"A\">keep</text:p>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, path => Assert.Empty(NextParagraphStyleExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { index = 0, style = "A", next = "Named target" } }))));
    }

    [Fact]
    public async Task AutomaticFormattingKeepsItsNamedParentsNextStyle()
    {
        using var input = Package("<style:style style:name=\"A\" style:family=\"paragraph\" style:next-style-name=\"B\"/><style:style style:name=\"B\" style:family=\"paragraph\"/>",
            "<style:style style:name=\"Automatic\" style:family=\"paragraph\" style:parent-style-name=\"A\"><style:paragraph-properties fo:margin-left=\"12pt\"/></style:style>", "<text:p text:style-name=\"Automatic\">keep</text:p>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(NextParagraphStyleExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { index = 0, style = "Automatic", next = "B" } }))));
    }

    [Fact]
    public async Task AnUnusedNextStyleStillGetsItsRequiredContextualSpacingIdentity()
    {
        using var input = Package("<style:style style:name=\"A\" style:family=\"paragraph\" style:next-style-name=\"B\"/><style:style style:name=\"B\" style:family=\"paragraph\"><style:paragraph-properties style:contextual-spacing=\"true\"/></style:style>",
            "", "<text:p text:style-name=\"A\">keep</text:p>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(NextParagraphStyleExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { index = 0, style = "A", next = "B (contextual spacing)" } }))));
    }

    [Fact]
    public async Task AnAutomaticOnlyTargetCannotReplaceTheMissingNamedStyle()
    {
        using var input = Package("<style:style style:name=\"A\" style:family=\"paragraph\" style:next-style-name=\"B\"/>",
            "<style:style style:name=\"B\" style:family=\"paragraph\"/>", "<text:p text:style-name=\"A\">keep</text:p>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("text", false)]
    [InlineData("paragraph", true)]
    public async Task UnsupportedLinkOwnersRequireAnExplicitLossDiagnostic(string family, bool automatic)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            var owner = "<style:style style:name=\"A\" style:family=\"" + family + "\" style:next-style-name=\"B\"/>";
            using var input = Package(automatic ? "" : owner, automatic ? owner : "", "<text:p>keep</text:p>");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict) { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            else
            {
                await conversion; Assert.Single(sink.Diagnostics); await Inspect(output.ToArray(), _ => { });
                using var zip = new ZipArchive(new MemoryStream(output.ToArray())); Assert.Empty(TextDocumentConversionTests.Read(zip, "word/styles.xml").Descendants(W + "next"));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task NamespaceAliasesDoNotChangeOutputBytes()
    {
        const string target = "<style:style style:name=\"B\" style:family=\"paragraph\"/>";
        using var plain = Package("<style:style style:name=\"A\" style:family=\"paragraph\" style:next-style-name=\"B\"/>" + target, "", "<text:p text:style-name=\"A\">keep</text:p>");
        using var alias = Package("<style:style xmlns:s=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" style:name=\"A\" style:family=\"paragraph\" s:next-style-name=\"B\"/>" + target, "", "<text:p text:style-name=\"A\">keep</text:p>");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(plain), await TextDocumentConversionTests.ConvertBytes(alias));
    }

    [Theory]
    [InlineData("omit")]
    [InlineData("self")]
    [InlineData("missing")]
    [InlineData("character")]
    public async Task SchemaValidEditingLinkLossFailsIntentDespiteUnchangedText(string mutation)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml"); var first = Style(styles, "First style (contextual spacing)");
                var link = first.Element(W + "next") ?? throw new InvalidDataException();
                if (mutation == "omit") { link.Remove(); }
                else if (mutation == "self") { link.SetAttributeValue(W + "val", (string?)first.Attribute(W + "styleId")); }
                else
                {
                    link.SetAttributeValue(W + "val", "Missing");
                    if (mutation == "character") { styles.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "character"), new XAttribute(W + "styleId", "Missing"), new XElement(W + "name", new XAttribute(W + "val", "Second style")))); }
                }
                Replace(zip, "word/styles.xml", styles);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Contains("The next paragraph style differs.", ContentExpectations.Check(path, expected, "next-paragraph-style"));
        });
    }

    [Fact]
    public async Task LiveMainAndStyleRelationshipsCannotBeHiddenByCanonicalDecoys()
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput()); output.Position = 0;
        NativeDocumentMutation.Redirect(output, "styles.xml", "active-styles.xml", "styles");
        NativeDocumentMutation.Redirect(output, "document.xml", "active-document.xml", "officeDocument");
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/next-paragraph-style-expectations.json");
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "next-paragraph-style")));
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var styles = TextDocumentConversionTests.Read(zip, "word/active-styles.xml"); Style(styles, "First style (contextual spacing)").Element(W + "next")?.Remove(); Replace(zip, "word/active-styles.xml", styles);
        }
        await Inspect(output.ToArray(), path => Assert.Contains("The next paragraph style differs.", ContentExpectations.Check(path, expected, "next-paragraph-style")));
    }

    [Fact]
    public async Task RebindingOnlyTheActiveMainParagraphFailsIntent()
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput()); output.Position = 0;
        NativeDocumentMutation.Redirect(output, "document.xml", "active-document.xml", "officeDocument");
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var document = TextDocumentConversionTests.Read(zip, "word/active-document.xml");
            var paragraphs = document.Descendants(W + "p").ToArray();
            paragraphs[0].Element(W + "pPr")?.Element(W + "pStyle")?.SetAttributeValue(W + "val", (string?)paragraphs[5].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
            Replace(zip, "word/active-document.xml", document);
        }
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/next-paragraph-style-expectations.json");
        await Inspect(output.ToArray(), path => Assert.Contains("The live paragraph style differs.", ContentExpectations.Check(path, expected, "next-paragraph-style")));
    }

    [Fact]
    public async Task ConsistentNativeStyleRenamingRetainsMeaning()
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                foreach (var part in new[] { "word/styles.xml", "word/document.xml" })
                {
                    var xml = TextDocumentConversionTests.Read(zip, part);
                    foreach (var node in xml.Descendants().Where(n => n.Name == W + "style" || n.Name == W + "pStyle" || n.Name == W + "next"))
                    {
                        var attribute = node.Attribute(W + (node.Name == W + "style" ? "styleId" : "val"));
                        if (attribute is not null) { attribute.Value = "Renamed" + attribute.Value; }
                    }
                    Replace(zip, part, xml);
                }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "next-paragraph-style"));
        });
    }

    [Fact]
    public async Task SameNamedDecoysCannotHideAChangedNextStyleIdentity()
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
                var decoy = new XElement(Style(styles, "Second style")); decoy.SetAttributeValue(W + "styleId", "Decoy"); decoy.Element(W + "next")?.Remove(); styles.Root?.Add(decoy);
                Style(styles, "First style (contextual spacing)").Element(W + "next")?.SetAttributeValue(W + "val", "Decoy"); Replace(zip, "word/styles.xml", styles);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Contains("The next paragraph style binding differs.", ContentExpectations.Check(path, expected, "next-paragraph-style"));
        });
    }

    [Fact]
    public async Task RefusalCancellationAndReplayReleaseTheWholeStyleGraph()
    { var source = await FeatureFixtureSource.CreateAsync("next-paragraph-style.odt.xml"); await ConversionAdmissionAssertions.SweepAsync(source.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024); }

    [Fact]
    public async Task PendingNativeStyleWritesRetainAdmissionUntilCancellationCompletes()
    {
        var source = await FeatureFixtureSource.CreateAsync("next-paragraph-style.odt.xml"); using var input = new MemoryStream(source.Input); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/styles.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(conversion, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30)); if (conversion.IsCompleted) { await conversion; }
        var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current);
        input.Position = 0; using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.CopyOutput(), replay.ToArray()); Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Package(string named, string automatic, string body)
        => TextDocumentConversionTests.Package(body, automatic, "<office:styles>" + named + "</office:styles>");
    private static XElement Style(XDocument styles, string name) => styles.Descendants(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == name);
    private static void Replace(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    private static async Task Inspect(byte[] bytes, Action<string> check)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); }
        finally { File.Delete(path); }
    }
}

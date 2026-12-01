using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentIndexTests
{
    internal static string Toc(string source, string body) => "<text:table-of-content text:name=\"Contents\"><text:table-of-content-source " + source
        + "/><text:index-body>" + body + "</text:index-body></text:table-of-content>";

    [Fact]
    public async Task HeadingTocPreservesNativeGenerationAndCompleteStaleMultiParagraphCache()
    {
        using var input = Package(Toc("text:outline-level=\"3\"", "<text:index-title text:name=\"Title\"><text:p>Saved title</text:p></text:index-title>"
            + "<text:p>  <text:a xlink:href=\"#Target\">First</text:a><text:tab/>17  </text:p><text:p>Second</text:p>")
            + "<text:h text:outline-level=\"1\"><text:bookmark-start text:name=\"Target\"/>Actual heading<text:bookmark-end text:name=\"Target\"/></text:h><text:p>After</text:p>", "", "");
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            var fields = DocumentFields.Read(path); Assert.Empty(fields.Errors); var field = Assert.Single(fields.Values);
            Assert.Equal("TOC \\o \"1-3\" \\u \\h", field.Instruction); Assert.False(field.Locked); Assert.False(field.Dirty);
            Assert.Equal("First\t17\nSecond", field.Result); Assert.Equal(1, field.Paragraph); Assert.Equal(2, field.EndParagraph); Assert.Equal(0, field.Offset); Assert.Equal(6, field.EndOffset);
            using var zip = ZipFile.OpenRead(path); var doc = Read(zip, "word/document.xml");
            Assert.Equal(new[] { "Saved title", "First\t17", "Second", "Actual heading", "After" }, doc.Descendants(W + "p").Select(Text));
            Assert.Single(doc.Descendants(W + "hyperlink")); Assert.Equal(3, doc.Descendants(W + "bookmarkStart").Count());
        });
    }

    [Theory]
    [InlineData("", "1-9")]
    [InlineData("text:outline-level=\" +003 \"", "1-3")]
    [InlineData("text:outline-level=\"10\"", "1-9")]
    [InlineData("text:outline-level=\"99999999999999999999999999999\"", "1-9")]
    public async Task OutlineBoundsUseTheNativeNineLevelHeadingDomain(string source, string range)
    {
        using var input = Package(Toc(source, "<text:p>saved</text:p>"), "", "");
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path => Assert.Equal("TOC \\o \"" + range + "\" \\u \\h", Assert.Single(DocumentFields.Read(path).Values).Instruction));
    }

    [Theory]
    [InlineData("text:relative-tab-stop-position=\"true\"", "")]
    [InlineData("text:relative-tab-stop-position=\" 1 \"", "")]
    [InlineData("", "<text:index-source-styles text:outline-level=\"10\"><text:index-source-style text:style-name=\"Inactive\"/></text:index-source-styles>")]
    [InlineData("text:use-index-source-styles=\"false\"", "<text:index-source-styles text:outline-level=\"1\"><text:index-source-style text:style-name=\"Inactive\"/></text:index-source-styles>")]
    public async Task DefaultTabPositionAndInactiveStyleSelectorsLeaveOutlineGenerationUnchanged(string attributes, string selectors)
    {
        const string body = "<text:p>saved</text:p>";
        using var baseline = Package(Toc("text:outline-level=\"2\"", body), "", "");
        var toc = Toc("text:outline-level=\"2\" " + attributes, body)
            .Replace("/><text:index-body>", ">" + selectors + "</text:table-of-content-source><text:index-body>", StringComparison.Ordinal);
        using var input = Package(toc, "", "");
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(input));
    }

    [Fact]
    public async Task AnEmptySavedBodyHasAnExplicitEmptyNativeField()
    {
        using var input = Package(Toc("", ""), "", "");
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            var dump = DocumentFields.Read(path); Assert.Empty(dump.Errors); Assert.Equal("", Assert.Single(dump.Values).Result);
        });
    }

    [Fact]
    public async Task NamedSelectionUsesLiveDisplayNamesAndKeepsTheSavedCache()
    {
        const string automatic = "<style:style style:name=\"Direct\" style:family=\"paragraph\" style:parent-style-name=\"Section\"/>";
        const string named = "<office:styles><style:style style:name=\"Section\" style:display-name=\"Section label\" style:family=\"paragraph\"/>"
            + "<style:style style:name=\"Detail\" style:family=\"paragraph\"/>"
            + "<style:style style:name=\"Child\" style:family=\"paragraph\" style:parent-style-name=\"Section\"/></office:styles>";
        using var input = Package(NamedToc(Selector("Section", "1") + Selector("Detail", " +002 "))
            + "<text:p text:style-name=\"Direct\">First entry</text:p><text:p text:style-name=\"Detail\">Second entry</text:p>"
            + "<text:p text:style-name=\"Child\">Separate named style</text:p><text:h text:outline-level=\"1\">Outline only</text:h>", automatic, named);
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            var field = Assert.Single(DocumentFields.Read(path).Values);
            Assert.Equal("TOC \\t \"Section label,1,Direct,1,Detail,2\" \\h", field.Instruction);
            Assert.Equal("saved entry", field.Result);
            Assert.False(field.Dirty);
            using var zip = ZipFile.OpenRead(path);
            var nativeNames = Read(zip, "word/styles.xml").Descendants(W + "style").ToDictionary(
                style => (string?)style.Attribute(W + "styleId") ?? "", style => (string?)style.Element(W + "name")?.Attribute(W + "val"));
            var document = Read(zip, "word/document.xml");
            Assert.Equal(new[] { "Direct", "Detail", "Child" }, document.Descendants(W + "pStyle")
                .Select(style => nativeNames[(string?)style.Attribute(W + "val") ?? ""]));
        });
    }

    [Fact]
    public async Task MixedTocUsesTheOutlineAndAddsOnlyTheRemainingNamedStyles()
    {
        const string selectors = "<text:index-source-styles text:outline-level=\"2\"><text:index-source-style text:style-name=\"HeadingEntry\"/>"
            + "<text:index-source-style text:style-name=\"Entry\"/></text:index-source-styles>";
        using var input = Package(MixedToc(selectors)
            + "<text:h text:style-name=\"HeadingEntry\" text:outline-level=\" +001 \">Actual heading</text:h>"
            + "<text:p text:style-name=\"Entry\">Named entry</text:p><text:h text:outline-level=\"3\">Excluded heading</text:h>", "", MixedStyles);
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            var field = Assert.Single(DocumentFields.Read(path).Values);
            Assert.Equal("TOC \\o \"1-2\" \\t \"Entry,2\" \\h", field.Instruction);
            Assert.Equal("saved entry", field.Result);
        });
    }

    [Theory]
    [InlineData("<text:h>Direct outline</text:h>")]
    [InlineData("<text:p text:style-name=\"HeadingEntry\">Body use of a heading style</text:p>")]
    public async Task AStyleAndParagraphOutlineDisagreementKeepsTheMixedCache(string paragraph)
    {
        using var input = Package(MixedToc(Selector("Entry", "2")) + paragraph, "", MixedStyles);
        await RejectNamedSelectionAndKeepCache(input, "same heading levels");
    }

    [Fact]
    public async Task NamedSelectionIncludesTheContextualVariant()
    {
        using var input = Package(NamedToc(Selector("Entry", "1")) + "<text:p text:style-name=\"Entry\">entry</text:p>", "",
            "<office:styles><style:style style:name=\"Entry\" style:family=\"paragraph\">"
            + "<style:paragraph-properties style:contextual-spacing=\"true\"/></style:style></office:styles>");
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
            Assert.Equal("TOC \\t \"Entry,1,Entry (contextual spacing),1\" \\h", Assert.Single(DocumentFields.Read(path).Values).Instruction));
    }

    [Fact]
    public async Task NativeStyleNamesThatDifferOnlyByCaseRemainDistinct()
    {
        using var input = Package(NamedToc(Selector("First", "1")), "", "<office:styles>"
            + "<style:style style:name=\"First\" style:family=\"paragraph\" style:display-name=\"Entry\"/>"
            + "<style:style style:name=\"Second\" style:family=\"paragraph\" style:display-name=\"entry\"/></office:styles>");
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
            Assert.Equal("TOC \\t \"Entry,1\" \\h", Assert.Single(DocumentFields.Read(path).Values).Instruction));
    }

    [Fact]
    public async Task ARepairedDisplayNameKeepsItsLiveNamedSelection()
    {
        using var input = Package(NamedToc(Selector("Entry", "1")) + "<text:p text:style-name=\"Entry\">entry</text:p>", "",
            "<office:styles><style:style style:name=\"Entry\" style:family=\"paragraph\" style:display-name=\"Entry, label\"/></office:styles>");
        var sink = new DiagnosticSink();
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics);
        await TextDocumentHeadingTests.Inspect(output.ToArray(), path =>
        {
            var field = Assert.Single(DocumentFields.Read(path).Values);
            Assert.Equal("TOC \\t \"Entry， label (S0),1\" \\h", field.Instruction);
            Assert.Equal("saved entry", field.Result);
        });
    }

    [Theory]
    [InlineData("Group", "2", "Entry", "style class")]
    [InlineData("Entry", "3", "Entry", "exceeds the declared")]
    [InlineData("Entry", "2", "Entry &quot;label&quot;", "ambiguous native name")]
    [InlineData("Entry", "2", "normal", "default paragraph name")]
    public async Task UnrepresentableNamedSelectionsRetainTheCache(string sourceName, string level, string display, string diagnostic)
    {
        using var input = Package(NamedToc(Selector(sourceName, level)), "",
            $"<office:styles><style:style style:name=\"Entry\" style:family=\"paragraph\" style:display-name=\"{display}\"/></office:styles>");
        await RejectNamedSelectionAndKeepCache(input, diagnostic);
    }

    [Fact]
    public async Task ASelectedStyleInANoteDisablesNamedRegeneration()
    {
        using var input = Package(NamedToc(Selector("Entry", "1")) + "<text:p>main"
            + TextDocumentNoteTests.Note("footnote", "1", "<text:p text:style-name=\"Entry\">note entry</text:p>", "") + "</text:p>", "",
            "<office:styles><style:style style:name=\"Entry\" style:family=\"paragraph\"/></office:styles>");
        await RejectNamedSelectionAndKeepCache(input, "secondary story");
    }

    [Theory]
    [InlineData(255)]
    [InlineData(256)]
    public async Task TheWholeNativeStyleArgumentMustFit(int characters)
    {
        var names = new[] { new string('a', 82), new string('b', 82), new string('c', characters - 172) };
        var named = "<office:styles>" + string.Concat(names.Select(name =>
            $"<style:style style:name=\"{name}\" style:family=\"paragraph\"/>")) + "</office:styles>";
        var selections = "<text:index-source-styles text:outline-level=\"1\">" + string.Concat(names.Select(name =>
            $"<text:index-source-style text:style-name=\"{name}\"/>")) + "</text:index-source-styles>";
        using var input = Package(NamedToc(selections), "", named);
        if (characters == 256) { await RejectNamedSelectionAndKeepCache(input, "255-character"); }
        else
        {
            await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path => Assert.Equal(
                "TOC \\t \"" + string.Join(',', names.Select(name => name + ",1")) + "\" \\h", Assert.Single(DocumentFields.Read(path).Values).Instruction));
        }
    }

    private static string NamedToc(string selectors) => "<text:table-of-content text:name=\"Contents\">"
        + "<text:table-of-content-source text:outline-level=\"2\" text:use-outline-level=\"false\" text:use-index-source-styles=\"true\">"
        + selectors + "</text:table-of-content-source><text:index-body><text:p>saved entry</text:p></text:index-body></text:table-of-content>";

    private const string MixedStyles = "<office:styles>"
        + "<style:style style:name=\"HeadingEntry\" style:family=\"paragraph\" style:default-outline-level=\"1\"/>"
        + "<style:style style:name=\"Entry\" style:family=\"paragraph\"/></office:styles>";

    private static string MixedToc(string selectors)
        => NamedToc(selectors).Replace("text:use-outline-level=\"false\"", "text:use-outline-level=\"true\"", StringComparison.Ordinal);

    private static string Selector(string style, string level) => $"<text:index-source-styles text:outline-level=\"{level}\">"
        + $"<text:index-source-style text:style-name=\"{style}\"/></text:index-source-styles>";

    private static async Task RejectNamedSelectionAndKeepCache(MemoryStream input, string diagnostic)
    {
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains(diagnostic, error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        await TextDocumentHeadingTests.Inspect(output.ToArray(), path =>
        {
            Assert.Empty(DocumentFields.Read(path).Values);
            using var zip = ZipFile.OpenRead(path);
            Assert.Contains("saved entry", Read(zip, "word/document.xml").Descendants(W + "p").Select(Text));
        });
    }

    [Theory]
    [InlineData("text:use-outline-level=\"false\"")]
    [InlineData("text:use-index-marks=\"true\"")]
    [InlineData("text:use-index-source-styles=\"true\"")]
    [InlineData("text:index-scope=\"chapter\"")]
    [InlineData("text:relative-tab-stop-position=\"false\"")]
    [InlineData("text:relative-tab-stop-position=\"0\"")]
    public async Task UnmappedGenerationRetainsSavedContentOnlyWithLossPermission(string source)
    {
        using var input = Package(Toc(source, "<text:index-title text:name=\"Title\"><text:p>title</text:p></text:index-title><text:p>stale</text:p>"), "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var output = new MemoryStream(); var sink = new DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current); Assert.NotEmpty(sink.Diagnostics);
        await TextDocumentHeadingTests.Inspect(output.ToArray(), path =>
        {
            Assert.Empty(DocumentFields.Read(path).Values); using var zip = ZipFile.OpenRead(path);
            Assert.Equal(new[] { "title", "stale" }, Read(zip, "word/document.xml").Descendants(W + "p").Select(Text));
        });
    }

    [Theory]
    [InlineData("text:outline-level=\"0\"")]
    [InlineData("text:outline-level=\"-1\"")]
    [InlineData("text:use-outline-level=\"yes\"")]
    [InlineData("text:relative-tab-stop-position=\"yes\"")]
    [InlineData("text:index-scope=\"page\"")]
    public async Task MalformedGenerationFailsAsInvalidInput(string source)
    {
        using var input = Package(Toc(source, "<text:p>saved</text:p>"), "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("<text:table-of-content text:name=\"X\"/>")]
    [InlineData("<text:table-of-content text:name=\"X\"><text:index-body/></text:table-of-content>")]
    [InlineData("<text:table-of-content text:name=\"X\"><text:table-of-content-source/></text:table-of-content>")]
    [InlineData("<text:table-of-content text:name=\"X\"><text:table-of-content-source/><text:index-body/><text:index-body/></text:table-of-content>")]
    public async Task MissingDuplicatedOrMisorderedIndexPartsAreMalformed(string body)
    {
        using var input = Package(body, "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task SeparateIndexesRetainTheirOwnRangesAndInstructions()
    {
        using var input = Package(Toc("text:outline-level=\"2\"", "<text:p>one</text:p><text:p>two</text:p>")
            + Toc("text:outline-level=\"5\"", "<text:p>three</text:p>").Replace("Contents", "Another", StringComparison.Ordinal), "", "");
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            var fields = DocumentFields.Read(path); Assert.Empty(fields.Errors); Assert.Equal(2, fields.Values.Count);
            Assert.Equal(new[] { "one\ntwo", "three" }, fields.Values.Select(f => f.Result));
            Assert.Equal(new[] { 0, 2 }, fields.Values.Select(f => f.Paragraph)); Assert.Equal(new[] { 1, 2 }, fields.Values.Select(f => f.EndParagraph));
        });
    }

    [Fact]
    public async Task TableCachesKeepTheirCellsAndRequireLossForGeneration()
    {
        using var input = Package(Toc("", "<table:table table:name=\"Grid\"><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table>"), "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var output = new MemoryStream(); var sink = new DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current); Assert.NotEmpty(sink.Diagnostics);
        await TextDocumentHeadingTests.Inspect(output.ToArray(), path =>
        {
            Assert.Empty(DocumentFields.Read(path).Values); using var zip = ZipFile.OpenRead(path);
            Assert.Equal("cell", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        });
    }

    [Fact]
    public async Task NestedPageReferencesRemainInsideTheSavedIndexCache()
    {
        using var input = Package(Toc("", "<text:p>See <text:bookmark-ref text:ref-name=\"Target\">17</text:bookmark-ref></text:p><text:p>next</text:p>")
            + "<text:p><text:bookmark text:name=\"Target\"/>target</text:p>", "", "");
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            var fields = DocumentFields.Read(path); Assert.Empty(fields.Errors); Assert.Equal(2, fields.Values.Count);
            var toc = fields.Values.Single(f => f.Instruction.StartsWith("TOC", StringComparison.Ordinal));
            Assert.Equal("See 17\nnext", toc.Result); Assert.Equal(0, toc.Paragraph); Assert.Equal(1, toc.EndParagraph);
            var page = fields.Values.Single(f => f.Instruction.StartsWith("PAGEREF", StringComparison.Ordinal));
            Assert.Equal("17", page.Result); Assert.Equal(4, page.Offset); Assert.Equal(6, page.EndOffset);
        });
    }

    [Theory]
    [InlineData("title-template")]
    [InlineData("entry-template")]
    [InlineData("unknown-source-attribute")]
    public async Task AuthoredRegenerationControlsRequireExplicitLossAndKeepSavedText(string kind)
    {
        var toc = Toc("", "<text:index-title text:name=\"Title\"><text:p>stored title</text:p></text:index-title><text:p>stored entry</text:p>");
        if (kind == "title-template") { toc = toc.Replace("<text:table-of-content-source />", "<text:table-of-content-source><text:index-title-template>different generated title</text:index-title-template></text:table-of-content-source>", StringComparison.Ordinal); }
        else if (kind == "entry-template") { toc = toc.Replace("<text:table-of-content-source />", "<text:table-of-content-source><text:table-of-content-entry-template text:outline-level=\"1\" text:style-name=\"Entry\"><text:index-entry-text/></text:table-of-content-entry-template></text:table-of-content-source>", StringComparison.Ordinal); }
        else { toc = toc.Replace("<text:table-of-content-source />", "<text:table-of-content-source xmlns:extra=\"urn:extra\" extra:criteria=\"unknown\"/>", StringComparison.Ordinal); }
        using var input = Package(toc, "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var output = new MemoryStream(); var sink = new DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current); Assert.NotEmpty(sink.Diagnostics);
        await TextDocumentHeadingTests.Inspect(output.ToArray(), path =>
        {
            var fields = DocumentFields.Read(path); Assert.Empty(fields.Errors);
            Assert.Equal(kind == "title-template" ? 1 : 0, fields.Values.Count);
            using var zip = ZipFile.OpenRead(path); Assert.Equal(new[] { "stored title", "stored entry" }, Read(zip, "word/document.xml").Descendants(W + "p").Select(Text));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndexesInsideCellsOrNotesRetainCachesWithoutClaimingNativeGeneration(bool note)
    {
        var toc = Toc("", "<text:p>stored</text:p>");
        var body = note ? "<text:p>call<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body>" + toc + "</text:note-body></text:note></text:p>"
            : "<table:table table:name=\"Grid\"><table:table-column/><table:table-row><table:table-cell>" + toc + "</table:table-cell></table:table-row></table:table>";
        using var input = Package(body, "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var output = new MemoryStream(); var sink = new DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current); Assert.NotEmpty(sink.Diagnostics);
        await TextDocumentHeadingTests.Inspect(output.ToArray(), path =>
        {
            Assert.Empty(DocumentFields.Read(path).Values); using var zip = ZipFile.OpenRead(path);
            Assert.Contains("stored", Text(Read(zip, note ? "word/footnotes.xml" : "word/document.xml").Root ?? throw new InvalidDataException()));
        });
    }

    [Fact]
    public async Task AnEmptyIndexStillPrecedesLaterStandalonePageFramesAsABodyBlock()
    {
        const string frame = "<draw:frame text:anchor-type=\"page\" text:anchor-page-number=\"1\" svg:width=\"20pt\" svg:height=\"12pt\"><draw:image xlink:href=\"Pictures/image.png\"/></draw:frame>";
        using var input = TextDocumentImageTests.ImagePackage(Toc("", "") + frame, "", "", TextDocumentImageTests.Png, "image/png");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
    }
}

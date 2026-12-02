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
    public async Task ACanonicalWriterClassDoesNotAdmitClassDrivenGeneration()
    {
        using var input = Package(NamedToc(Selector("extra", "1")) + "<text:p text:style-name=\"Caption\">Caption entry</text:p>",
            "", "<office:styles><style:style style:name=\"Caption\" style:family=\"paragraph\" style:class=\"extra\"/></office:styles>");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await RejectNamedSelectionAndKeepCache(input, "names a style class or a style without a native paragraph binding");
    }

    [Fact]
    public async Task WriterBodyClassUsesTheNativeNameForBothDefinitionsAndIndexes()
    {
        const string definitions = """
            <office:styles>
              <style:style style:name="Standard" style:family="paragraph"/>
              <style:style style:name="Text_20_body" style:display-name="Text body" style:family="paragraph"
                 style:parent-style-name="Standard" style:class="text"/>
              <style:style style:name="Heading" style:family="paragraph" style:next-style-name="Text_20_body"/>
              <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Text_20_body"/>
            </office:styles>
            """;
        const string text = """
            <text:p text:style-name="Heading">heading</text:p>
            <text:p text:style-name="Text_20_body">body</text:p>
            <text:p text:style-name="Child">child</text:p>
            """;
        using var input = Package(NamedToc(Selector("Text_20_body", "1")) + text, "", definitions);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            var field = Assert.Single(DocumentFields.Read(path).Values);
            Assert.Equal("TOC \\t \"Body Text,1\" \\h", field.Instruction);
            Assert.Equal("saved entry", field.Result);
            using var zip = ZipFile.OpenRead(path);
            var styles = Read(zip, "word/styles.xml").Descendants(W + "style").ToDictionary(
                style => style.Attribute(W + "styleId")!.Value);
            Assert.Equal("Body Text", Value("S1", "name"));
            Assert.Equal("S0", Value("S1", "basedOn"));
            Assert.Equal("S1", Value("S2", "next"));
            Assert.Equal("S1", Value("S3", "basedOn"));
            Assert.Null(Value("S1", "aliases"));
            var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p");
            Assert.Equal(["S2", "S1", "S3"], paragraphs.Select(p => p.Element(W + "pPr")?.Element(W + "pStyle"))
                .OfType<System.Xml.Linq.XElement>().Select(p => p.Attribute(W + "val")!.Value));

            string? Value(string id, string name) => (string?)styles[id].Element(W + name)?.Attribute(W + "val");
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

    private static Task RejectNamedSelectionAndKeepCache(MemoryStream input, string diagnostic)
        => RejectNamedSelectionAndKeepCache(input, diagnostic, 1);

    private static async Task RejectNamedSelectionAndKeepCache(MemoryStream input, string diagnostic, int diagnosticCount)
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
        Assert.Equal(diagnosticCount, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, item => Assert.Equal(error.Diagnostic.Message, item.Message));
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

    [Theory]
    [InlineData(true, true, "")]
    [InlineData(false, true, " \\n \"1-1\"")]
    [InlineData(false, false, " \\n")]
    public async Task LinkedEntryTemplatesBindNativeStylesAndPageNumberIntervals(bool firstPage, bool secondPage, string pages)
    {
        var index = EntryToc("Contents", EntryTemplate(1, "Entry", firstPage) + EntryTemplate(2, "Detail", secondPage)
            + "<text:table-of-content-entry-template text:outline-level=\"10\" text:style-name=\"Dormant\"/>", true);
        using var input = Package(index + "<text:h>Heading</text:h>", "", EntryStyles);
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            var field = Assert.Single(DocumentFields.Read(path).Values);
            Assert.Equal("TOC \\o \"1-2\" \\u \\h" + pages, field.Instruction);
            Assert.Equal("saved entry", field.Result);
            using var zip = ZipFile.OpenRead(path);
            var styles = Read(zip, "word/styles.xml").Descendants(W + "style").ToDictionary(s => s.Attribute(W + "styleId")!.Value);
            foreach (var (level, baseName) in new[] { (1, "Entry"), (2, "Detail") })
            {
                var style = styles[$"TOC{level}"];
                Assert.Equal($"toc {level}", (string?)style.Element(W + "name")?.Attribute(W + "val"));
                var original = Assert.Single(styles.Values, s => (string?)s.Element(W + "name")?.Attribute(W + "val") == baseName);
                if (level == 1)
                {
                    Assert.Null(style.Element(W + "basedOn"));
                    Assert.Empty(style.Descendants(W + "tab"));
                    Assert.Equal("2B70BC", (string?)style.Descendants(W + "color").Single().Attribute(W + "val"));
                    Assert.Equal("2880", (string?)Assert.Single(original.Descendants(W + "tab")).Attribute(W + "pos"));
                }
                else { Assert.Equal((string?)original.Attribute(W + "styleId"), (string?)style.Element(W + "basedOn")?.Attribute(W + "val")); }
            }
        });
    }

    [Fact]
    public async Task NoncontiguousPageOmissionsRetainSavedEntriesWithLossPermission()
    {
        using var input = Package(EntryToc("Contents", EntryTemplate(1, "Entry", false)
            + EntryTemplate(2, "Entry", true) + EntryTemplate(3, "Entry", false), false)
            .Replace("outline-level=\"2\"><", "outline-level=\"3\"><", StringComparison.Ordinal), "", EntryStyles);
        await RejectNamedSelectionAndKeepCache(input, "only one range of levels");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstSavedEntryTabMustAgreeWithTheGeneratedDotLeader(bool dotted)
    {
        var index = EntryToc("Contents", EntryTemplate(1, "Entry", true), false)
            .Replace("<text:p>saved entry", "<text:p text:style-name=\"Entry\">saved entry", StringComparison.Ordinal);
        var styles = dotted ? EntryStyles.Replace("style:position=\"2in\"", "style:position=\"2in\" style:leader-style=\"dotted\" style:leader-text=\".\"", StringComparison.Ordinal) : EntryStyles;
        using var input = Package(index, "", styles);
        if (!dotted)
        {
            await RejectNamedSelectionAndKeepCache(input, "first saved entry's tab stops");
            return;
        }
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            Assert.Single(DocumentFields.Read(path).Values);
            using var zip = ZipFile.OpenRead(path);
            var tab = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "tab"), node => node.Parent?.Name == W + "tabs");
            Assert.Equal("dot", (string?)tab.Attribute(W + "leader"));
        });
    }

    [Theory]
    [InlineData("Entry", 2)]
    [InlineData("Detail", 0)]
    public async Task MultipleIndexesCanShareAStyleOnlyWhenTheirEntryBindingsAgree(string secondStyle, int fields)
    {
        var content = EntryToc("First", EntryTemplate(1, "Entry", true), false) + EntryToc("Second", EntryTemplate(1, secondStyle, true), false);
        using var input = Package(content, "", EntryStyles);
        if (fields == 0)
        {
            await RejectNamedSelectionAndKeepCache(input, "share Word's entry styles", 2);
            return;
        }
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            Assert.Equal(fields, DocumentFields.Read(path).Values.Count);
            using var zip = ZipFile.OpenRead(path);
            Assert.Single(Read(zip, "word/styles.xml").Descendants(W + "style"), s => (string?)s.Attribute(W + "styleId") == "TOC1");
        });
    }

    private const string EntryStyles = "<office:styles>"
        + "<style:style style:name=\"Entry\" style:family=\"paragraph\"><style:paragraph-properties><style:tab-stops>"
        + "<style:tab-stop style:type=\"right\" style:position=\"2in\"/></style:tab-stops></style:paragraph-properties>"
        + "<style:text-properties fo:color=\"#2b70bc\"/></style:style>"
        + "<style:style style:name=\"Detail\" style:family=\"paragraph\"><style:text-properties fo:color=\"#2b70bc\"/></style:style></office:styles>";

    [Theory]
    [InlineData("Contents_20_2", "283", "Index")]
    [InlineData("Contents_20_10", "2551", "Standard")]
    public async Task WriterCanRegenerateMissingBuiltInEntryStyles(string style, string left, string basis)
    {
        var index = EntryToc("Contents", WriterEntryTemplate(style), false);
        var named = $"<office:styles><style:style style:name=\"{basis}\" style:family=\"paragraph\">"
            + "<style:paragraph-properties fo:margin-bottom=\"7pt\"/><style:text-properties fo:color=\"#1567a8\"/></style:style></office:styles>";
        using var input = Package(index + "<text:h text:outline-level=\"2\">Heading</text:h>", "", named);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            Assert.Equal("saved entry", Assert.Single(DocumentFields.Read(path).Values).Result);
            using var zip = ZipFile.OpenRead(path);
            var definitions = Read(zip, "word/styles.xml").Descendants(W + "style").ToDictionary(s => s.Attribute(W + "styleId")!.Value);
            var toc = definitions["TOC2"];
            var parent = definitions[toc.Element(W + "basedOn")!.Attribute(W + "val")!.Value];
            Assert.Equal(basis, (string?)parent.Element(W + "name")?.Attribute(W + "val"));
            Assert.Equal("1567A8", (string?)Assert.Single(parent.Descendants(W + "color")).Attribute(W + "val"));
            var paragraph = toc.Element(W + "pPr");
            Assert.Equal(left, (string?)paragraph?.Element(W + "ind")?.Attribute(W + "left"));
            Assert.Equal("0", (string?)paragraph?.Element(W + "ind")?.Attribute(W + "firstLine"));
            Assert.Equal(basis == "Standard" ? "1" : null, (string?)paragraph?.Element(W + "suppressLineNumbers")?.Attribute(W + "val"));
            Assert.Empty(toc.Descendants(W + "tab"));
        });
    }

    [Theory]
    [InlineData("Other producer", "Contents_20_2")]
    [InlineData("LibreOffice/26.8.2.2", "Contents_20_02")]
    public async Task MissingEntryStylesOutsideWriterBuiltInsRetainTheirCache(string generator, string style)
    {
        using var input = Package(EntryToc("Contents", WriterEntryTemplate(style), false), "", "");
        MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>");
        await RejectNamedSelectionAndKeepCache(input, "entry template has no qualified native regeneration mapping");
    }

    private static string WriterEntryTemplate(string style) => EntryTemplate(2, style, true)
        .Replace("<text:index-entry-link-start/>", "<text:index-entry-link-start text:style-name=\"Index_20_Link\"/>", StringComparison.Ordinal);

    [Theory]
    [InlineData("<text:index-entry-span>Prefix </text:index-entry-span><text:index-entry-text/>", "entry template has no qualified native regeneration mapping")]
    [InlineData("<text:index-entry-text text:style-name=\"Inline\"/>", "Unsupported XML attribute. Source attribute {urn:oasis:names:tc:opendocument:xmlns:text:1.0}style-name on element {urn:oasis:names:tc:opendocument:xmlns:text:1.0}index-entry-text.")]
    public async Task NamedIndexesQualifyOnlyTheTemplatesAtSelectedLevels(string replacement, string diagnostic)
    {
        var unused = EntryTemplate(1, "Entry", true).Replace("<text:index-entry-text/>", replacement, StringComparison.Ordinal);
        var selected = EntryTemplate(2, "Detail", false) + Selector("Entry", "2");
        const string body = "<text:p text:style-name=\"Entry\">Named entry</text:p>";
        using var baseline = Package(NamedToc(selected) + body, "", EntryStyles);
        using var withUnused = Package(NamedToc(unused + selected) + body, "", EntryStyles);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(withUnused));

        using var withSelected = Package(NamedToc(unused + Selector("Entry", "1")) + body, "", EntryStyles);
        await RejectNamedSelectionAndKeepCache(withSelected, diagnostic);
    }

    [Fact]
    public async Task UnusedEntryTemplatesDoNotImposeTheTemplateFormattingConstraints()
    {
        using var baseline = Package(WithStyledCache(Selector("Detail", "2")), "", EntryStyles);
        using var withUnused = Package(WithStyledCache(EntryTemplate(1, "Entry", false) + Selector("Detail", "2")), "", EntryStyles);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(withUnused));

        static string WithStyledCache(string source) => NamedToc(source)
            .Replace("<text:p>saved entry", "<text:p text:style-name=\"Entry\">saved entry", StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnusedTemplateLevelCannotBeDeclaredTwice()
    {
        var unused = EntryTemplate(1, "Entry", true);
        using var input = Package(NamedToc(unused + unused + Selector("Detail", "2")), "", EntryStyles);
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    private static string EntryToc(string name, string templates, bool emptyTitle)
        => $"<text:table-of-content text:name=\"{name}\"><text:table-of-content-source text:outline-level=\"2\">"
            + (emptyTitle ? "<text:index-title-template text:style-name=\"Entry\"></text:index-title-template>" : "")
            + templates + "</text:table-of-content-source><text:index-body><text:p>saved entry</text:p></text:index-body></text:table-of-content>";

    private static string EntryTemplate(int level, string style, bool numberedPages)
        => $"<text:table-of-content-entry-template text:outline-level=\"{level}\" text:style-name=\"{style}\">"
            + "<text:index-entry-link-start/><text:index-entry-chapter/><text:index-entry-text/>"
            + (numberedPages ? "<text:index-entry-tab-stop style:type=\"right\" style:leader-char=\".\"/><text:index-entry-page-number/>" : "")
            + "<text:index-entry-link-end/></text:table-of-content-entry-template>";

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

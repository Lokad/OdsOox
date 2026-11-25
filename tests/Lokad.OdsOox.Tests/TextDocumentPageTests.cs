using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeadingTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentPageTests
{
    internal const string PageStyles = """
        <office:automatic-styles>
        <style:page-layout style:name="Small"><style:page-layout-properties fo:page-width="6in" fo:page-height="8in" fo:margin="0.5in" style:print-orientation="portrait"/></style:page-layout>
        <style:page-layout style:name="Wide"><style:page-layout-properties fo:page-width="9in" fo:page-height="6in" fo:margin="0.75in" style:print-orientation="landscape" style:num-format="I"/></style:page-layout>
        </office:automatic-styles><office:master-styles>
        <style:master-page style:name="A" style:page-layout-name="Small"/>
        <style:master-page style:name="B" style:page-layout-name="Wide"/>
        </office:master-styles>
        """;
    internal const string FlowStyles = """
        <style:style style:name="A" style:family="paragraph" style:master-page-name="A"/>
        <style:style style:name="B" style:family="paragraph" style:master-page-name="B"><style:paragraph-properties style:page-number="7"/></style:style>
        <style:style style:name="Cols" style:family="section"><style:section-properties><style:columns fo:column-count="2" fo:column-gap="0.2in"/></style:section-properties></style:style>
        """;

    [Fact]
    public async Task AuthoredPagesColumnsRegionNamesAndTableBoundaryMeetIndependentIntent()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "pages.odt.xml"), source);
            using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path => Assert.Empty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "pages")));
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public async Task ExplicitMasterChangesPreserveSizeMarginsOrientationAndPageCounter()
    {
        using var input = Package("<text:p text:style-name=\"A\">small</text:p><text:p text:style-name=\"B\">wide</text:p>", FlowStyles, PageStyles);
        await Inspect(await ConvertBytes(input), path =>
        {
            var sections = DocumentSections.Read(path);
            Assert.Equal(2, sections.Count);
            Assert.Equal((8640, 11520, 720, false, 0, false), (sections[0].Width, sections[0].Height, sections[0].Left, sections[0].Landscape, sections[0].EndParagraph, sections[0].Final));
            Assert.Equal((12960, 8640, 1080, true, 7, "upperRoman"), (sections[1].Width, sections[1].Height, sections[1].Left, sections[1].Landscape, sections[1].NumberStart, sections[1].NumberFormat));
            Assert.Equal("oddPage", sections[1].Start);
            using var zip = ZipFile.OpenRead(path);
            var settings = Read(zip, "word/settings.xml");
            Assert.Equal("1", (string?)settings.Root?.Element(W + "evenAndOddHeaders")?.Attribute(W + "val"));
            Assert.Null(settings.Root?.Element(W + "mirrorMargins"));
        });
    }

    [Theory]
    [InlineData("geometry")]
    [InlineData("columns")]
    [InlineData("boundary")]
    [InlineData("counter")]
    [InlineData("columnBreak")]
    public async Task SchemaValidLayoutChangesFailIndependentIntent(string mutation)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "pages.odt.xml"), source);
            using var input = File.OpenRead(source); using var bytes = new MemoryStream();
            bytes.Write(await ConvertBytes(input));
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
            {
                var document = Read(zip, "word/document.xml");
                var sections = document.Descendants(W + "sectPr").ToArray();
                if (mutation == "geometry") { sections[0].Element(W + "pgSz")?.SetAttributeValue(W + "w", "9000"); }
                else if (mutation == "columns") { sections[1].Element(W + "cols")?.SetAttributeValue(W + "num", "3"); }
                else if (mutation == "boundary") { sections[1].Element(W + "type")?.SetAttributeValue(W + "val", "nextPage"); }
                else if (mutation == "counter") { sections[5].Element(W + "pgNumType")?.SetAttributeValue(W + "start", "8"); }
                else { document.Descendants(W + "br").Single().SetAttributeValue(W + "type", "page"); }
                zip.GetEntry("word/document.xml")?.Delete(); using var stream = zip.CreateEntry("word/document.xml").Open(); document.Save(stream);
            }
            await Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "pages")));
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public async Task AnInitialPageBreakCanRestartNumberingWithoutAMasterAssignment()
    {
        using var input = Package("<text:p text:style-name=\"Start\">seven</text:p>", "<style:style style:name=\"Start\" style:family=\"paragraph\"><style:paragraph-properties fo:break-before=\"page\" style:page-number=\"7\"/></style:style>", "");
        await Inspect(await ConvertBytes(input), path => Assert.Equal(7, Assert.Single(DocumentSections.Read(path)).NumberStart));
    }

    [Fact]
    public async Task SimultaneousTableBeforeAndAfterAttributesAreInvalid()
    {
        using var input = Package("<table:table table:style-name=\"T\"><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table>", "<style:style style:name=\"T\" style:family=\"table\"><style:table-properties fo:break-before=\"page\" fo:break-after=\"auto\"/></style:style>", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task NestedSectionsResetToOneColumnAndRestoreTheOuterColumns()
    {
        using var input = Package("<text:p text:style-name=\"A\">before</text:p><text:section text:name=\"outer\" text:style-name=\"Cols\"><text:p>a</text:p><text:section text:name=\"inner\"><text:p>b</text:p></text:section><text:p>c</text:p></text:section><text:p>after</text:p>", FlowStyles, PageStyles);
        await Inspect(await ConvertBytes(input), path =>
        {
            var sections = DocumentSections.Read(path);
            Assert.Equal(new[] { 1, 2, 1, 2, 1 }, sections.Select(s => s.ColumnCount));
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, sections.Select(s => s.EndParagraph));
            Assert.Equal(new[] { "nextPage", "continuous", "continuous", "continuous", "continuous" }, sections.Select(s => s.Start));
            using var zip = ZipFile.OpenRead(path); Assert.Equal(5, Read(zip, "word/document.xml").Descendants(W + "p").Count());
        });
    }

    [Fact]
    public async Task ARegionEndingTheDocumentHasAnEmptyContinuousTailWithoutAnExtraParagraph()
    {
        using var input = Package("<text:section text:name=\"region\" text:style-name=\"Cols\"><text:p>last</text:p></text:section>", FlowStyles, PageStyles);
        await Inspect(await ConvertBytes(input), path =>
        {
            var sections = DocumentSections.Read(path);
            Assert.Equal(new[] { 2, 1 }, sections.Select(s => s.ColumnCount));
            Assert.Equal("continuous", sections[1].Start);
            using var zip = ZipFile.OpenRead(path); Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        });
    }

    [Fact]
    public async Task TableBoundariesUseOneRequiredCarrierAndIgnoreCellParagraphMasterAssignments()
    {
        using var input = Package("<text:p text:style-name=\"A\">before</text:p>" + TextDocumentTableEdgeTests.Table("<table:table-row><table:table-cell><text:p text:style-name=\"B\">cell</text:p></table:table-cell></table:table-row>") + "<text:p text:style-name=\"B\">wide</text:p>", FlowStyles, PageStyles);
        await Inspect(await ConvertBytes(input), path =>
        {
            var sections = DocumentSections.Read(path);
            Assert.Equal(2, sections.Count); Assert.Equal(2, sections[0].EndParagraph); Assert.Equal(8640, sections[0].Width);
            using var zip = ZipFile.OpenRead(path); var document = Read(zip, "word/document.xml");
            Assert.Equal(4, document.Descendants(W + "p").Count());
            Assert.Empty(document.Descendants(W + "tc").Descendants(W + "sectPr"));
        });
    }

    [Fact]
    public async Task UnequalColumnWeightsAndAdjacentIndentsBecomeNativeWidthsAndGaps()
    {
        const string columns = "<style:style style:name=\"Unequal\" style:family=\"section\"><style:section-properties><style:columns fo:column-count=\"2\"><style:column style:rel-width=\"1*\" fo:start-indent=\"0in\" fo:end-indent=\"0.1in\"/><style:column style:rel-width=\"2*\" fo:start-indent=\"0.2in\" fo:end-indent=\"0in\"/></style:columns></style:section-properties></style:style>";
        using var input = Package("<text:p text:style-name=\"A\">before</text:p><text:section text:name=\"weighted\" text:style-name=\"Unequal\"><text:p>text</text:p></text:section>", FlowStyles + columns, PageStyles);
        await Inspect(await ConvertBytes(input), path =>
        {
            var section = DocumentSections.Read(path)[1];
            Assert.False(section.EqualWidth); Assert.Equal(new[] { 2256, 4512 }, section.ColumnWidths); Assert.Equal(new[] { 432, 0 }, section.ColumnSpaces);
        });
    }

    [Fact]
    public async Task HugeWeightsAndHalfTwipBoundariesRoundExactlyAndConserveTheBodyWidth()
    {
        const string columns = "<style:style style:name=\"Huge\" style:family=\"section\"><style:section-properties><style:columns fo:column-count=\"2\"><style:column style:rel-width=\"79228162514264337593543950335*\"/><style:column style:rel-width=\"79228162514264337593543950335*\"/></style:columns></style:section-properties></style:style>";
        using var input = Package("<text:section text:name=\"huge\" text:style-name=\"Huge\"><text:p text:style-name=\"A\">text</text:p></text:section>", FlowStyles + columns, PageStyles.Replace("6in\" fo:page-height=\"8in", "432.05pt\" fo:page-height=\"8in", StringComparison.Ordinal));
        await Inspect(await ConvertBytes(input), path => Assert.Equal(new[] { 3601, 3600 }, DocumentSections.Read(path)[0].ColumnWidths));
    }

    [Fact]
    public async Task SameMasterAssignmentsStillStartNewPages()
    {
        using var input = Package("<text:p text:style-name=\"A\">one</text:p><text:p text:style-name=\"A\">two</text:p>", FlowStyles, PageStyles);
        await Inspect(await ConvertBytes(input), path => { var sections = DocumentSections.Read(path); Assert.Equal(2, sections.Count); Assert.All(sections, s => Assert.Equal("nextPage", s.Start)); });
    }

    [Theory]
    [InlineData("before")]
    [InlineData("after")]
    public async Task ColumnBreaksRetainOneNativeColumnRegion(string side)
    {
        var columnStyle = "<style:style style:name=\"Break\" style:family=\"paragraph\"><style:paragraph-properties fo:break-" + side + "=\"column\"/></style:style>";
        var first = side == "after" ? " text:style-name=\"Break\"" : "";
        var second = side == "before" ? " text:style-name=\"Break\"" : "";
        using var input = Package("<text:p text:style-name=\"A\">before</text:p><text:section text:name=\"s\" text:style-name=\"Cols\"><text:p" + first + ">one</text:p><text:p" + second + ">two</text:p></text:section>", FlowStyles + columnStyle, PageStyles);
        await Inspect(await ConvertBytes(input), path =>
        {
            Assert.Equal(3, DocumentSections.Read(path).Count);
            using var zip = ZipFile.OpenRead(path); var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal("column", (string?)paragraphs[2].Descendants(W + "br").Single().Attribute(W + "type"));
        });
    }

    [Theory]
    [InlineData("missingMaster", ConversionFailure.InvalidInput)]
    [InlineData("missingLayout", ConversionFailure.InvalidInput)]
    [InlineData("nextGeometry", ConversionFailure.UnsupportedContent)]
    [InlineData("headerBackground", ConversionFailure.UnsupportedContent)]
    public async Task MasterReferencesAndUnmappedPageBehaviorFailExplicitly(string change, ConversionFailure failure)
    {
        var automatic = FlowStyles;
        var styles = PageStyles;
        if (change == "missingMaster") { automatic = automatic.Replace("master-page-name=\"A\"", "master-page-name=\"Missing\"", StringComparison.Ordinal); }
        else if (change == "missingLayout") { styles = styles.Replace("page-layout-name=\"Small\"", "page-layout-name=\"Missing\"", StringComparison.Ordinal); }
        else if (change == "nextGeometry") { styles = styles.Replace("style:name=\"A\" style:page-layout-name", "style:name=\"A\" style:next-style-name=\"B\" style:page-layout-name", StringComparison.Ordinal); }
        else if (change == "headerBackground") { styles = styles.Replace("</style:page-layout>", "<style:header-style><style:header-footer-properties fo:background-color=\"#FF0000\"/></style:header-style></style:page-layout>", StringComparison.Ordinal); }
        using var input = Package("<text:p text:style-name=\"A\">body</text:p>", automatic, styles);
        await TextDocumentTableEdgeTests.Reject(input, failure);
    }

    [Fact]
    public async Task ALastParagraphBreakAfterDoesNotInventATrailingPage()
    {
        using var input = Package("<text:p text:style-name=\"After\">last</text:p>", "<style:style style:name=\"After\" style:family=\"paragraph\"><style:paragraph-properties fo:break-after=\"page\"/></style:style>", "");
        await Inspect(await ConvertBytes(input), path => Assert.Empty(DocumentSections.Read(path)));
    }

    [Fact]
    public async Task ChildAutoClearsInheritedBreakAndPageNumberRestarts()
    {
        const string named = "<office:styles><style:style style:name=\"Base\" style:family=\"paragraph\"><style:paragraph-properties fo:break-before=\"page\" style:page-number=\"7\"/></style:style><style:style style:name=\"Clear\" style:family=\"paragraph\" style:parent-style-name=\"Base\"><style:paragraph-properties fo:break-before=\"auto\" style:page-number=\"auto\"/></style:style></office:styles>";
        using var input = Package("<text:p text:style-name=\"A\">first</text:p><text:p text:style-name=\"Base\">seven</text:p><text:p text:style-name=\"Clear\">same page</text:p>", FlowStyles, named + PageStyles);
        await Inspect(await ConvertBytes(input), path => { var sections = DocumentSections.Read(path); Assert.Equal(2, sections.Count); Assert.Equal(7, sections[1].NumberStart); Assert.Equal(2, sections[1].EndParagraph); });
    }

    [Theory]
    [InlineData("<style:page-layout-properties fo:page-width=\"23in\"/>", ConversionFailure.UnsupportedInput)]
    [InlineData("<style:page-layout-properties fo:page-width=\"1in\" fo:margin=\"1in\"/>", ConversionFailure.InvalidInput)]
    [InlineData("<style:page-layout-properties><style:columns fo:column-count=\"32768\"/></style:page-layout-properties>", ConversionFailure.UnsupportedInput)]
    [InlineData("<style:page-layout-properties><style:columns fo:column-count=\"2\"><style:column style:rel-width=\"0*\"/><style:column style:rel-width=\"1*\"/></style:columns></style:page-layout-properties>", ConversionFailure.InvalidInput)]
    public async Task InvalidOrUnrepresentablePageAndColumnGeometryFailsWithCleanup(string properties, ConversionFailure failure)
    {
        using var input = Package("<text:p text:style-name=\"A\">text</text:p>", FlowStyles, PageStyles.Replace("<style:page-layout-properties fo:page-width=\"6in\" fo:page-height=\"8in\" fo:margin=\"0.5in\" style:print-orientation=\"portrait\"/>", properties, StringComparison.Ordinal));
        await TextDocumentTableEdgeTests.Reject(input, failure);
    }

    [Fact]
    public async Task DeferredPageGeometryDiagnosticsIdentifyTheDeclaringPart()
    {
        using var input = Package("<text:p text:style-name=\"A\">body</text:p>", FlowStyles, PageStyles.Replace("6in", "1in", StringComparison.Ordinal));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal("styles.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("<text:section text:name=\"s\" text:display=\"none\"><text:p>cached</text:p></text:section>")]
    [InlineData("<text:section text:name=\"s\" text:protected=\"true\" text:protection-key=\"AA==\"><text:p>cached</text:p></text:section>")]
    [InlineData("<text:section text:name=\"s\"><text:section-source xlink:href=\"https://example.invalid/source.odt\"/><text:p>cached</text:p></text:section>")]
    public async Task UnmappedSectionBehaviorRequiresLossPermissionAndRetainsCachedText(string content)
    {
        using var input = Package(content, "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.NotEmpty(diagnostics.Diagnostics); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path => { using var zip = ZipFile.OpenRead(path); Assert.Equal("cached", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException())); });
    }

    [Fact]
    public async Task SectionNamesAndRegularBookmarksKeepSeparateTargets()
    {
        using var input = Package("<text:p><text:bookmark text:name=\"Region\"/>before <text:a xlink:href=\"#Region\">bookmark</text:a></text:p><text:section text:name=\"Region\"><text:p><text:a xlink:href=\"#Region|region\">region</text:a></text:p></text:section>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var navigation = DocumentNavigation.Read(path);
            Assert.Empty(navigation.Errors); Assert.Equal(2, navigation.Bookmarks.Count); Assert.Equal(2, navigation.Links.Count);
            Assert.NotEqual(navigation.Links[0].Anchor, navigation.Links[1].Anchor);
        });
    }

    [Fact]
    public async Task ABeforeBreakAfterATableDoesNotCreateAParagraphInTheTable()
    {
        const string tableStyle = "<style:style style:name=\"T\" style:family=\"table\" style:master-page-name=\"B\"><style:table-properties style:page-number=\"3\"/></style:style>";
        using var input = Package("<text:p text:style-name=\"A\">before</text:p><table:table table:style-name=\"T\"><table:table-column/><table:table-row><table:table-cell><text:p>table</text:p></table:table-cell></table:table-row></table:table>", FlowStyles + tableStyle, PageStyles);
        await Inspect(await ConvertBytes(input), path => { var sections = DocumentSections.Read(path); Assert.Equal(2, sections.Count); Assert.Equal(3, sections[1].NumberStart); Assert.Equal("oddPage", sections[1].Start); Assert.Equal(12960, sections[1].Width); });
    }
}

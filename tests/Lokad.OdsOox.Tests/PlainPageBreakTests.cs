using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.DocumentOutputAssertions;

namespace Lokad.OdsOox.Tests;

public sealed class PlainPageBreakTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("before")] [InlineData("after")] [InlineData("both")]
    public async Task PageBreaksBeforeAndAfterShareOneSectionWithoutLosingThePrecedingBlank(string side)
    {
        using var source = Source(side, "", ""); var output = await TextDocumentConversionTests.ConvertBytes(source);
        await Inspect(output, path =>
        {
            Assert.Single(DocumentSections.Read(path));
            Assert.Empty(ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 0, pageBreakBefore = false }, new { index = 1, pageBreakBefore = false }, new { index = 2, pageBreakBefore = true } })));
            using var zip = ZipFile.OpenRead(path); var paragraphs = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(3, paragraphs.Length); Assert.Empty(paragraphs[1].Descendants(W + "t")); Assert.Empty(paragraphs[1].Descendants(W + "sectPr"));
        });
    }

    [Fact]
    public async Task EffectivePageBreaksComeFromTheNamedParentAndAutomaticUseSite()
    {
        using var source = TextDocumentConversionTests.Package("<text:p>First</text:p><text:p text:style-name=\"Auto\">Next</text:p>",
            "<style:style style:name=\"Auto\" style:family=\"paragraph\" style:parent-style-name=\"Parent\"/>",
            "<office:styles><style:style style:name=\"Parent\" style:family=\"paragraph\"><style:paragraph-properties fo:break-before=\"page\"/></style:style></office:styles>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => { Assert.Single(DocumentSections.Read(path)); Assert.Empty(ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 1, pageBreakBefore = true } }))); });
    }

    [Fact]
    public async Task PairedAutomaticBreaksClearBothInheritedParagraphBoundaries()
    {
        const string styles = """
            <office:styles>
              <style:style style:name="Before" style:family="paragraph">
                <style:paragraph-properties fo:break-before="page"/>
              </style:style>
              <style:style style:name="After" style:family="paragraph">
                <style:paragraph-properties fo:break-after="page"/>
              </style:style>
              <style:style style:name="Both" style:family="paragraph" style:parent-style-name="Before">
                <style:paragraph-properties fo:break-after="page"/>
              </style:style>
            </office:styles>
            """;
        const string automatic = """
            <style:style style:name="Reset" style:family="paragraph" style:parent-style-name="Both">
              <style:paragraph-properties fo:break-before="auto" fo:break-after="auto"/>
            </style:style>
            """;
        const string body = """
            <text:p>Lead</text:p>
            <text:p text:style-name="Before">Before break</text:p>
            <text:p text:style-name="Reset">Stays in flow</text:p>
            <text:p>Stays after reset</text:p>
            <text:p text:style-name="After">After break</text:p>
            <text:p>After boundary</text:p>
            """;
        using var source = TextDocumentConversionTests.Package(body, automatic, styles);
        await Inspect(await TextDocumentConversionTests.ConvertBytes(source), path =>
        {
            Assert.Single(DocumentSections.Read(path));
            using var zip = ZipFile.OpenRead(path);
            var paragraphs = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(6, paragraphs.Length);
            Assert.Equal(new[] { "Before break", "After boundary" },
                paragraphs.Where(p => p.Element(W + "pPr")?.Element(W + "pageBreakBefore") is not null)
                    .SelectMany(p => p.Descendants(W + "t")).Select(t => t.Value));
        });
    }

    [Theory]
    [InlineData("page", "auto")]
    [InlineData("auto", "page")]
    [InlineData("page", "page")]
    public async Task SameElementPairWithAnActiveBreakStillFails(string before, string after)
    {
        const string body = """<text:p>Lead</text:p><text:p text:style-name="Break">Break</text:p>""";
        var style = $"""
            <style:style style:name="Break" style:family="paragraph">
              <style:paragraph-properties fo:break-before="{before}" fo:break-after="{after}"/>
            </style:style>
            """;
        using var source = TextDocumentConversionTests.Package(body, style, "");
        await TextDocumentTableEdgeTests.Reject(source, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task APageNumberResetStillUsesASectionBoundary()
    {
        using var source = Source("before", "style:page-number=\"7\"", "");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => { var sections = DocumentSections.Read(path); Assert.Equal(2, sections.Count); Assert.Equal(7, sections[1].NumberStart); });
    }

    [Fact]
    public async Task APageBreakBeforeATableRetainsItsSectionBoundary()
    {
        using var source = TextDocumentConversionTests.Package("<text:p>First</text:p><table:table table:style-name=\"Break\"><table:table-column/><table:table-row><table:table-cell><text:p>Cell</text:p></table:table-cell></table:table-row></table:table>",
            "<style:style style:name=\"Break\" style:family=\"table\"><style:table-properties fo:break-before=\"page\"/></style:style>", "");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => Assert.Equal(2, DocumentSections.Read(path).Count));
    }

    [Fact]
    public async Task APageBreakInAColumnRegionKeepsTheRegionAndItsBoundaries()
    {
        using var source = TextDocumentConversionTests.Package("<text:p>Before</text:p><text:section text:name=\"Columns\" text:style-name=\"Columns\"><text:p>First</text:p><text:p text:style-name=\"Next\">Second page</text:p></text:section><text:p>After</text:p>",
            "<style:style style:name=\"Columns\" style:family=\"section\"><style:section-properties><style:columns fo:column-count=\"2\" fo:column-gap=\"0.2in\"/></style:section-properties></style:style><style:style style:name=\"Next\" style:family=\"paragraph\"><style:paragraph-properties fo:break-before=\"page\"/></style:style>", "");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(source), path =>
        {
            var sections = DocumentSections.Read(path); Assert.Equal(new[] { 1, 2, 1 }, sections.Select(section => section.ColumnCount));
            Assert.Empty(ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 2, pageBreakBefore = true } })));
        });
    }

    [Fact]
    public async Task KeepNextDoesNotOverrideTheExplicitPageBreak()
    {
        using var source = Source("before", "", "fo:keep-with-next=\"always\"");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path); var paragraphs = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal("1", (string?)paragraphs[1].Element(W + "pPr")?.Element(W + "keepNext")?.Attribute(W + "val"));
            Assert.Empty(ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 2, pageBreakBefore = true } })));
        });
    }

    [Fact]
    public async Task GeometryChecksFollowTheLiveMainPartWhileTheCanonicalPartStaysIntact()
    {
        using var source = Source("before", "", "");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(source), path =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
                foreach (var size in document.Descendants(W + "pgSz")) { size.SetAttributeValue(W + "w", "12960"); }
                NativeDocumentMutation.RedirectRelatedPart(zip, "", "word/document.xml", "word/alternate.xml", "officeDocument", document);
            }
            Assert.Empty(TargetValidation.Validate(path)); var sections = DocumentSections.Read(path); Assert.NotEmpty(sections); Assert.All(sections, section => Assert.Equal(12960, section.Width));
        });
    }

    [Fact]
    public async Task AdmissionAndCancellationRefundThePlannedPageBreaks()
    {
        using var source = Source("both", "", ""); await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static MemoryStream Source(string side, string next, string previous)
        => TextDocumentConversionTests.Package("<text:p>First</text:p><text:p text:style-name=\"Previous\"/><text:p text:style-name=\"Next\">Second page</text:p>",
            "<style:style style:name=\"Previous\" style:family=\"paragraph\"><style:paragraph-properties " + previous + (side is "after" or "both" ? " fo:break-after=\"page\"" : "") + "/></style:style>"
            + "<style:style style:name=\"Next\" style:family=\"paragraph\"><style:paragraph-properties " + next + (side is "before" or "both" ? " fo:break-before=\"page\"" : "") + "/></style:style>", "");
}

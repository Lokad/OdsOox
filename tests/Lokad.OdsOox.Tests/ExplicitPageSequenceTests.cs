using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class ExplicitPageSequenceFixture() : SemanticFeatureFixture("explicit-pages.odt.xml",
    "features/explicit-pages-expectations.json", ["layout", "placement", "stories", "chains"]);

public sealed class ExplicitPageSequenceTests(ExplicitPageSequenceFixture fixture) : IClassFixture<ExplicitPageSequenceFixture>
{
    private const string Main = "word/document.xml";
    private const string Sequence = """<text:page-sequence><text:page text:master-page-name="A"/></text:page-sequence>""";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";

    [Theory]
    [InlineData("size", "layout")]
    [InlineData("page", "placement")]
    [InlineData("title-page", "stories")]
    [InlineData("chain", "chains")]
    public Task PageGeometryDrawingMembershipHeadersAndStoriesHaveIndependentIntents(string change, string fails)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var document = Read(zip, Main);
                switch (change)
                {
                    case "size": document.Descendants(W + "pgSz").First().SetAttributeValue(W + "w", 10100); break;
                    case "page":
                        var small = DrawingRun(document, "Small plate");
                        var tall = DrawingRun(document, "Tall plate");
                        var replacement = new XElement(small);
                        small.ReplaceWith(new XElement(tall));
                        tall.ReplaceWith(replacement);
                        break;
                    case "title-page": document.Descendants(W + "titlePg").ElementAt(2).SetAttributeValue(W + "val", 1); break;
                    case "chain": document.Descendants(W + "t").Single(e => e.Value == "ChainLineThree").Value = "Replacement"; break;
                }
                Replace(zip, Main, document);
            }
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var intent in new[] { "layout", "placement", "stories", "chains" })
            {
                Assert.Equal(intent == fails, ContentExpectations.Check(path, expected, intent).Count != 0);
            }
        });

    [Theory]
    [InlineData("<text:page-sequence/>")]
    [InlineData("<text:page-sequence><text:page/></text:page-sequence>")]
    [InlineData("<text:page-sequence><text:page text:master-page-name=\"Missing\"/></text:page-sequence>")]
    [InlineData("<text:page-sequence><text:page text:master-page-name=\"A\"><text:p>Inside</text:p></text:page></text:page-sequence>")]
    [InlineData(Sequence + Sequence)]
    [InlineData(Sequence + "<text:p>Following</text:p>")]
    [InlineData("<text:section text:name=\"Empty\"/>" + Sequence)]
    public async Task InvalidPageSequencesAreRejectedEvenWithLossPermission(string content)
    {
        using var input = Package(content, "", TextDocumentPageTests.PageStyles);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("99999999999999999999")]
    public async Task AnOutOfRangeDrawingRequiresLossPermissionAndKeepsEveryPage(string page)
    {
        var source = await FeatureFixtureSource.ReadInputAsync("explicit-pages.odt.xml");
        using var input = new MemoryStream();
        input.Write(source);
        input.Position = 0;
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var document = Read(zip, "content.xml");
            var rectangle = document.Descendants(Draw + "rect").Single(e => (string?)e.Attribute(Draw + "name") == "Tall plate");
            rectangle.SetAttributeValue(Text + "anchor-page-number", page);
            Replace(zip, "content.xml", document);
        }
        input.Position = 0;
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Single(sink.Diagnostics);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            Assert.Equal(4, DocumentSections.Read(path).Count);
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, Main);
            Assert.Equal(new[] { "Opening", "Small plate", "Continuation" },
                document.Descendants(Wp + "docPr").Select(e => (string?)e.Attribute("name")));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePagePlanAndOutOfOrderDrawingsRefundMemory(bool cancellation)
    {
        var source = await FeatureFixtureSource.ReadInputAsync("explicit-pages.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(source, Convert, cancellation, 32 * 1024 * 1024);
    }

    private static XElement DrawingRun(XDocument document, string name)
        => document.Descendants(Wp + "docPr").Single(e => (string?)e.Attribute("name") == name).Ancestors(W + "r").First();

    private static void Replace(ZipArchive zip, string part, XDocument document)
    {
        zip.GetEntry(part)?.Delete();
        using var stream = zip.CreateEntry(part).Open();
        document.Save(stream);
    }
}

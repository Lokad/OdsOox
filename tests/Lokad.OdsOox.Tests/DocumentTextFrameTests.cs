using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentTextFrameFixture() : SemanticFeatureFixture("document-text-frames.odt.xml",
    "features/document-text-frames-expectations.json", ["body", "geometry", "stories"]);

public sealed class DocumentTextFrameTests(DocumentTextFrameFixture fixture) : IClassFixture<DocumentTextFrameFixture>
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData("autofit", "geometry")]
    [InlineData("table-cell", "stories")]
    [InlineData("hyperlink", "stories")]
    [InlineData("body", "body")]
    public Task FrameIntentsDetectIndependentChanges(string change, string fails)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = change == "hyperlink" ? "word/_rels/document.xml.rels" : "word/document.xml";
                var document = SpreadsheetConversionTests.ReadXml(zip, part);
                if (change == "autofit") { document.Descendants(A + "spAutoFit").First().Name = A + "noAutofit"; }
                else if (change == "table-cell")
                {
                    var table = Assert.Single(document.Descendants(Wps + "txbx").Descendants(W + "tbl"));
                    table.Descendants(W + "t").Last().Value = "Altered cell";
                }
                else if (change == "hyperlink")
                {
                    var link = document.Root!.Elements().Single(e => (string?)e.Attribute("TargetMode") == "External");
                    link.SetAttributeValue("Target", "https://example.org/alternate");
                }
                else { document.Descendants(W + "t").Single(e => e.Value == "Outside before.").Value = "Changed story"; }
                zip.GetEntry(part)!.Delete();
                using var output = zip.CreateEntry(part).Open();
                document.Save(output);
            }
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var intent in new[] { "body", "geometry", "stories" })
            {
                var errors = ContentExpectations.Check(path, expected, intent);
                if (intent == fails) { Assert.NotEmpty(errors); } else { Assert.Empty(errors); }
            }
        });

    [Fact]
    public async Task PositiveMinimumHeightRequiresLossPermissionAndKeepsEditableContent()
    {
        const string input = """
            <text:p><draw:frame draw:name="Minimum" text:anchor-type="paragraph" svg:width="4cm">
              <draw:text-box fo:min-height="1cm"><text:p>Box text</text:p></draw:text-box>
            </draw:frame>Body text</text:p>
            """;
        using var strict = TextDocumentConversionTests.Package(input, "", "");
        using var lossy = TextDocumentConversionTests.Package(input, "", "");
        using var failed = new MemoryStream();
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(
            () => TextDocumentConversionTests.Convert(strict, failed, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, error.Diagnostic.Code);
        Assert.Contains("persistent lower bound", error.Diagnostic.Message, StringComparison.Ordinal);
        diagnostics.Diagnostics.Clear();
        await TextDocumentConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("persistent lower bound", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var document = SpreadsheetConversionTests.ReadXml(zip, "word/document.xml");
        Assert.Equal("Box text", Assert.Single(document.Descendants(Wps + "txbx").Descendants(W + "t")).Value);
        Assert.Equal(360000, (int?)Assert.Single(document.Descendants(A + "ext")).Attribute("cy"));
        Assert.Single(document.Descendants(A + "spAutoFit"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BufferedTextFrameStoryReleasesMemory(bool cancellation)
    {
        var input = await FeatureFixtureSource.ReadInputAsync("document-text-frames.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(input, TextDocumentConversionTests.Convert, cancellation, 32 * 1024 * 1024);
    }
}

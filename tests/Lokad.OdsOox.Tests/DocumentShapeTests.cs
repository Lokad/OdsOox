using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentShapeFixture() : SemanticFeatureFixture("document-shapes.odt.xml",
    "features/document-shapes-expectations.json", ["body", "geometry", "shape-label"])
{
    protected override async Task<(byte[] Input, byte[] Output)> PrepareAsync(string name)
    {
        var source = await FeatureFixtureSource.ReadInputAsync(name);
        using var input = new MemoryStream(source, false);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("retains the authored shape width", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        return (source, output);
    }
}

public sealed class DocumentShapeTests(DocumentShapeFixture fixture) : IClassFixture<DocumentShapeFixture>
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData("group-offset", "geometry")]
    [InlineData("label", "shape-label")]
    [InlineData("wrap", "shape-label")]
    [InlineData("body", "body")]
    public Task IndependentIntentsDetectShapeLabelGeometryAndStoryChanges(string change, string fails)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "word/document.xml";
                var document = SpreadsheetConversionTests.ReadXml(zip, part);
                if (change == "group-offset")
                {
                    var nested = Assert.Single(document.Descendants(Wpg + "grpSp"));
                    nested.Element(Wpg + "grpSpPr")?.Element(A + "xfrm")?.Element(A + "off")?.SetAttributeValue("x", "721000");
                }
                else if (change == "label")
                {
                    var label = Assert.Single(document.Descendants(Wps + "txbx"));
                    label.Descendants(W + "t").Last().Value = "Changed second line";
                }
                else if (change == "wrap")
                {
                    var label = Assert.Single(document.Descendants(Wps + "txbx"));
                    Assert.IsType<XElement>(label.Parent).Element(Wps + "bodyPr")?.SetAttributeValue("wrap", "none");
                }
                else { document.Descendants(W + "t").First().Value = "Changed story"; }
                zip.GetEntry(part)!.Delete();
                using var output = zip.CreateEntry(part).Open();
                document.Save(output);
            }
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var intent in new[] { "body", "geometry", "shape-label" })
            {
                var errors = ContentExpectations.Check(path, expected, intent);
                if (intent == fails) { Assert.NotEmpty(errors); } else { Assert.Empty(errors); }
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShapeAndGroupedImageAdmissionReleasesAllBorrowedMemory(bool cancellation)
    {
        var input = await FeatureFixtureSource.ReadInputAsync("document-shapes.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(input,
            (source, output, budget, sink, token) => TextDocumentConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.AllowLossy), budget, sink, token), cancellation, 32 * 1024 * 1024);
    }
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TextBackgroundIntentFixture() : SemanticFeatureFixture("text-backgrounds.odt.xml", "features/text-backgrounds-expectations.json", ["text-backgrounds", "text-background-content"]) { }

public sealed class TextBackgroundIntentTests(TextBackgroundIntentFixture fixture) : IClassFixture<TextBackgroundIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public Task OriginalTextAndIndependentBackgroundLayersMeetIntent() => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "text-backgrounds")));

    [Theory]
    [InlineData("paragraph")] [InlineData("run")] [InlineData("transparent")] [InlineData("layer")]
    [InlineData("theme")] [InlineData("highlight")] [InlineData("nil-fill")]
    public Task SchemaValidColorResetAndLayerChangesFailWhileContentIntentRemainsIndependent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/document.xml"; var document = TextDocumentConversionTests.Read(zip, part); var paragraphs = document.Descendants(W + "p").ToArray();
            var run = paragraphs[0].Descendants(W + "rPr").First(); var shade = run.Element(W + "shd") ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "paragraph": paragraphs[0].Element(W + "pPr")?.Element(W + "shd")?.SetAttributeValue(W + "fill", "FF0000"); break;
                case "run": shade.SetAttributeValue(W + "fill", "FF0000"); break;
                case "transparent": paragraphs[2].Descendants(W + "shd").First().SetAttributeValue(W + "val", "clear"); paragraphs[2].Descendants(W + "shd").First().SetAttributeValue(W + "fill", "DDEEFF"); break;
                case "layer": shade.SetAttributeValue(W + "val", "nil"); break;
                case "theme": shade.SetAttributeValue(W + "themeFill", "accent1"); break;
                case "highlight": (run.Element(W + "u") ?? shade).AddBeforeSelf(new XElement(W + "highlight", new XAttribute(W + "val", "yellow"))); break;
                case "nil-fill": foreach (var reset in paragraphs[2].Descendants(W + "shd")) { reset.SetAttributeValue(W + "fill", "FF0000"); } break;
            }
            Write(zip, part, document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "text-backgrounds")); Assert.Empty(ContentExpectations.Check(path, expected, "text-background-content"));
    });

    [Theory]
    [InlineData("solid")] [InlineData("inherited")]
    public Task EquivalentNativeRepresentationsPassWithoutMatchingWriterSpelling(string form) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/document.xml"; var document = TextDocumentConversionTests.Read(zip, part); var paragraphs = document.Descendants(W + "p").ToArray();
            if (form == "solid")
            {
                var shade = paragraphs[0].Descendants(W + "rPr").Elements(W + "shd").First();
                shade.SetAttributeValue(W + "val", "solid"); shade.SetAttributeValue(W + "color", "DDEEFF"); shade.SetAttributeValue(W + "fill", "FF0000");
            }
            else { paragraphs[0].Descendants(W + "shd").Remove(); }
            Write(zip, part, document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "text-backgrounds"));
    });

    [Theory]
    [InlineData("officeDocument", "document.xml", "live-document.xml")]
    [InlineData("styles", "styles.xml", "live-styles.xml")]
    public async Task LiveMainAndStyleBindingsCannotBeHiddenByIntactCanonicalParts(string kind, string original, string active)
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput()); bytes.Position = 0;
        if (kind == "styles")
        {
            using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true); var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            document.Descendants(W + "p").First().Descendants(W + "shd").Remove(); Write(zip, "word/document.xml", document);
        }
        NativeDocumentMutation.Redirect(bytes, original, active, kind); var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/text-backgrounds-expectations.json");
        await DocumentOutputAssertions.Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "text-backgrounds")));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var document = TextDocumentConversionTests.Read(zip, "word/" + active);
            var properties = kind == "officeDocument" ? document.Descendants(W + "p").First().Descendants(W + "rPr").First()
                : document.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Base").Element(W + "rPr");
            properties?.Element(W + "shd")?.SetAttributeValue(W + "fill", "FF0000"); Write(zip, "word/" + active, document);
        }
        await DocumentOutputAssertions.Inspect(bytes.ToArray(), path => { Assert.NotEmpty(ContentExpectations.Check(path, expected, "text-backgrounds")); Assert.Empty(ContentExpectations.Check(path, expected, "text-background-content")); });
    }

    private static void Write(ZipArchive zip, string part, XDocument document) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class AutomaticTextColorIntentFixture() : SemanticFeatureFixture("automatic-text-color.odt.xml", "features/automatic-text-color-expectations.json", ["automatic-color", "automatic-color-content"]) { }

public sealed class AutomaticTextColorIntentTests(AutomaticTextColorIntentFixture fixture) : IClassFixture<AutomaticTextColorIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public Task AutomaticSelectionAndTheRgbRestoredByFalseMeetIndependentIntent() => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "automatic-color")));

    [Theory]
    [InlineData("fixed-for-auto")] [InlineData("auto-for-fixed")] [InlineData("saved-rgb")] [InlineData("theme")]
    public Task SchemaValidPolicyAndRgbChangesFailWhileTextIntentRemainsIndependent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/document.xml"; var document = TextDocumentConversionTests.Read(zip, part); var paragraphs = document.Descendants(W + "p").ToArray();
            var paragraph = paragraphs[mutation == "auto-for-fixed" ? 2 : mutation == "saved-rgb" ? 6 : 0];
            var color = mutation == "saved-rgb" ? paragraph.Descendants(W + "r").Single(r => string.Concat(r.Elements(W + "t").Select(t => t.Value)).Contains("Saved green", StringComparison.Ordinal)).Element(W + "rPr")?.Element(W + "color")
                : paragraph.Descendants(W + "rPr").Elements(W + "color").First();
            if (mutation == "theme") { color?.SetAttributeValue(W + "themeColor", "accent1"); }
            else { color?.SetAttributeValue(W + "val", mutation == "auto-for-fixed" ? "auto" : "000000"); }
            Write(zip, part, document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "automatic-color")); Assert.Empty(ContentExpectations.Check(path, expected, "automatic-color-content"));
    });

    [Theory]
    [InlineData("inherited")] [InlineData("implicit-auto")]
    public Task EquivalentAutomaticColorCanComeFromTheStyleOrNativeDefault(string form) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string main = "word/document.xml"; var document = TextDocumentConversionTests.Read(zip, main); document.Descendants(W + "p").First().Descendants(W + "color").Remove(); Write(zip, main, document);
            if (form == "implicit-auto")
            {
                const string part = "word/styles.xml"; var styles = TextDocumentConversionTests.Read(zip, part); styles.Descendants(W + "color").Remove(); Write(zip, part, styles);
            }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "automatic-color"));
    });

    [Theory]
    [InlineData("officeDocument", "document.xml", "live-document.xml")]
    [InlineData("styles", "styles.xml", "live-styles.xml")]
    public async Task LiveMainAndStylesCannotBeHiddenByTheCanonicalColorPolicy(string kind, string original, string active)
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput()); bytes.Position = 0;
        if (kind == "styles")
        {
            using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true); var document = TextDocumentConversionTests.Read(zip, "word/document.xml"); document.Descendants(W + "p").First().Descendants(W + "color").Remove(); Write(zip, "word/document.xml", document);
        }
        NativeDocumentMutation.Redirect(bytes, original, active, kind); var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/automatic-text-color-expectations.json");
        await DocumentOutputAssertions.Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "automatic-color")));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var document = TextDocumentConversionTests.Read(zip, "word/" + active);
            var color = kind == "officeDocument" ? document.Descendants(W + "p").First().Descendants(W + "rPr").Elements(W + "color").First()
                : document.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "First").Element(W + "rPr")?.Element(W + "color");
            color?.SetAttributeValue(W + "val", "000000"); Write(zip, "word/" + active, document);
        }
        await DocumentOutputAssertions.Inspect(bytes.ToArray(), path => { Assert.NotEmpty(ContentExpectations.Check(path, expected, "automatic-color")); Assert.Empty(ContentExpectations.Check(path, expected, "automatic-color-content")); });
    }

    private static void Write(ZipArchive zip, string part, XDocument document) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
}

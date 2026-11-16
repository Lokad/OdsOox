using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class HiddenTextFixture() : SemanticFeatureFixture("hidden-text.odt.xml", "features/hidden-text-expectations.json", ["content", "visibility"]) { }

public sealed class HiddenTextIntentTests(HiddenTextFixture fixture) : IClassFixture<HiddenTextFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("hidden")] [InlineData("visible")] [InlineData("live-main")] [InlineData("live-style")]
    public async Task SchemaValidVisibilityChangesFailIndependentlyOfStoredCharacters(string mutation)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.CopyOutput());
        if (mutation == "live-main") { NativeDocumentMutation.Redirect(stream, "document.xml", "live-document.xml", "officeDocument"); }
        if (mutation == "live-style") { NativeDocumentMutation.Redirect(stream, "styles.xml", "live-styles.xml", "styles"); }
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var part = mutation == "live-main" ? "word/live-document.xml" : "word/document.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            var run = xml.Descendants(W + "r").Single(r => r.Elements(W + "t").Any(t => t.Value.Contains(mutation == "visible" ? "Explicit visible." : "Concealed αβ", StringComparison.Ordinal)));
            var properties = run.Element(W + "rPr") ?? throw new InvalidDataException();
            if (mutation == "live-style")
            {
                properties.Element(W + "vanish")?.Remove();
                const string stylePart = "word/live-styles.xml"; var styles = TextDocumentConversionTests.Read(zip, stylePart);
                var id = (string?)properties.Element(W + "rStyle")?.Attribute(W + "val");
                var definition = styles.Descendants(W + "style").Single(s => (string?)s.Attribute(W + "styleId") == id);
                definition.Element(W + "rPr")?.Element(W + "vanish")?.SetAttributeValue(W + "val", "0"); Write(zip, stylePart, styles);
            }
            else { properties.Element(W + "vanish")?.SetAttributeValue(W + "val", mutation == "visible" ? "1" : "0"); }
            Write(zip, part, xml);
        }
        await DocumentOutputAssertions.Inspect(stream.ToArray(), path =>
        {
            var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/hidden-text-expectations.json");
            Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "visibility"));
        });
    }

    [Fact]
    public Task HiddenTextLossCannotPassTheStoredContentIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/document.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            xml.Descendants(W + "t").Single(t => t.Value.Contains("Concealed αβ", StringComparison.Ordinal)).Value = ""; Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task NativeStyleInheritanceAndAlternateBooleansMeetTheSameVisibilityIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/document.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            var run = xml.Descendants(W + "r").Single(r => r.Elements(W + "t").Any(t => t.Value.Contains("Concealed αβ", StringComparison.Ordinal)));
            run.Element(W + "rPr")?.Element(W + "vanish")?.Remove();
            foreach (var node in xml.Descendants(W + "vanish")) { node.SetAttributeValue(W + "val", (string?)node.Attribute(W + "val") == "1" ? "on" : "off"); }
            Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "visibility"));
    });

    [Fact]
    public async Task VisibilityUsesTheExistingStyleAndParagraphAdmissionLifecycle()
    {
        var prepared = await FeatureFixtureSource.CreateAsync("hidden-text.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(prepared.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

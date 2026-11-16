using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentHyphenationIntentFixture() : SemanticFeatureFixture("hyphenation.odt.xml", "features/hyphenation-expectations.json", ["hyphenation", "content", "ladder"]) { }

public sealed class DocumentHyphenationIntentTests(DocumentHyphenationIntentFixture fixture) : IClassFixture<DocumentHyphenationIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public Task ConsecutiveLineLimitsHaveIntentIndependentOfStoredTextAndParagraphMasks() => fixture.WithCopyAsync((path, expected) =>
    { Assert.Empty(ContentExpectations.Check(path, expected, "ladder")); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "hyphenation")); });

    [Theory]
    [InlineData("value")] [InlineData("remove")] [InlineData("live")]
    public async Task SchemaValidGlobalLimitChangesCannotHideBehindIntactTextAndMasks(string mutation)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.CopyOutput());
        if (mutation == "live") { NativeDocumentMutation.Redirect(stream, "settings.xml", "live-settings.xml", "settings"); }
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var part = mutation == "live" ? "word/live-settings.xml" : "word/settings.xml";
            var xml = TextDocumentConversionTests.Read(zip, part); var limit = xml.Descendants(W + "consecutiveHyphenLimit").Single();
            if (mutation == "remove") { limit.Remove(); } else { limit.SetAttributeValue(W + "val", "1"); }
            Write(zip, part, xml);
        }
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/hyphenation-expectations.json");
        await DocumentOutputAssertions.Inspect(stream.ToArray(), path =>
        { Assert.NotEmpty(ContentExpectations.Check(path, expected, "ladder")); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "hyphenation")); });
    }

    [Fact]
    public Task IndependentHyphenationIntentDoesNotDependOnStoredText() => fixture.WithCopyAsync((path, expected) =>
    { Assert.Empty(ContentExpectations.Check(path, expected, "hyphenation")); Assert.Empty(ContentExpectations.Check(path, expected, "content")); });

    [Theory]
    [InlineData("document")] [InlineData("paragraph")] [InlineData("default")]
    [InlineData("binding")] [InlineData("style")]
    public Task SchemaValidPolicyMutationsFailWhileStoredTextStillPasses(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            if (mutation == "default") { Inherit(zip, [5]); }
            if (mutation == "style") { Inherit(zip, [1, 2]); }
            var part = mutation == "document" ? "word/settings.xml" : mutation is "default" or "style" ? "word/styles.xml" : "word/document.xml";
            var xml = TextDocumentConversionTests.Read(zip, part);
            if (mutation == "document") { xml.Descendants(W + "autoHyphenation").Single().SetAttributeValue(W + "val", "0"); }
            else if (mutation == "default") { xml.Descendants(W + "pPrDefault").Single().Descendants(W + "suppressAutoHyphens").Single().SetAttributeValue(W + "val", "0"); }
            else if (mutation == "style") { foreach (var mask in xml.Descendants(W + "style").Descendants(W + "suppressAutoHyphens")) { mask.SetAttributeValue(W + "val", "1"); } }
            else
            {
                var paragraph = xml.Descendants(W + "p").ElementAt(1); var properties = paragraph.Element(W + "pPr") ?? throw new InvalidDataException();
                if (mutation == "binding")
                {
                    var style = properties.Element(W + "pStyle") ?? throw new InvalidDataException();
                    style.SetAttributeValue(W + "val", xml.Descendants(W + "p").ElementAt(3).Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val")?.Value ?? throw new InvalidDataException());
                    properties.Element(W + "suppressAutoHyphens")?.Remove();
                }
                else { properties.Element(W + "suppressAutoHyphens")?.SetAttributeValue(W + "val", "1"); }
            }
            Write(zip, part, xml);
        }
        Changed(path, expected);
    });

    [Theory]
    [InlineData("document.xml", "officeDocument")]
    [InlineData("styles.xml", "styles")]
    [InlineData("settings.xml", "settings")]
    public Task LiveMainStylesAndSettingsRemainAuthoritativeWithCanonicalCopiesPresent(string original, string kind) => fixture.WithCopyAsync((path, expected) =>
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput());
        if (kind == "styles") { using var zip = new ZipArchive(output, ZipArchiveMode.Update, true); Inherit(zip, [5]); }
        NativeDocumentMutation.Redirect(output, original, "live-" + original, kind);
        File.WriteAllBytes(path, output.ToArray()); Assert.Empty(ContentExpectations.Check(path, expected, "hyphenation"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = "word/live-" + original; var xml = TextDocumentConversionTests.Read(zip, part);
            if (kind == "settings") { xml.Descendants(W + "autoHyphenation").Single().SetAttributeValue(W + "val", "0"); }
            else if (kind == "styles")
            { xml.Descendants(W + "pPrDefault").Single().Descendants(W + "suppressAutoHyphens").Single().SetAttributeValue(W + "val", "0"); }
            else { xml.Descendants(W + "p").ElementAt(1).Descendants(W + "suppressAutoHyphens").Single().SetAttributeValue(W + "val", "1"); }
            Write(zip, part, xml);
        }
        Changed(path, expected);
    });

    [Fact]
    public Task AnEquivalentInheritedNativeMaskKeepsTheSameMeaning() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/document.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            foreach (var paragraph in xml.Descendants(W + "p").Skip(1).Take(4)) { paragraph.Element(W + "pPr")?.Element(W + "suppressAutoHyphens")?.Remove(); }
            Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "hyphenation"));
    });

    private static void Changed(string path, string expected)
    { Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "hyphenation")); Assert.Empty(ContentExpectations.Check(path, expected, "content")); }
    private static void Inherit(ZipArchive zip, IEnumerable<int> indexes)
    {
        const string part = "word/document.xml"; var xml = TextDocumentConversionTests.Read(zip, part); var paragraphs = xml.Descendants(W + "p").ToArray();
        foreach (var index in indexes) { paragraphs[index].Element(W + "pPr")?.Element(W + "suppressAutoHyphens")?.Remove(); }
        Write(zip, part, xml);
    }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

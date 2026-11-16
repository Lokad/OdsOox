using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class RevisionDisplayTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("true", true)] [InlineData("false", false)] [InlineData(" 1 ", true)] [InlineData("\t0\n", false)]
    public async Task AuthoredVisibilityControlsContentAndFormattingWithoutAffectingRecording(string lexical, bool show)
    {
        using var input = Source(lexical, "boolean");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { showRevisionChanges = show })));
            var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.False(history.Tracking);
            Assert.Equal(new[] { "beforeinsertedafter" }, history.AcceptedParagraphs); Assert.Equal(new[] { "beforeafter" }, history.RejectedParagraphs);
            using var zip = ZipFile.OpenRead(path); var view = TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "revisionView").Single();
            Assert.Null(view.Attribute(W + "comments")); Assert.Null(view.Attribute(W + "markup")); Assert.Null(view.Attribute(W + "inkAnnotations"));
        });
    }

    [Theory]
    [InlineData("yes", "boolean")] [InlineData("True", "boolean")] [InlineData("2", "boolean")]
    [InlineData("false", "string")] [InlineData("<c:config-item/>false", "boolean")]
    public async Task MalformedKnownVisibilityFailsUnderBothPolicies(string lexical, string type)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(lexical, type);
            Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        }
    }

    [Fact]
    public async Task DuplicateVisibilityFailsInsteadOfChoosingOneValue()
    {
        using var input = DocumentInsertionTests.Source("<text:p>before</text:p>", "", "false");
        DocumentSettingsTests.AddSettings(input, Group(Item("true", "boolean") + Item("false", "boolean")));
        Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
    }

    [Fact]
    public async Task AnOmittedSourceFlagDoesNotInventAVisibilityOverride()
    {
        using var input = DocumentInsertionTests.Source("<text:p>before</text:p>", "", "false");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); Assert.Empty(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "revisionView"));
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { showRevisionChanges = true })));
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task VisibilityAloneCreatesLinkedSettingsWithoutInventingRecording(bool show)
    {
        using var input = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", "");
        DocumentSettingsTests.AddSettings(input, Group(Item(show ? "true" : "false", "boolean")));
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { showRevisionChanges = show })));
            using var zip = ZipFile.OpenRead(path); Assert.Empty(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "trackRevisions"));
        });
    }

    [Theory]
    [InlineData("settings.odt.xml")] [InlineData("layout-settings.odt.xml")]
    [InlineData("punctuation-settings.odt.xml")] [InlineData("hyphenation.odt.xml")]
    [InlineData("headers.odt.xml")] [InlineData("notes.odt.xml")]
    public async Task VisibilityComposesWithExistingSettingsParts(string fixture)
    {
        var source = await FeatureFixtureSource.CreateAsync(fixture); using var input = new MemoryStream(source.Input.Length * 2); input.Write(source.Input);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            XNamespace c = "urn:oasis:names:tc:opendocument:xmlns:config:1.0", o = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
            var xml = zip.GetEntry("settings.xml") is null
                ? XDocument.Parse("<o:document-settings xmlns:o=\"" + o + "\" xmlns:c=\"" + c + "\" xmlns:app=\"http://openoffice.org/2004/office\" o:version=\"1.3\"><o:settings/></o:document-settings>")
                : TextDocumentConversionTests.Read(zip, "settings.xml");
            var settings = xml.Root?.Element(o + "settings") ?? throw new InvalidDataException();
            xml.Root?.SetAttributeValue(XNamespace.Xmlns + "app", "http://openoffice.org/2004/office");
            var view = settings.Elements(c + "config-item-set").FirstOrDefault(n => ((string?)n.Attribute(c + "name"))?.EndsWith(":view-settings", StringComparison.Ordinal) == true);
            if (view is null) { view = new(c + "config-item-set", new XAttribute(c + "name", "app:view-settings")); settings.Add(view); }
            view.Add(new XElement(c + "config-item", new XAttribute(c + "name", "ShowRedlineChanges"), new XAttribute(c + "type", "boolean"), "false"));
            zip.GetEntry("settings.xml")?.Delete(); using var stream = zip.CreateEntry("settings.xml").Open(); xml.Save(stream);
            var manifest = TextDocumentConversionTests.Read(zip, "META-INF/manifest.xml"); XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            if (!manifest.Descendants(m + "file-entry").Any(n => (string?)n.Attribute(m + "full-path") == "settings.xml"))
            {
                manifest.Root?.Add(new XElement(m + "file-entry", new XAttribute(m + "full-path", "settings.xml"), new XAttribute(m + "media-type", "text/xml")));
                zip.GetEntry("META-INF/manifest.xml")?.Delete(); using var entry = zip.CreateEntry("META-INF/manifest.xml").Open(); manifest.Save(entry);
            }
        }
        input.Position = 0;
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        { Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { showRevisionChanges = false }))); });
    }

    internal static MemoryStream Source(string value, string type)
    {
        var input = DocumentInsertionTests.Source("<text:p>before" + DocumentInsertionTests.Start("i") + "inserted" + DocumentInsertionTests.End("i") + "after</text:p>", DocumentInsertionTests.Definition("i", "Ada", "2026-11-16T12:00:00Z"), "false");
        DocumentSettingsTests.AddSettings(input, Group(Item(value, type))); return input;
    }
    private static string Group(string content) => "<c:config-item-set c:name=\"app:view-settings\">" + content + "</c:config-item-set>";
    private static string Item(string value, string type) => "<c:config-item c:name=\"ShowRedlineChanges\" c:type=\"" + type + "\">" + value + "</c:config-item>";
}

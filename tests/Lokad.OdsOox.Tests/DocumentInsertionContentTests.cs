using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.DocumentInsertionTests;
using static Lokad.OdsOox.Tests.DocumentInsertionBoundaryTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentInsertionContentTests
{
    [Theory]
    [InlineData("settings.odt.xml")] [InlineData("layout-settings.odt.xml")]
    [InlineData("punctuation-settings.odt.xml")] [InlineData("hyphenation.odt.xml")]
    [InlineData("custom-tabs.odt.xml")] [InlineData("headers.odt.xml")] [InlineData("notes.odt.xml")]
    public async Task TrackingComposesWithExistingSettingsPartsAndTheirSchemaOrder(string name)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(name);
        using var input = new MemoryStream(fixture.Input.Length * 2); input.Write(fixture.Input);
        XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0", office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0", dc = "http://purl.org/dc/elements/1.1/";
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "content.xml");
            var body = xml.Descendants(office + "text").Single();
            body.AddFirst(new XElement(text + "tracked-changes", new XAttribute(text + "track-changes", "false"),
                new XElement(text + "changed-region", new XAttribute(XNamespace.Xml + "id", "added"), new XElement(text + "insertion",
                    new XElement(office + "change-info", new XElement(dc + "creator", "Ada"), new XElement(dc + "date", "2026-11-16T12:00:00Z"))))),
                new XElement(text + "p", new XElement(text + "change-start", new XAttribute(text + "change-id", "added")), "new",
                    new XElement(text + "change-end", new XAttribute(text + "change-id", "added"))));
            zip.GetEntry("content.xml")?.Delete(); using var stream = zip.CreateEntry("content.xml").Open(); xml.Save(stream);
        }
        input.Position = 0;
        await DocumentOutputAssertions.Inspect(await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), path =>
        {
            var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.False(history.Tracking);
            Assert.Equal("new", history.AcceptedParagraphs[0]); Assert.Equal("", history.RejectedParagraphs[0]);
            Assert.Equal(history.AcceptedParagraphs.Skip(1), history.RejectedParagraphs.Skip(1));
        });
    }

    [Fact]
    public async Task FieldsImagesBookmarksAndNoteCallsRetainInsertionMembership()
    {
        var note = TextDocumentNoteTests.Note("footnote", "1", "<text:p>note body</text:p>", "");
        var body = "<text:p>before" + Start("i") + "<text:bookmark text:name=\"inside\"/><text:page-number>7</text:page-number>"
            + TextDocumentImageTests.Frame("svg:width=\"30pt\" svg:height=\"18pt\"") + note + End("i") + "after</text:p>";
        using var input = TextDocumentImageTests.ImagePackage(Content(body, Definition("i", "Ada", "2026-11-16T12:00:00Z"), null), TextDocumentImageTests.InlineStyle, "", TextDocumentImageTests.Png, "image/png");
        await DocumentOutputAssertions.Inspect(await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), path =>
        {
            var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(new[] { "before7after" }, history.AcceptedParagraphs); Assert.Equal(new[] { "beforeafter" }, history.RejectedParagraphs);
            foreach (var kind in new[] { "drawing", "footnoteReference", "bookmarkStart", "bookmarkEnd", "field-begin", "field-separate", "field-end" })
            { Assert.Equal("Ada", Assert.Single(Assert.Single(history.Atoms, a => a.Kind == kind).Changes).Author); }
            var pictures = DocumentPictures.Read(path); Assert.Empty(pictures.Errors);
            Assert.Equal(System.Convert.ToHexString(SHA256.HashData(TextDocumentImageTests.Png)), Assert.Single(pictures.Placements).Sha256);
            var navigation = DocumentNavigation.Read(path); Assert.Empty(navigation.Errors); Assert.Equal("inside", Assert.Single(navigation.Bookmarks).Name);
            var footnotes = DocumentRevisionHistory.Read(path, "word/footnotes.xml"); Assert.Empty(footnotes.Errors); Assert.DoesNotContain(footnotes.Atoms, a => a.Changes.Count != 0);
        });
    }

    [Fact]
    public async Task AnInsertionInsideANoteDoesNotTrackItsGeneratedCitation()
    {
        var body = "<text:p>main" + TextDocumentNoteTests.Note("footnote", "*", "<text:p>a" + Start("i") + "b" + End("i") + "c</text:p>", "") + "</text:p>";
        using var input = Source(body, Definition("i", "Ada", "2026-11-16T12:00:00Z"), null);
        await DocumentOutputAssertions.Inspect(await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), path =>
        {
            var note = DocumentRevisionHistory.Read(path, "word/footnotes.xml"); Assert.Empty(note.Errors);
            Assert.Equal(new[] { "", "", "*abc" }, note.AcceptedParagraphs); Assert.Equal(new[] { "", "", "*ac" }, note.RejectedParagraphs);
            Assert.Equal("b", Assert.Single(note.Atoms, a => a.Changes.Count != 0).Text);
            Assert.DoesNotContain(DocumentRevisionHistory.Read(path).Atoms, a => a.Changes.Count != 0);
        });
    }

    [Fact]
    public async Task ASharedDefinitionUsedInACommentStillRequiresLossPermissionForThatOccurrence()
    {
        var body = "<text:p>" + Start("i") + "main" + End("i") + "<office:annotation><text:p>" + Start("i") + "comment" + End("i") + "</text:p></office:annotation></text:p>";
        using var strict = Source(body, Definition("i", "Ada", "2026-11-16T12:00:00Z"), null);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        using var lossy = Source(body, Definition("i", "Ada", "2026-11-16T12:00:00Z"), null); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        { Assert.Equal(new[] { "comment" }, Assert.Single(DocumentAnnotations.Read(path).Annotations).Paragraphs); });
        Assert.NotEmpty(sink.Diagnostics);
    }

    [Fact]
    public async Task LiteralXmlCharactersAndAttributionWhitespaceAreRetained()
    {
        const string author = "  Ada <team> & Zoë 🧮  ";
        using var input = Source("<text:p>" + Start("i") + "literal &amp; text" + End("i") + "</text:p>", Definition("i", author, "2026-11-16T12:00:00Z"), null);
        await DocumentOutputAssertions.Inspect(await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), path =>
        { var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(author, Assert.Single(Assert.Single(history.Atoms, a => a.Changes.Count != 0).Changes).Author); });
    }
}

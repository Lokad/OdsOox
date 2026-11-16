using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentDeletionIntentFixture() : SemanticFeatureFixture("document-deletions.odt.xml", "features/document-deletions-expectations.json", ["history", "content"]) { }

public sealed class DocumentDeletionIntentTests(DocumentDeletionIntentFixture fixture) : IClassFixture<DocumentDeletionIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("author")] [InlineData("date")] [InlineData("tracking")]
    [InlineData("body")] [InlineData("binding")] [InlineData("omission")] [InlineData("bold")]
    public Task SchemaValidHistoryLossFailsWithoutChangingCurrentText(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = mutation == "tracking" ? "word/settings.xml" : "word/document.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            if (mutation == "tracking") { xml.Descendants(W + "trackRevisions").Single().SetAttributeValue(W + "val", "1"); }
            else if (mutation == "binding")
            {
                var paragraph = xml.Descendants(W + "p").First(); var deleted = paragraph.Elements(W + "del").ToArray();
                foreach (var node in deleted) { node.Remove(); } paragraph.Add(deleted);
            }
            else if (mutation == "body") { xml.Descendants(W + "delText").First().Value = "different old text"; }
            else if (mutation == "bold")
            { xml.Descendants(W + "r").First(r => r.Element(W + "delText")?.Value == "bold").Element(W + "rPr")?.Element(W + "b")?.SetAttributeValue(W + "val", "0"); }
            else
            {
                var deleted = xml.Descendants(W + "del").First(n => n.Element(W + "r") is not null);
                if (mutation == "omission") { deleted.Remove(); }
                else { deleted.SetAttributeValue(W + mutation, mutation == "date" ? "2026-11-17T12:34:56Z" : "different author"); }
            }
            Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "history"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task ADeletedParagraphMarkControlsCurrentJoinsIndependentlyOfTheRestoredText() => fixture.WithCopyAsync((path, expected) =>
    {
        var prior = DocumentRevisionHistory.Read(path).RejectedParagraphs;
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
            xml.Descendants(W + "pPr").SelectMany(n => n.Elements(W + "rPr")).SelectMany(n => n.Elements(W + "del")).First().Remove();
            Write(zip, "word/document.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Equal(prior, DocumentRevisionHistory.Read(path).RejectedParagraphs);
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "history"));
    });

    [Theory]
    [InlineData("document.xml", "officeDocument")] [InlineData("settings.xml", "settings")] [InlineData("styles.xml", "styles")]
    public Task LiveRelationshipsSelectHistoryWithCanonicalPartsIntact(string original, string kind) => fixture.WithCopyAsync((path, expected) =>
    {
        using var output = new MemoryStream(fixture.CopyOutput().Length * 2); output.Write(fixture.CopyOutput());
        if (kind == "styles")
        {
            using var zip = new ZipArchive(output, ZipArchiveMode.Update, true); var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
            xml.Descendants(W + "r").First(r => r.Element(W + "delText")?.Value == "bold").Element(W + "rPr")?.Element(W + "b")?.Remove();
            Write(zip, "word/document.xml", xml);
        }
        NativeDocumentMutation.Redirect(output, original, "live-" + original, kind); File.WriteAllBytes(path, output.ToArray());
        Assert.Empty(ContentExpectations.Check(path, expected, "history"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = "word/live-" + original; var xml = TextDocumentConversionTests.Read(zip, part);
            if (kind == "settings") { xml.Descendants(W + "trackRevisions").Single().SetAttributeValue(W + "val", "1"); }
            else if (kind == "officeDocument") { xml.Descendants(W + "del").First().SetAttributeValue(W + "author", "changed live author"); }
            else { foreach (var bold in xml.Descendants(W + "b")) { bold.SetAttributeValue(W + "val", "0"); } }
            Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "history"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public async Task ADeletedFinalMarkExposesTheUnwantedCaretParagraphWithinItsOwnScope()
    {
        foreach (var cell in new[] { false, true })
        {
            const string content = "<text:p>before</text:p><text:change text:change-id=\"d\"/>";
            var body = cell ? "<table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row><table:table-cell>" + content + "</table:table-cell><table:table-cell><text:p>after</text:p></table:table-cell></table:table-row></table:table>" : content;
            using var input = DocumentInsertionTests.Source(body, DocumentDeletionTests.Deletion("<text:p>first</text:p><text:p>last</text:p>"), null);
            await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
            {
                var prior = DocumentRevisionHistory.Read(path).RejectedParagraphs;
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
                    var mark = xml.Descendants(W + "p").First().Element(W + "pPr")?.Element(W + "rPr")?.Element(W + "del") ?? throw new InvalidDataException(); mark.Remove();
                    var last = xml.Descendants(W + "p").Single(p => p.Descendants(W + "delText").Any(t => t.Value == "last"));
                    var properties = last.Element(W + "pPr") ?? throw new InvalidDataException();
                    if (properties.Element(W + "rPr") is not { } run) { run = new(W + "rPr"); properties.Add(run); }
                    run.Add(mark); Write(zip, "word/document.xml", xml);
                }
                Assert.Empty(TargetValidation.Validate(path)); var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors);
                Assert.Equal(prior, history.RejectedParagraphs); Assert.Equal(cell ? new[] { "before", "", "after" } : ["before", ""], history.AcceptedParagraphs);
            });
        }
    }

    [Fact]
    public Task FreshIdentityRenumberingAndEquivalentDeletedRunSplitsKeepHistoryMeaning() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
            foreach (var deleted in xml.Descendants(W + "del")) { deleted.SetAttributeValue(W + "id", 1000 + (int)(deleted.Attribute(W + "id") ?? throw new InvalidDataException())); }
            var original = xml.Descendants(W + "del").First(n => n.Element(W + "r") is not null); var text = original.Descendants(W + "delText").Single().Value; Assert.True(text.Length > 2);
            var first = new XElement(original); var second = new XElement(original); first.Descendants(W + "delText").Single().Value = text[..2]; second.Descendants(W + "delText").Single().Value = text[2..];
            second.SetAttributeValue(W + "id", "200000"); original.ReplaceWith(first, second); Write(zip, "word/document.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "history")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task DeletedContentDoesNotLeakIntoTheCurrentTextIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        Assert.Empty(ContentExpectations.Check(path, expected, "history")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

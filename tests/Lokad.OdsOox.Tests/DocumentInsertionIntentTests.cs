using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentInsertionIntentFixture() : SemanticFeatureFixture("document-insertions.odt.xml", "features/document-insertions-expectations.json", ["history", "content"]) { }

public sealed class DocumentInsertionIntentTests(DocumentInsertionIntentFixture fixture) : IClassFixture<DocumentInsertionIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("author")] [InlineData("date")] [InlineData("membership")]
    [InlineData("paragraph")] [InlineData("paragraph-author")] [InlineData("tracking")]
    public Task SchemaValidHistoryChangesFailWithoutChangingCurrentText(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = mutation == "tracking" ? "word/settings.xml" : "word/document.xml";
            var xml = TextDocumentConversionTests.Read(zip, part);
            if (mutation == "tracking") { xml.Descendants(W + "trackRevisions").Single().SetAttributeValue(W + "val", "0"); }
            else if (mutation is "paragraph" or "paragraph-author")
            {
                var mark = xml.Descendants(W + "pPr").SelectMany(p => p.Elements(W + "rPr")).SelectMany(p => p.Elements(W + "ins")).First();
                if (mutation == "paragraph") { mark.Remove(); } else { mark.SetAttributeValue(W + "author", "different paragraph author"); }
            }
            else
            {
                var insertion = xml.Descendants(W + "ins").First(n => n.Element(W + "r") is not null);
                if (mutation == "membership") { insertion.ReplaceWith(insertion.Nodes().ToArray()); }
                else { insertion.SetAttributeValue(W + mutation, mutation == "date" ? "2026-11-17T12:34:56Z" : "different author"); }
            }
            Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "history"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("document.xml", "officeDocument")]
    [InlineData("settings.xml", "settings")]
    public Task LiveRelationshipsSelectHistoryWithCanonicalPartsIntact(string original, string kind) => fixture.WithCopyAsync((path, expected) =>
    {
        using var output = new MemoryStream(fixture.CopyOutput().Length * 2); output.Write(fixture.CopyOutput());
        NativeDocumentMutation.Redirect(output, original, "live-" + original, kind);
        File.WriteAllBytes(path, output.ToArray()); Assert.Empty(ContentExpectations.Check(path, expected, "history"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = "word/live-" + original; var xml = TextDocumentConversionTests.Read(zip, part);
            if (kind == "settings") { xml.Descendants(W + "trackRevisions").Single().SetAttributeValue(W + "val", "0"); }
            else { xml.Descendants(W + "ins").First().SetAttributeValue(W + "author", "changed live author"); }
            Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "history"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task FreshIdentityRenumberingAndEquivalentRunSplitsKeepHistoryMeaning() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
            foreach (var insertion in xml.Descendants(W + "ins"))
            { insertion.SetAttributeValue(W + "id", 1000 + (int)(insertion.Attribute(W + "id") ?? throw new InvalidDataException())); }
            var original = xml.Descendants(W + "ins").First(n => n.Element(W + "r") is not null);
            var first = new XElement(original); var second = new XElement(original);
            var text = original.Descendants(W + "t").Single().Value; Assert.True(text.Length > 2);
            first.Descendants(W + "t").Single().Value = text[..2]; second.Descendants(W + "t").Single().Value = text[2..];
            second.SetAttributeValue(W + "id", "200000"); original.ReplaceWith(first, second);
            Write(zip, "word/document.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "history"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

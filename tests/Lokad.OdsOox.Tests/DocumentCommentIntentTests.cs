using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentCommentIntentFixture() : SemanticFeatureFixture("document-comments.odt.xml", "features/document-comments-expectations.json", ["comments", "content"]) { }

public sealed class DocumentCommentIntentTests(DocumentCommentIntentFixture fixture) : IClassFixture<DocumentCommentIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public Task RichBodiesKeepTheirOwnNumberingAndExternalRelationships() => fixture.WithCopyAsync((path, _) =>
    {
        var links = DocumentNavigation.Read(path, "word/comments.xml"); Assert.Empty(links.Errors);
        Assert.Equal("https://example.invalid/review", Assert.Single(links.Links).Target);
        Assert.Equal(new[] { "1.", "2." }, DocumentNumbering.Labels(path, "word/comments.xml").Where(label => label is not null));
        Assert.DoesNotContain(DocumentNumbering.Labels(path), label => label is not null);
    });

    [Theory]
    [InlineData("author")] [InlineData("initials")] [InlineData("date")]
    [InlineData("body")] [InlineData("start")] [InlineData("end")]
    [InlineData("point")] [InlineData("binding")] [InlineData("bold")]
    public Task SchemaValidCommentChangesFailWithoutChangingMainText(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = mutation is "start" or "end" or "point" or "binding" ? "word/document.xml" : "word/comments.xml";
            var xml = TextDocumentConversionTests.Read(zip, part);
            if (mutation is "author" or "initials" or "date")
            { xml.Descendants(W + "comment").First().SetAttributeValue(W + mutation, mutation == "date" ? "2026-11-17T12:34:56Z" : "changed"); }
            else if (mutation == "body") { xml.Descendants(W + "t").First().Value = "different body"; }
            else if (mutation == "bold") { xml.Descendants(W + "r").Single(r => TextDocumentConversionTests.Text(r) == "bold").Element(W + "rPr")?.Element(W + "b")?.SetAttributeValue(W + "val", "0"); }
            else if (mutation == "binding")
            {
                var anchors = xml.Descendants(W + "commentReference").Where(n => (string?)n.Attribute(W + "id") is "1" or "2").ToArray();
                Assert.Equal(2, anchors.Length);
                foreach (var anchor in anchors) { anchor.SetAttributeValue(W + "id", (string?)anchor.Attribute(W + "id") == "1" ? "2" : "1"); }
            }
            else
            {
                var marker = mutation == "start" ? xml.Descendants(W + "commentRangeStart").First() : mutation == "end" ? xml.Descendants(W + "commentRangeEnd").First() : xml.Descendants(W + "commentReference").Single(n => (string?)n.Attribute(W + "id") == "1").Parent ?? throw new InvalidDataException();
                var paragraph = marker.Ancestors(W + "p").Single(); marker.Remove(); paragraph.Add(marker);
            }
            Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "comments"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("document.xml", "officeDocument")]
    [InlineData("comments.xml", "comments")]
    [InlineData("styles.xml", "styles")]
    public Task LiveRelationshipsSelectCommentAttachmentsBodiesAndInheritedStyles(string original, string kind) => fixture.WithCopyAsync((path, expected) =>
    {
        using var output = new MemoryStream(fixture.CopyOutput().Length * 2); output.Write(fixture.CopyOutput());
        if (kind == "styles")
        {
            // Express the authored bold through a real style dependency before redirecting it.
            using var zip = new ZipArchive(output, ZipArchiveMode.Update, true);
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml");
            var properties = comments.Descendants(W + "r").Single(r => TextDocumentConversionTests.Text(r) == "bold").Element(W + "rPr") ?? throw new InvalidDataException();
            properties.Element(W + "b")?.Remove(); properties.Element(W + "rStyle")?.Remove();
            properties.AddFirst(new XElement(W + "rStyle", new XAttribute(W + "val", "CommentStrong")));
            Write(zip, "word/comments.xml", comments);
            var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
            styles.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "character"), new XAttribute(W + "styleId", "CommentStrong"),
                new XElement(W + "name", new XAttribute(W + "val", "Comment strong")), new XElement(W + "rPr", new XElement(W + "b"))));
            Write(zip, "word/styles.xml", styles);
        }
        NativeDocumentMutation.Redirect(output, original, "live-" + original, kind);
        File.WriteAllBytes(path, output.ToArray()); Assert.Empty(ContentExpectations.Check(path, expected, "comments"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = "word/live-" + original; var xml = TextDocumentConversionTests.Read(zip, part);
            if (kind == "comments") { xml.Descendants(W + "comment").First().SetAttributeValue(W + "author", "changed"); }
            else if (kind == "officeDocument") { var start = xml.Descendants(W + "commentRangeStart").First(); var paragraph = start.Parent ?? throw new InvalidDataException(); start.Remove(); paragraph.Add(start); }
            else { foreach (var bold in xml.Descendants(W + "b")) { bold.SetAttributeValue(W + "val", "0"); } }
            Write(zip, part, xml);
        }
        foreach (var error in TargetValidation.Validate(path)) { Assert.Fail(error); }
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "comments"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task CoherentIdentityChangesAndBodyOrderingDoNotChangeCommentMeaning() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            foreach (var part in new[] { "word/document.xml", "word/comments.xml" })
            {
                var xml = TextDocumentConversionTests.Read(zip, part);
                foreach (var element in xml.Descendants().Where(n => n.Name.Namespace == W && n.Name.LocalName is "comment" or "commentReference" or "commentRangeStart" or "commentRangeEnd"))
                { element.SetAttributeValue(W + "id", 100 + (int)(element.Attribute(W + "id") ?? throw new InvalidDataException())); }
                if (part == "word/comments.xml" && xml.Root is { } root) { var bodies = root.Elements().Reverse().ToArray(); root.RemoveNodes(); root.Add(bodies); }
                Write(zip, part, xml);
            }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "comments"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

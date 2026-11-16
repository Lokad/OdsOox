using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentListLabelFixture() : SemanticFeatureFixture("list-labels.odt.xml", "features/list-labels-expectations.json", ["content", "labels"]) { }

public sealed class DocumentListLabelIntentTests(DocumentListLabelFixture fixture) : IClassFixture<DocumentListLabelFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static string ExpectationsPath => Path.Combine(AppContext.BaseDirectory, "fixtures/features/list-labels-expectations.json");

    [Theory]
    [InlineData("literal")] [InlineData("placeholder")] [InlineData("format")] [InlineData("start")]
    [InlineData("binding")] [InlineData("live-main")] [InlineData("live-numbering")] [InlineData("live-style")]
    public async Task SchemaValidLabelChangesFailIndependentlyOfStoredText(string mutation)
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput());
        if (mutation == "live-numbering") { NativeDocumentMutation.Redirect(output, "numbering.xml", "live-numbering.xml", "numbering"); }
        if (mutation == "live-main") { NativeDocumentMutation.Redirect(output, "document.xml", "live-document.xml", "officeDocument"); }
        if (mutation == "live-style") { NativeDocumentMutation.Redirect(output, "styles.xml", "live-styles.xml", "styles"); }
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var main = mutation == "live-main" ? "word/live-document.xml" : "word/document.xml";
            var numbers = mutation == "live-numbering" ? "word/live-numbering.xml" : "word/numbering.xml";
            var document = Read(zip, main); var numbering = Read(zip, numbers);
            var paragraph = document.Descendants(W + "p").Single(p => TextDocumentConversionTests.Text(p) == "Parent one");
            if (mutation is "binding" or "live-main")
            { paragraph.Element(W + "pPr")?.Element(W + "numPr")?.Element(W + "numId")?.SetAttributeValue(W + "val", OtherNumber(document)); }
            else if (mutation == "live-style")
            {
                var styles = Read(zip, "word/live-styles.xml");
                var properties = paragraph.Element(W + "pPr") ?? throw new InvalidDataException();
                var native = properties.Element(W + "numPr") ?? throw new InvalidDataException();
                var style = new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", "LiveLabel"),
                    new XElement(W + "name", new XAttribute(W + "val", "LiveLabel")), new XElement(W + "pPr", new XElement(native)));
                styles.Root?.Add(style); native.Remove(); properties.Element(W + "pStyle")?.Remove(); properties.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", "LiveLabel")));
                style.Descendants(W + "numId").Single().SetAttributeValue(W + "val", OtherNumber(document));
                Write(zip, "word/live-styles.xml", styles);
            }
            else
            {
                var level = numbering.Descendants(W + "abstractNum").SelectMany(n => n.Elements(W + "lvl")).First(l => (string?)l.Element(W + "lvlText")?.Attribute(W + "val") == "{%1}");
                if (mutation == "format") { level.Element(W + "numFmt")?.SetAttributeValue(W + "val", "upperRoman"); }
                else if (mutation == "start") { numbering.Descendants(W + "startOverride").First().SetAttributeValue(W + "val", "7"); }
                else { level.Element(W + "lvlText")?.SetAttributeValue(W + "val", mutation == "placeholder" ? "{%2}" : "wrong %1"); }
            }
            Write(zip, main, document); Write(zip, numbers, numbering);
        }
        await DocumentOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, ExpectationsPath, "content"));
            Assert.NotEmpty(ContentExpectations.Check(path, ExpectationsPath, "labels"));
        });
    }

    [Fact]
    public async Task OriginalTextChangesFailOnlyTheContentIntent()
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput());
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var document = Read(zip, "word/document.xml"); document.Descendants(W + "t").First().Value = "changed"; Write(zip, "word/document.xml", document);
        }
        await DocumentOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Assert.NotEmpty(ContentExpectations.Check(path, ExpectationsPath, "content"));
            Assert.Empty(ContentExpectations.Check(path, ExpectationsPath, "labels"));
        });
    }

    [Fact]
    public async Task EquivalentLivePartsAndInheritedNumberingBindingsKeepBothIntents()
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput());
        NativeDocumentMutation.Redirect(output, "numbering.xml", "live-numbering.xml", "numbering");
        NativeDocumentMutation.Redirect(output, "styles.xml", "live-styles.xml", "styles");
        NativeDocumentMutation.Redirect(output, "document.xml", "live-document.xml", "officeDocument");
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var document = Read(zip, "word/live-document.xml"); var styles = Read(zip, "word/live-styles.xml");
            var paragraph = document.Descendants(W + "p").Single(p => TextDocumentConversionTests.Text(p) == "Parent one");
            var properties = paragraph.Element(W + "pPr") ?? throw new InvalidDataException(); var native = properties.Element(W + "numPr") ?? throw new InvalidDataException();
            styles.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", "InheritedLabel"),
                new XElement(W + "name", new XAttribute(W + "val", "InheritedLabel")), new XElement(W + "pPr", new XElement(native))));
            native.Remove(); properties.Element(W + "pStyle")?.Remove(); properties.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", "InheritedLabel")));
            Write(zip, "word/live-document.xml", document); Write(zip, "word/live-styles.xml", styles);
        }
        await DocumentOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, ExpectationsPath, "content"));
            Assert.Empty(ContentExpectations.Check(path, ExpectationsPath, "labels"));
        });
    }

    private static string OtherNumber(XDocument document) => (string?)document.Descendants(W + "p").Single(p => TextDocumentConversionTests.Text(p) == "Local one")
        .Element(W + "pPr")?.Element(W + "numPr")?.Element(W + "numId")?.Attribute(W + "val") ?? throw new InvalidDataException();
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument document) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
}

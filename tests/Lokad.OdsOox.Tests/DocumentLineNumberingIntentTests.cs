using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentLineNumberingIntentFixture() : SemanticFeatureFixture("document-line-numbers.odt.xml", "features/document-line-numbers-expectations.json", ["numbering", "content"]) { }

public sealed class DocumentLineNumberingIntentTests(DocumentLineNumberingIntentFixture fixture) : IClassFixture<DocumentLineNumberingIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public Task ConfigurationAndInclusionMeetIntentIndependentlyOfParagraphText() => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "numbering")));

    [Theory]
    [InlineData("countBy", "5")] [InlineData("distance", "288")]
    [InlineData("restart", "newPage")] [InlineData("start", "4")]
    public Task SchemaValidSectionChangesFailWhileTextRemainsValid(string name, string value) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        { const string part = "word/document.xml"; var document = TextDocumentConversionTests.Read(zip, part); document.Descendants(W + "lnNumType").Last().SetAttributeValue(W + name, value); Write(zip, part, document); }
        Changed(path, expected);
    });

    [Theory]
    [InlineData("font")] [InlineData("size")] [InlineData("color")] [InlineData("theme")]
    public Task VirtualLineNumberFormattingUsesItsLiveCharacterStyle(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        { const string part = "word/styles.xml"; var styles = TextDocumentConversionTests.Read(zip, part); ChangeFont(styles, mutation); Write(zip, part, styles); }
        Changed(path, expected);
    });

    [Fact]
    public Task ChangingTheLiveStylesRelationshipCannotLeaveTheCanonicalStyleAuthoritative() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string replacement = "word/alternate-styles.xml"; var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml"); ChangeFont(styles, "color"); Write(zip, replacement, styles);
            const string rels = "word/_rels/document.xml.rels"; var links = TextDocumentConversionTests.Read(zip, rels); links.Root?.Elements().Single(link => ((string?)link.Attribute("Type"))?.EndsWith("/styles", StringComparison.Ordinal) == true).SetAttributeValue("Target", "alternate-styles.xml"); Write(zip, rels, links);
            const string contentTypes = "[Content_Types].xml"; var types = TextDocumentConversionTests.Read(zip, contentTypes); var original = types.Root?.Elements().Single(item => (string?)item.Attribute("PartName") == "/word/styles.xml") ?? throw new InvalidDataException(); var copy = new XElement(original); copy.SetAttributeValue("PartName", "/" + replacement); types.Root?.Add(copy); Write(zip, contentTypes, types);
        }
        Changed(path, expected);
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task EffectiveParagraphFlagsAndStyleBindingsAffectInclusion(bool binding) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/document.xml"; var document = TextDocumentConversionTests.Read(zip, part); var paragraphs = document.Descendants(W + "p").ToArray(); var properties = paragraphs[1].Element(W + "pPr") ?? throw new InvalidDataException();
            if (binding) { properties.Element(W + "suppressLineNumbers")?.Remove(); properties.Element(W + "pStyle")?.SetAttributeValue(W + "val", paragraphs[3].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val")?.Value ?? throw new InvalidDataException()); }
            else { properties.Element(W + "suppressLineNumbers")?.SetAttributeValue(W + "val", "0"); }
            Write(zip, part, document);
        }
        Changed(path, expected);
    });

    [Fact]
    public Task RemovingThePageBreakFailsNumberingIntentWithoutChangingStoredText() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        { const string part = "word/document.xml"; var document = TextDocumentConversionTests.Read(zip, part); document.Descendants(W + "pageBreakBefore").Single().Remove(); Write(zip, part, document); }
        Changed(path, expected);
    });

    [Fact]
    public Task StoredTextChangesLeaveTheNumberingIntentValid() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        { const string part = "word/document.xml"; var document = TextDocumentConversionTests.Read(zip, part); document.Descendants(W + "t").First().Value = "Changed text"; Write(zip, part, document); }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "numbering")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("paragraph-inheritance")] [InlineData("font-inheritance")] [InlineData("boolean-spelling")]
    [InlineData("role-id")] [InlineData("role-case")] [InlineData("start-zero")]
    public Task EquivalentPropertyInheritanceAndBooleanSpellingsRemainAccepted(string representation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            if (representation is "role-id" or "role-case")
            {
                const string part = "word/styles.xml"; var styles = TextDocumentConversionTests.Read(zip, part); var selected = LineStyle(styles);
                if (representation == "role-id") { selected.SetAttributeValue(W + "styleId", "CounterAlias"); }
                else { selected.Element(W + "name")?.SetAttributeValue(W + "val", "line number"); }
                Write(zip, part, styles);
            }
            else if (representation == "font-inheritance")
            {
                const string part = "word/styles.xml"; var styles = TextDocumentConversionTests.Read(zip, part); var selected = LineStyle(styles); var properties = selected.Element(W + "rPr") ?? throw new InvalidDataException();
                var basis = new XElement(W + "style", new XAttribute(W + "type", "character"), new XAttribute(W + "styleId", "NumberFontBasis"), new XElement(W + "name", new XAttribute(W + "val", "Number font basis")), new XElement(properties)); properties.Remove();
                selected.Add(new XElement(W + "basedOn", new XAttribute(W + "val", "NumberFontBasis"))); styles.Root?.Add(basis); Write(zip, part, styles);
            }
            else
            {
                const string part = "word/document.xml"; var document = TextDocumentConversionTests.Read(zip, part);
                if (representation == "start-zero") { foreach (var section in document.Descendants(W + "lnNumType")) { section.SetAttributeValue(W + "start", "0"); } }
                else if (representation == "paragraph-inheritance") { document.Descendants(W + "p").ElementAt(1).Element(W + "pPr")?.Element(W + "suppressLineNumbers")?.Remove(); }
                else { foreach (var flag in document.Descendants(W + "suppressLineNumbers")) { flag.SetAttributeValue(W + "val", (string?)flag.Attribute(W + "val") == "1" ? "on" : "off"); } }
                Write(zip, part, document);
            }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "numbering")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void Changed(string path, string expected)
    { Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "numbering")); Assert.Empty(ContentExpectations.Check(path, expected, "content")); }
    private static XElement LineStyle(XDocument document) => document.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Line Number");
    private static void ChangeFont(XDocument styles, string mutation)
    {
        var font = LineStyle(styles).Element(W + "rPr") ?? throw new InvalidDataException();
        if (mutation == "theme") { font.Element(W + "rFonts")?.SetAttributeValue(W + "asciiTheme", "minorHAnsi"); }
        else if (mutation == "font") { font.Element(W + "rFonts")?.SetAttributeValue(W + "ascii", "Tahoma"); }
        else { font.Element(W + (mutation == "size" ? "sz" : "color"))?.SetAttributeValue(W + "val", mutation == "size" ? "18" : "FF0000"); }
    }
    private static void Write(ZipArchive zip, string part, XDocument document) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
}

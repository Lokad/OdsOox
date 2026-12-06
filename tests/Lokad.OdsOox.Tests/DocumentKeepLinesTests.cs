using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentKeepLinesTests
{
    private const string Named = """
        <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
        <style:style style:name="Owner" style:family="paragraph">
            <style:paragraph-properties fo:keep-together="always" fo:keep-with-next="auto"
                fo:line-height="18pt" fo:orphans="0" fo:widows="0"/>
        </style:style>
        <style:style style:name="Outside" style:family="paragraph">
            <style:paragraph-properties fo:keep-together="auto"/>
        </style:style>
        """;

    [Fact]
    public async Task BodyParagraphsAndImmediateChildStyleKeepTheNamedOwnerEditable()
    {
        const string body = """
            <text:p text:style-name="Owner">owner</text:p>
            <text:p text:style-name="Child">child</text:p>
            <text:p text:style-name="LocalKeep">fixed</text:p>
            <text:p text:style-name="LocalSplit">reset</text:p>
            <text:h text:style-name="Child" text:outline-level="1">heading</text:h>
            """;
        const string overrides = """
            <style:style style:name="LocalKeep" style:family="paragraph" style:parent-style-name="Outside">
                <style:paragraph-properties fo:keep-together="always"/>
            </style:style>
            <style:style style:name="LocalSplit" style:family="paragraph" style:parent-style-name="Outside">
                <style:paragraph-properties fo:keep-together="auto"/>
            </style:style>
            """;
        using var source = Package(body, overrides, Styles(Named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        Assert.Equal("1", Value(owner, "keepLines"));
        Assert.Null(Value(child, "keepLines"));
        Assert.Equal(Id(owner), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), Value(Paragraph(document, "owner"), "pStyle"));
        Assert.Equal(Id(child), Value(Paragraph(document, "child"), "pStyle"));
        Assert.Null(Value(Paragraph(document, "owner"), "keepLines"));
        var inheriting = Paragraph(document, "child");
        Assert.Null(Value(inheriting, "keepLines"));
        Assert.Equal("0", Value(inheriting, "widowControl"));
        Assert.Equal("0", Value(inheriting, "keepNext"));
        Assert.Equal("1", Value(Paragraph(document, "fixed"), "keepLines"));
        Assert.Equal("0", Value(Paragraph(document, "reset"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(document, "heading"), "keepLines"));
    }

    [Fact]
    public async Task BodyParagraphInheritsKeepLinesThroughAnUnappliedPlainNamedIntermediate()
    {
        const string named = """
            <style:style style:name="Grandchild" style:family="paragraph" style:parent-style-name="Child"/>
            <style:style style:name="Deeper" style:family="paragraph" style:parent-style-name="Grandchild"/>
            """;
        const string body = """
            <text:p text:style-name="Grandchild">grandchild</text:p>
            <text:p text:style-name="Deeper">deeper</text:p>
            """;
        using var source = Package(body, "", Styles(Named + named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var intermediate = Style(styles, "Child");
        var grandchild = Style(styles, "Grandchild");
        var paragraph = Paragraph(document, "grandchild");
        Assert.Equal("1", Value(owner, "keepLines"));
        Assert.Equal(Id(owner), (string?)intermediate.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(intermediate), (string?)grandchild.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(grandchild), Value(paragraph, "pStyle"));
        Assert.Null(Value(intermediate, "keepLines"));
        Assert.Null(Value(grandchild, "keepLines"));
        Assert.Null(Value(paragraph, "keepLines"));
        Assert.Equal("0", Value(paragraph, "widowControl"));
        Assert.Equal("0", Value(paragraph, "keepNext"));
        Assert.Equal("1", Value(Style(styles, "Deeper"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(document, "deeper"), "keepLines"));
    }

    [Theory]
    [InlineData(true, "always", "1")]
    [InlineData(false, "auto", "0")]
    public async Task AuthoredNamedAndAutomaticOverridesKeepTheirOwnBranch(bool named, string setting, string value)
    {
        var local = $"""
            <style:style style:name="Override" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties fo:keep-together="{setting}"/>
            </style:style>
            """;
        using var source = Package(BodyWithOwnerAndChild + """<text:p text:style-name="Override">override</text:p>""",
            named ? "" : local, Styles(named ? Named + local : Named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        Assert.Equal("1", Value(Style(styles, "Child"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(document, "owner"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(document, "child"), "keepLines"));
        Assert.Equal(value, Value(Paragraph(document, "override"), "keepLines"));
    }

    [Theory]
    [InlineData("fo:orphans=\"0\" fo:widows=\"0\"", "fo:orphans=\"2\" fo:widows=\"2\"")]
    [InlineData("fo:keep-with-next=\"auto\"", "fo:keep-with-next=\"always\"")]
    [InlineData("fo:line-height=\"18pt\"", "fo:line-height=\"120%\"")]
    public async Task UnqualifiedPaginationKeepsItsDirectValues(string from, string to)
    {
        using var source = Package(BodyWithOwnerAndChild, "", Styles(Named.Replace(from, to, StringComparison.Ordinal)));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        Assert.Equal("1", Value(Style(Read(zip, "word/styles.xml"), "Child"), "keepLines"));
        var document = Read(zip, "word/document.xml");
        Assert.Equal("1", Value(Paragraph(document, "owner"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(document, "child"), "keepLines"));
    }

    private const string BodyWithOwnerAndChild = """
        <text:p text:style-name="Owner">owner</text:p>
        <text:p text:style-name="Child">child</text:p>
        """;

    private static string Styles(string named) => "<office:styles>" + named + "</office:styles><office:master-styles/>";
    private static XElement Style(XDocument styles, string name) =>
        styles.Root!.Elements(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == name);
    private static XElement Paragraph(XDocument document, string text) =>
        document.Descendants(W + "p").Single(p => p.Descendants(W + "t").Any(t => t.Value == text));
    private static string? Value(XElement node, string key) => (string?)node.Element(W + "pPr")?.Element(W + key)?.Attribute(W + "val");
    private static string? Id(XElement style) => (string?)style.Attribute(W + "styleId");
}

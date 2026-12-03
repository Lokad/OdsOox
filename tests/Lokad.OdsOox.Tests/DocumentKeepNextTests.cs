using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentKeepNextTests
{
    private const string Named = """
        <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
        <style:style style:name="Owner" style:family="paragraph">
            <style:paragraph-properties fo:keep-with-next="always" fo:keep-together="always"/>
        </style:style>
        <style:style style:name="FalseOwner" style:family="paragraph">
            <style:paragraph-properties fo:keep-with-next="auto"/>
        </style:style>
        """;

    [Fact]
    public async Task OrdinaryBodyKeepFollowsTheNamedOwnerAndImmediateChild()
    {
        const string body = """
            <text:p text:style-name="Owner">owner</text:p>
            <text:p text:style-name="Child">child</text:p>
            <text:p text:style-name="Outside">outside</text:p>
            <text:p text:style-name="FalseOwner">false owner</text:p>
            """;
        const string outside = """
            <style:style style:name="Outside" style:family="paragraph" style:parent-style-name="FalseOwner">
                <style:paragraph-properties fo:keep-with-next="always"/>
            </style:style>
            """;
        using var source = Package(body, outside, DocumentStyles(Named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        Assert.Equal("1", Value(owner, "keepNext"));
        Assert.Null(Value(child, "keepNext"));
        Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal((string?)owner.Attribute(W + "styleId"), Value(Paragraph(document, "owner"), "pStyle"));
        Assert.Equal((string?)child.Attribute(W + "styleId"), Value(Paragraph(document, "child"), "pStyle"));
        Assert.Null(Value(Paragraph(document, "owner"), "keepNext"));
        Assert.Null(Value(Paragraph(document, "child"), "keepNext"));
        Assert.Equal("1", Value(Paragraph(document, "child"), "keepLines"));
        Assert.Equal("1", Value(Style(styles, "Outside"), "keepNext"));
        Assert.Equal("1", Value(Paragraph(document, "outside"), "keepNext"));
        Assert.Equal("0", Value(Style(styles, "FalseOwner"), "keepNext"));
        Assert.Equal("0", Value(Paragraph(document, "false owner"), "keepNext"));
    }

    [Theory]
    [InlineData("always", true, "1")]
    [InlineData("auto", false, "0")]
    public async Task AuthoredNamedOrAutomaticDescendantOverridePreservesTheBranch(string keep, bool named, string value)
    {
        const string body = """
            <text:p text:style-name="Owner">owner</text:p>
            <text:p text:style-name="Child">child</text:p>
            <text:p text:style-name="Override">override</text:p>
            """;
        var descendant = $"""
            <style:style style:name="Override" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties fo:keep-with-next="{keep}"/>
            </style:style>
            """;
        using var source = Package(body, named ? "" : descendant, DocumentStyles(named ? descendant + Named : Named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        Assert.Equal("1", Value(Style(styles, "Child"), "keepNext"));
        Assert.Equal("1", Value(Paragraph(document, "owner"), "keepNext"));
        Assert.Equal("1", Value(Paragraph(document, "child"), "keepNext"));
        Assert.Equal(value, Value(Style(styles, "Override"), "keepNext"));
        Assert.Equal(value, Value(Paragraph(document, "override"), "keepNext"));
    }

    [Fact]
    public async Task HeadingAndDeeperNamedChildKeepTheirPreviousDirectValues()
    {
        const string body = """
            <text:h text:style-name="Child" text:outline-level="1">heading</text:h>
            <text:p text:style-name="Grandchild">deep</text:p>
            """;
        const string grandchild = """
            <style:style style:name="Grandchild" style:family="paragraph" style:parent-style-name="Child"/>
            """;
        using var source = Package(body, "", DocumentStyles(grandchild + Named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        Assert.Equal("1", Value(Style(styles, "Child"), "keepNext"));
        Assert.Equal("1", Value(Style(styles, "Grandchild"), "keepNext"));
        Assert.Equal("1", Value(Paragraph(document, "heading"), "keepNext"));
        Assert.Equal("1", Value(Paragraph(document, "deep"), "keepNext"));
    }

    private static string DocumentStyles(string styles) => "<office:styles>" + styles + "</office:styles><office:master-styles/>";

    private static XElement Style(XDocument styles, string name) =>
        styles.Descendants(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == name);

    private static XElement Paragraph(XDocument main, string text) => main.Descendants(W + "p").Single(p => Text(p) == text);

    private static string? Value(XElement node, string key) => (string?)node.Element(W + "pPr")?.Element(W + key)?.Attribute(W + "val");
}

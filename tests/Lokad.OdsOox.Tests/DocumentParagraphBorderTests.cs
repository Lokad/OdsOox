using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentParagraphBorderTests
{
    [Theory]
    [InlineData(null, 870, 175)]
    [InlineData("false", 870, 175)]
    [InlineData("true", 720, null)]
    public async Task BorderDistanceAndTextInsetsFollowTheWriterPolicy(string? invert, int left, int? right)
    {
        const string body = "<text:p text:style-name=\"Frame\">Keep</text:p>";
        const string properties = """
            fo:border-right="0.75pt solid #0000FF" fo:padding-right="8pt"
            fo:padding-left="6pt" fo:border-left="1.5pt solid #D40000" fo:margin-left="36pt"
            """;
        using var input = Package(body, "", "<office:styles>" + Style("Frame", properties) + "</office:styles>");
        if (invert is not null)
        {
            DocumentSettingsTests.AddSettings(input, $"""
                <c:config-item-set c:name="app:configuration-settings">
                    <c:config-item c:name="InvertBorderSpacing" c:type="boolean">{invert}</c:config-item>
                </c:config-item-set>
                """);
        }
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var styles = Read(zip, "word/styles.xml");
        var style = FindStyle(styles, "Frame");
        var paragraph = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        Assert.Equal((string?)style.Attribute(W + "styleId"), (string?)paragraph.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        Assert.Null(paragraph.Element(W + "pPr")?.Element(W + "pBdr"));
        var propertiesNode = style.Element(W + "pPr");
        var borders = propertiesNode?.Element(W + "pBdr");
        AssertBorder(borders, "left", "single", 12, 6, "D40000");
        AssertBorder(borders, "right", "single", 6, 8, "0000FF");
        Assert.Equal(left, (int?)propertiesNode?.Element(W + "ind")?.Attribute(W + "left"));
        Assert.Equal(right, (int?)propertiesNode?.Element(W + "ind")?.Attribute(W + "right"));
    }

    [Fact]
    public async Task InheritedBordersStayInTheParentAndExplicitResetsClearThem()
    {
        const string body = """
            <text:p text:style-name="Child">Inherited</text:p><text:p text:style-name="Reset">Clear</text:p>
            """;
        var styles = Style("Root", "fo:border=\"1pt solid #ABCDEF\" fo:padding=\"4pt\"")
            + Style("Child", "fo:margin-left=\"10pt\"", "Root")
            + Style("Reset", "fo:border=\"none\" fo:padding=\"0pt\"", "Root");
        using var input = Package(body, "", "<office:styles>" + styles + "</office:styles>");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var nativeStyles = Read(zip, "word/styles.xml");
        var parent = FindStyle(nativeStyles, "Root");
        var child = FindStyle(nativeStyles, "Child");
        var reset = FindStyle(nativeStyles, "Reset");
        Assert.Equal((string?)parent.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Null(child.Element(W + "pPr")?.Element(W + "pBdr"));
        Assert.Equal(300, (int?)child.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "left"));
        var sides = Assert.IsType<XElement>(reset.Element(W + "pPr")?.Element(W + "pBdr")).Elements();
        Assert.Equal(new[] { "top", "left", "bottom", "right" }, sides.Select(side => side.Name.LocalName));
        Assert.All(sides, side => Assert.Equal("nil", (string?)side.Attribute(W + "val")));
        Assert.Equal(0, (int?)reset.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "left"));
        Assert.Equal(new[] { "Inherited", "Clear" }, Read(zip, "word/document.xml").Descendants(W + "p").Select(Text));
    }

    [Fact]
    public async Task NeutralDeclarationsProduceTheSamePackageAsAnEmptyStyle()
    {
        const string body = "<text:p text:style-name=\"Frame\">Keep</text:p>";
        using var baseline = Package(body, Style("Frame", ""), "");
        using var reset = Package(body, Style("Frame", "fo:border=\"none\" fo:padding=\"0.00in\" style:shadow=\"none\" style:join-border=\"false\""), "");
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(reset));
    }

    [Fact]
    public async Task SeparateBorderEdgesRequireLossPermissionAndKeepAVisibleInnerEdge()
    {
        const string body = "<text:p text:style-name=\"Frame\">First</text:p><text:p text:style-name=\"Frame\">Second</text:p>";
        var declaration = Style("Frame", "fo:border=\"1pt solid #123456\" fo:padding=\"3pt\" style:join-border=\"false\"");
        using var input = Package(body, declaration, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("inner edge", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var borders = FindStyle(Read(zip, "word/styles.xml"), "Frame").Element(W + "pPr")?.Element(W + "pBdr");
        AssertBorder(borders, "between", "single", 8, null, "123456");
        Assert.Equal(new[] { "First", "Second" }, Read(zip, "word/document.xml").Descendants(W + "p").Select(Text));
    }

    private static string Style(string name, string properties, string? parent = null)
        => $"<style:style style:name=\"{name}\" style:family=\"paragraph\""
            + (parent is null ? "" : $" style:parent-style-name=\"{parent}\"")
            + $"><style:paragraph-properties {properties}/></style:style>";

    private static XElement FindStyle(XDocument styles, string name)
        => Assert.Single(styles.Descendants(W + "style"), style => (string?)style.Element(W + "name")?.Attribute(W + "val") == name);

    private static void AssertBorder(XElement? borders, string side, string style, int size, int? space, string color)
    {
        var border = Assert.IsType<XElement>(borders?.Element(W + side));
        Assert.Equal(style, (string?)border.Attribute(W + "val"));
        Assert.Equal(size, (int?)border.Attribute(W + "sz"));
        Assert.Equal(space, (int?)border.Attribute(W + "space"));
        Assert.Equal(color, (string?)border.Attribute(W + "color"));
    }
}

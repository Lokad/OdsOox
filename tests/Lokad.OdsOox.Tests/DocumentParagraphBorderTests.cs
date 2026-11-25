using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentParagraphBorderTests
{
    private const string Box = "fo:border=\"1pt solid #145ABC\" fo:padding=\"3pt\"";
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

    [Theory]
    [InlineData("false", false, 560, 580)]
    [InlineData("true", false, 480, 480)]
    [InlineData("false", true, 580, 560)]
    [InlineData("true", true, 480, 480)]
    public async Task AnEditableShadowUsesThePhysicalRightInset(string invert, bool rightToLeft, int left, int right)
    {
        const string body = "<text:p text:style-name=\"Frame\">Keep</text:p>";
        var properties = Box + " fo:margin-left=\"24pt\" fo:margin-right=\"24pt\" style:shadow=\"#000000 1pt 1pt\"";
        if (rightToLeft) { properties += " style:writing-mode=\"rl-tb\""; }
        using var input = Package(body, "", "<office:styles>" + Style("Frame", properties) + "</office:styles>");
        DocumentSettingsTests.AddSettings(input, $"""
            <c:config-item-set c:name="app:configuration-settings">
                <c:config-item c:name="InvertBorderSpacing" c:type="boolean">{invert}</c:config-item>
            </c:config-item-set>
            """);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var native = FindStyle(Read(zip, "word/styles.xml"), "Frame").Element(W + "pPr");
        Assert.Equal(left, (int?)native?.Element(W + "ind")?.Attribute(W + "left"));
        Assert.Equal(right, (int?)native?.Element(W + "ind")?.Attribute(W + "right"));
        var borders = native?.Element(W + "pBdr");
        Assert.Equal(new[] { "bottom", "right" }, borders?.Elements().Where(edge => (string?)edge.Attribute(W + "shadow") == "1")
            .Select(edge => edge.Name.LocalName));
        var paragraph = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        Assert.Equal("Keep", Text(paragraph));
        Assert.Null(paragraph.Element(W + "pPr")?.Element(W + "pBdr"));
    }

    [Fact]
    public async Task AnInheritedShadowCanBeClearedWithoutRemovingItsBorder()
    {
        const string body = """
            <text:p text:style-name="Inherit">Inherit</text:p><text:p text:style-name="Clear">Clear</text:p>
            """;
        var styles = Style("Frame", Box + " style:shadow=\"#000 1pt 1pt\"")
            + Style("Inherit", "", "Frame") + Style("Clear", "style:shadow=\"none\"", "Frame");
        using var input = Package(body, "", "<office:styles>" + styles + "</office:styles>");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var native = Read(zip, "word/styles.xml");
        Assert.Null(FindStyle(native, "Inherit").Element(W + "pPr")?.Element(W + "pBdr"));
        var clear = FindStyle(native, "Clear").Element(W + "pPr");
        Assert.Equal(80, (int?)clear?.Element(W + "ind")?.Attribute(W + "right"));
        var borders = clear?.Element(W + "pBdr");
        AssertBorder(borders, "bottom", "single", 8, 3, "145ABC");
        AssertBorder(borders, "right", "single", 8, 3, "145ABC");
        Assert.Equal(new[] { "0", "0" }, borders?.Elements().Select(edge => (string?)edge.Attribute(W + "shadow")));
    }

    [Theory]
    [InlineData("1", "#FF0000 1pt 1pt", "four single-line borders", null)]
    [InlineData("1", "#000000 -1pt 1pt", "four single-line borders", null)]
    [InlineData("2", "#000000 2pt 2pt", "editing API rounds", "1")]
    public async Task UnmappedShadowGeometryAndEditorRoundingRequireLossPermission(string width, string shadow, string diagnostic, string? flag)
    {
        const string body = "<text:p text:style-name=\"Frame\">Keep</text:p>";
        using var input = Package(body, Style("Frame", $"fo:border=\"{width}pt solid #145ABC\" style:shadow=\"{shadow}\""), "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(diagnostic, error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var border = FindStyle(Read(zip, "word/styles.xml"), "Frame").Element(W + "pPr")?.Element(W + "pBdr");
        Assert.Equal(flag, (string?)border?.Element(W + "right")?.Attribute(W + "shadow"));
        Assert.Equal(width == "2" ? 16 : 8, (int?)border?.Element(W + "right")?.Attribute(W + "sz"));
        Assert.Equal("Keep", Text(Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"))));
    }

    [Theory]
    [InlineData("1pt 1pt 1pt", "double", 8, 120)]
    [InlineData("0.75pt 0.75pt 2pt", "thinThickSmallGap", 16, 130)]
    [InlineData("2pt 0.75pt 0.75pt", "thickThinSmallGap", 16, 130)]
    [InlineData("1pt 1pt 2pt", "thinThickMediumGap", 16, 140)]
    [InlineData("2pt 1pt 1pt", "thickThinMediumGap", 16, 140)]
    [InlineData("0.75pt 2pt 1.5pt", "thinThickLargeGap", 16, 145)]
    [InlineData("1.5pt 2pt 0.75pt", "thickThinLargeGap", 16, 145)]
    public async Task ExplicitDoubleWidthsChooseTheNativePresetAndTextInset(string widths, string preset, int size, int inset)
    {
        const string body = "<text:p text:style-name=\"Frame\">Keep</text:p>";
        using var input = Package(body, "", "<office:styles>" + Style("Frame",
            $"fo:border=\"60pt double #145ABC\" fo:padding=\"3pt\" style:border-line-width=\"{widths}\"") + "</office:styles>");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var properties = FindStyle(Read(zip, "word/styles.xml"), "Frame").Element(W + "pPr");
        var borders = properties?.Element(W + "pBdr");
        Assert.Equal(inset, (int?)properties?.Element(W + "ind")?.Attribute(W + "left"));
        Assert.Equal(inset, (int?)properties?.Element(W + "ind")?.Attribute(W + "right"));
        foreach (var edge in new[] { "top", "left", "bottom", "right" }) { AssertBorder(borders, edge, preset, size, 3, "145ABC"); }
    }

    [Fact]
    public async Task SideWidthsOverrideTheShorthandRegardlessOfAttributeOrder()
    {
        const string body = "<text:p text:style-name=\"Frame\">Keep</text:p>";
        const string declaration = """
            style:border-line-width-left="2pt .75pt .75pt" fo:border="3pt double #145ABC"
            style:border-line-width="1pt 1pt 1pt"
            """;
        using var input = Package(body, Style("Frame", declaration), "");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var native = FindStyle(Read(zip, "word/styles.xml"), "Frame").Element(W + "pPr");
        AssertBorder(native?.Element(W + "pBdr"), "left", "thickThinSmallGap", 16, 0, "145ABC");
        AssertBorder(native?.Element(W + "pBdr"), "top", "double", 8, 0, "145ABC");
        Assert.Equal(70, (int?)native?.Element(W + "ind")?.Attribute(W + "left"));
        Assert.Equal(60, (int?)native?.Element(W + "ind")?.Attribute(W + "right"));
    }

    [Fact]
    public async Task DoubleWidthsAreInactiveOnASolidBorder()
    {
        const string body = "<text:p text:style-name=\"Frame\">Keep</text:p>";
        using var plain = Package(body, Style("Frame", Box), "");
        using var inactive = Package(body, Style("Frame", Box + " style:border-line-width=\"1px 2px 1px\""), "");
        Assert.Equal(await ConvertBytes(plain), await ConvertBytes(inactive));
    }

    [Fact]
    public async Task PixelComponentsKeepTheGenericDoubleBorderWithADiagnostic()
    {
        const string body = "<text:p text:style-name=\"Frame\">Keep</text:p>";
        const string border = "fo:border=\"3pt double #145ABC\"";
        using var baseline = Package(body, Style("Frame", border), "");
        using var input = Package(body, Style("Frame", border + " style:border-line-width=\"1px 2px 1px\""), "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("Pixel-based", failure.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        sink.Diagnostics.Clear();
        Assert.Equal(await ConvertBytes(baseline), await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(failure.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Fact]
    public async Task AnUnmatchedDoubleBorderKeepsItsAuthoredTextInsetAndAnEditableBorder()
    {
        const string body = "<text:p text:style-name=\"Frame\">Keep</text:p>";
        using var input = Package(body, Style("Frame", "fo:border=\"6pt double #145ABC\" fo:padding=\"3pt\" style:border-line-width=\"1pt 2pt 1pt\""), "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("content.xml", failure.Diagnostic.Part);
        Assert.Contains("no matching native Word preset", failure.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(failure.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var native = FindStyle(Read(zip, "word/styles.xml"), "Frame").Element(W + "pPr");
        AssertBorder(native?.Element(W + "pBdr"), "left", "double", 11, 3, "145ABC");
        Assert.Equal(140, (int?)native?.Element(W + "ind")?.Attribute(W + "left"));
        Assert.Equal("Keep", Text(Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"))));
    }

    [Theory]
    [InlineData("1pt 1pt")]
    [InlineData("1pt 0pt 1pt")]
    public async Task DoubleBorderWidthsRequireThreePositiveComponents(string widths)
    {
        using var input = Package("<text:p text:style-name=\"Frame\">Keep</text:p>",
            Style("Frame", $"fo:border=\"3pt double #145ABC\" style:border-line-width=\"{widths}\""), "");
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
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

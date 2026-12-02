using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentDynamicWrappingSettingsTests
{
    private const string Setting = "SurroundTextWrapSmall";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    [Theory]
    [InlineData("", "wrapSquare", "bothSides")]
    [InlineData(" style:wrap=\"right\"", "wrapSquare", "right")]
    [InlineData(" style:wrap=\"run-through\"", "wrapNone", null)]
    public async Task UnlimitedParagraphWrappingKeepsTheNativeWrappingMode(string wrap, string element, string? side)
    {
        var body = Place("paragraph", 116, 10, false) + "<text:p>Following paragraph</text:p>";
        using var baseline = Package(body, GraphicProperties(wrap), "");
        using var input = Package(body, GraphicProperties(wrap + " style:number-wrapped-paragraphs=\"no-limit\""), "");
        var output = await ConvertBytes(input);
        Assert.Equal(await ConvertBytes(baseline), output);

        using var zip = new ZipArchive(new MemoryStream(output), ZipArchiveMode.Read);
        var anchor = Assert.Single(Read(zip, "word/document.xml").Descendants(Wp + "anchor"));
        var nativeWrap = Assert.Single(anchor.Elements(), child => child.Name.LocalName.StartsWith("wrap", StringComparison.Ordinal));
        Assert.Equal(Wp + element, nativeWrap.Name);
        Assert.Equal(side, (string?)nativeWrap.Attribute("wrapText"));
    }

    [Fact]
    public async Task InheritedUnlimitedWrappingKeepsTheNamedParentWrap()
    {
        const string child = """
            <style:style style:name="Square" style:parent-style-name="Parent" style:family="graphic"/>
            """;
        const string parent = """
            <office:styles><style:style style:name="Parent" style:family="graphic">
              <style:graphic-properties draw:fill="solid" draw:fill-color="#993399" draw:stroke="none" style:wrap="left" LIMIT/>
            </style:style></office:styles>
            """;
        var body = Place("paragraph", 116, 10, false);
        using var baseline = Package(body, child, parent.Replace("LIMIT", "", StringComparison.Ordinal));
        using var input = Package(body, child, parent.Replace("LIMIT", "style:number-wrapped-paragraphs=\"no-limit\"", StringComparison.Ordinal));
        var output = await ConvertBytes(input);
        Assert.Equal(await ConvertBytes(baseline), output);
        using var zip = new ZipArchive(new MemoryStream(output), ZipArchiveMode.Read);
        var wrap = Assert.Single(Read(zip, "word/document.xml").Descendants(Wp + "wrapSquare"));
        Assert.Equal("left", (string?)wrap.Attribute("wrapText"));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    public async Task FiniteParagraphWrappingRequiresLossPermission(string limit)
    {
        var body = Place("paragraph", 116, 10, false);
        const string wrap = "style:wrap=\"parallel\"";
        using var baseline = Package(body, GraphicProperties(wrap), "");
        using var input = Package(body, GraphicProperties($"{wrap} style:number-wrapped-paragraphs=\"{limit}\""), "");
        var strict = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("content.xml", strict.Diagnostic.Part);
        Assert.Contains("number-wrapped-paragraphs", strict.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var sink = new DiagnosticSink();
        Assert.Equal(await ConvertBytes(baseline), await Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(strict.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData("paragraph", "parallel", "false")]
    [InlineData("paragraph", "parallel", " &#x9;1 ")]
    [InlineData("as-char", "dynamic", "true")]
    [InlineData("", "dynamic", "0")]
    public async Task InactiveDynamicWrapThresholdLeavesThePackageByteIdentical(string anchor, string wrap, string flag)
    {
        var body = anchor.Length == 0 ? "<text:p>Text</text:p>" : Place(anchor, 0, 0, false);
        using var baseline = Source(body, wrap, "", false);
        using var input = Source(body, wrap, Item(Setting, "boolean", flag), false);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(input));
    }

    [Theory]
    [InlineData(false, "false")]
    [InlineData(true, "true")]
    public async Task DynamicWrapStillRequiresLossPermission(bool image, string flag)
    {
        var body = image
            ? "<text:p>Text <draw:frame draw:style-name=\"Square\" text:anchor-type=\"paragraph\" svg:width=\"40pt\" svg:height=\"54pt\">"
                + "<draw:image xlink:href=\"Pictures/image.png\" xlink:type=\"simple\"/></draw:frame></text:p>"
            : Place("paragraph", 116, 10, false);
        using var baseline = Source(body, "parallel", "", image);
        using var input = Source(body, "dynamic", Item(Setting, "boolean", flag), image);
        var strict = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("content.xml", strict.Diagnostic.Part);
        Assert.Contains("wrapping behavior uses square wrapping", strict.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var sink = new DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(strict.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal(await ConvertBytes(baseline), output);
        using var zip = new ZipArchive(new MemoryStream(output), ZipArchiveMode.Read);
        var wrap = Assert.Single(Read(zip, "word/document.xml").Descendants(Wp + "wrapSquare"));
        Assert.Equal("bothSides", (string?)wrap.Attribute("wrapText"));
    }

    [Theory]
    [InlineData("string", "true", false)]
    [InlineData("boolean", "on", false)]
    [InlineData("boolean", "true", true)]
    public async Task DynamicWrapThresholdRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        var settings = Item(Setting, type, value) + (duplicate ? Item(Setting, "boolean", "false") : "");
        using var input = Source("<text:p>Text</text:p>", "parallel", settings, false);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    [Theory]
    [InlineData("parallel", ".25cm", true)]
    [InlineData("biggest", "2px", false)]
    [InlineData(null, "1234567890123456789012345678901234567890in", false)]
    public async Task InactiveWrapThresholdLengthLeavesThePackageByteIdentical(string? wrap, string length, bool thresholdFirst)
    {
        var body = Place("paragraph", 116, 10, false);
        var wrapAttribute = wrap is null ? "" : "style:wrap=\"" + wrap + "\"";
        var threshold = "style:wrap-dynamic-threshold=\"" + length + "\"";
        var attributes = thresholdFirst ? threshold + " " + wrapAttribute : wrapAttribute + " " + threshold;
        using var baseline = Package(body, GraphicProperties(wrapAttribute), "");
        using var input = Package(body, GraphicProperties(attributes), "");
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(input));
    }

    [Fact]
    public async Task FixedChildWrapSupersedesAParentDynamicThreshold()
    {
        const string child = """
            <style:style style:name="Square" style:parent-style-name="Parent" style:family="graphic">
              <style:graphic-properties style:wrap="right"/>
            </style:style>
            """;
        const string parent = """
            <office:styles><style:style style:name="Parent" style:family="graphic">
              <style:graphic-properties draw:fill="solid" draw:fill-color="#993399" draw:stroke="none" style:wrap="dynamic" THRESHOLD/>
            </style:style></office:styles>
            """;
        var content = Place("paragraph", 116, 10, false);
        using var baseline = Package(content, child, parent.Replace("THRESHOLD", "", StringComparison.Ordinal));
        using var input = Package(content, child, parent.Replace("THRESHOLD", "style:wrap-dynamic-threshold=\"12pt\"", StringComparison.Ordinal));
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(input));
    }

    [Theory]
    [InlineData("as-char", false)]
    [InlineData("paragraph", true)]
    public async Task DynamicWrapThresholdLengthUsesTheExistingDrawingLossBoundary(string anchor, bool wraps)
    {
        var body = Place(anchor, 0, 0, false);
        const string dynamicWrap = "style:wrap=\"dynamic\"";
        using var baseline = Package(body, GraphicProperties(dynamicWrap), "");
        using var input = Package(body, GraphicProperties(dynamicWrap + " style:wrap-dynamic-threshold=\"100pt\""), "");
        if (!wraps)
        {
            Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(input));
            return;
        }

        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("wrapping behavior uses square wrapping", error.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var expected = new DiagnosticSink();
        var actual = new DiagnosticSink();
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.AllowLossy, expected),
            await Convert(input, UnsupportedContentHandling.AllowLossy, actual));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(actual.Diagnostics));
        Assert.Equal(expected.Diagnostics, actual.Diagnostics);
    }

    [Theory]
    [InlineData("")]
    [InlineData("+1pt")]
    [InlineData("-1pt")]
    [InlineData("1em")]
    [InlineData("1e2pt")]
    public async Task InactiveWrapThresholdLengthStillRequiresSchemaSyntax(string value)
    {
        using var input = Package("<text:p>Text</text:p>", GraphicProperties(
            "style:wrap=\"parallel\" style:wrap-dynamic-threshold=\"" + value + "\""), "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("non-negative length", error.Diagnostic.Message, StringComparison.Ordinal);
    }

    private static MemoryStream Source(string body, string wrap, string setting, bool image)
    {
        var properties = "style:wrap=\"" + wrap + "\"";
        var source = image ? TextDocumentImageTests.ImagePackage(body, "<style:style style:name=\"Square\" style:family=\"graphic\">"
            + "<style:graphic-properties " + properties + "/></style:style>", "", TextDocumentImageTests.Png, "image/png")
            : Package(body, GraphicProperties(properties), "");
        AddSettings(source, Group("configuration-settings", Item("DoNotCaptureDrawObjsOnPage", "boolean", "true")
            + Item("UseFormerObjectPositioning", "boolean", "false") + setting));
        return source;
    }
}

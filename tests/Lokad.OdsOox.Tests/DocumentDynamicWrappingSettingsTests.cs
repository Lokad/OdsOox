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

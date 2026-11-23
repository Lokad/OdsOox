using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentInlineFrameClippingTests
{
    private const string Setting = "ClipAsCharacterAnchoredWriterFlyFrames";
    private const string Inline = " text:anchor-type=\"as-char\"";
    private const string HeightSetting = "MsWordCompMinLineHeightByFly";

    [Theory]
    [InlineData("disabled-frame", "false")]
    [InlineData("text", "true")]
    [InlineData("inline-shape", "true")]
    [InlineData("floating-frame", "true")]
    public async Task InactiveClippingPreservesStrictOutput(string content, string flag)
    {
        var body = content switch
        {
            "disabled-frame" => Frame(Inline),
            "inline-shape" => Place("as-char", 0, 0, false),
            "floating-frame" => Frame(" text:anchor-type=\"paragraph\""),
            _ => "<text:p>Plain text</text:p>"
        };
        using var baseline = Source(body, GraphicProperties(""), "", "");
        using var authored = Source(body, GraphicProperties(""), "", Item(Setting, "boolean", flag));
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(authored));
    }

    [Theory]
    [InlineData(false, "word/document.xml")]
    [InlineData(true, "word/header1.xml")]
    public async Task PossibleClippingRequiresPermissionAndPreservesFrameWidth(bool header, string part)
    {
        var body = header ? "<text:p text:style-name=\"A\">Body</text:p>" : Frame(Inline);
        var graphics = header ? TextDocumentHeaderFooterTests.BodyStyles + GraphicProperties("text:anchor-type=\"paragraph\"") : GraphicProperties("");
        var named = header ? TextDocumentHeaderFooterTests.Styles("<style:header>" + Frame("") + "</style:header>",
            GraphicProperties("text:anchor-type=\"as-char\""), "") : "";
        using var baseline = Source(body, graphics, named, "");
        using var authored = Source(body, graphics, named, Item(Setting, "boolean", "true"));

        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(authored));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting, error.Diagnostic.Message, StringComparison.Ordinal);

        authored.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(authored, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal(await ConvertBytes(baseline), output);
        using var stream = new MemoryStream(output);
        using var package = new ZipArchive(stream);
        using var xml = Assert.IsAssignableFrom<ZipArchiveEntry>(package.GetEntry(part)).Open();
        XNamespace wordDrawing = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        var drawing = Assert.Single(XDocument.Load(xml).Descendants(wordDrawing + "inline"));
        Assert.Equal((510 * 12700).ToString(CultureInfo.InvariantCulture), (string?)drawing.Element(wordDrawing + "extent")?.Attribute("cx"));
    }

    [Fact]
    public async Task AnEarlierInlineShapeDoesNotHideLaterFrameClipping()
    {
        using var source = Source(Place("as-char", 0, 0, false) + Frame(Inline), GraphicProperties(""), "",
            Item(Setting, "boolean", "true") + Item(HeightSetting, "boolean", "true"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Collection(sink.Diagnostics,
            diagnostic => Assert.Contains(HeightSetting, diagnostic.Message, StringComparison.Ordinal),
            diagnostic => Assert.Contains(Setting, diagnostic.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData(" text:anchor-type=\"paragraph\"", "text:anchor-type=\"as-char\"")]
    public async Task AStyleCanImportAsAWriterInlineFrame(string anchor, string positioning)
    {
        using var source = Source(Frame(anchor), GraphicProperties(positioning), "", Item(Setting, "boolean", "true"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting, error.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("string", "false")]
    [InlineData("boolean", "off")]
    public async Task InactiveClippingStillRequiresAValidBoolean(string type, string value)
    {
        using var source = Source("<text:p/>", "", "", Item(Setting, type, value));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static string Frame(string anchor) => $"""
        <text:p><draw:frame draw:style-name="Square"{anchor} svg:width="510pt" svg:height="22pt">
          <draw:text-box><text:p>Frame text</text:p></draw:text-box>
        </draw:frame></text:p>
        """;

    private static MemoryStream Source(string body, string styles, string named, string flags)
    {
        var source = Package(body, styles, named);
        AddSettings(source, Group("configuration-settings", Item("DoNotCaptureDrawObjsOnPage", "boolean", "true")
            + Item("UseFormerObjectPositioning", "boolean", "false") + flags));
        return source;
    }
}

using System.Security.Cryptography;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentImageTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentFloatingPictureClippingTests
{
    private const string Setting = "ClippedPictures";
    private const string InlineAnchor = "text:anchor-type=\"as-char\"";
    private const string FloatingAnchor = "text:anchor-type=\"paragraph\"";
    private const string Position = "style:horizontal-rel=\"page\" style:vertical-rel=\"page\" style:wrap=\"run-through\"";
    // Two 4 by 2 frames with different colors, in a valid PNG container.
    private static readonly byte[] AnimatedPng = System.Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAQAAAACCAIAAADwyuo0AAAACGFjVEwAAAACAAAAAPONk3AAAAAaZmNUTAAAAAAAAAAEAAAAAgAAAAAAAAAAAHgD6AAAOZn+jQAAABBJREFUeJxj/M+AAExIbAYAGTUBAxsvSxIAAAAaZmNUTAAAAAEAAAAEAAAAAgAAAAAAAAAAAHgD6AAAouoUWQAAABhmZEFUAAAAAnicY2Rg+M8AA0xwFgMDAwAXNwEDtbmVDQAAAABJRU5ErkJggg==");

    [Theory]
    [InlineData("unused", "true")]
    [InlineData("still-png", "true")]
    [InlineData("still-jpeg", "false")]
    [InlineData("inline-animation", "false")]
    public async Task InactivePolicyPreservesStrictOutput(string subject, string flag)
    {
        var body = subject switch
        {
            "unused" => "<text:p>Unused picture asset</text:p>",
            "inline-animation" => Picture(InlineAnchor),
            _ => Picture(FloatingAnchor)
        };
        var media = subject == "still-jpeg" ? "image/jpeg" : "image/png";
        var payload = subject == "still-jpeg" ? Jpeg : subject == "still-png" ? Png : AnimatedPng;
        var style = subject == "inline-animation" ? InlineStyle : GraphicStyle(Position);
        using var control = Source(body, style, "", payload, media, "");
        using var configured = Source(body, style, "", payload, media, Item(Setting, "boolean", flag));
        Assert.Equal(await ConvertBytes(control), await ConvertBytes(configured));
    }

    [Theory]
    [InlineData(false, "false")]
    [InlineData(true, "true")]
    public async Task AFreeAnimatedPictureRequiresPermissionAndKeepsItsData(bool header, string flag)
    {
        var body = header ? "<text:p text:style-name=\"A\">Body</text:p>" : Picture(FloatingAnchor);
        var styles = header ? TextDocumentHeaderFooterTests.BodyStyles : GraphicStyle(Position);
        var named = header ? TextDocumentHeaderFooterTests.Styles("<style:header>" + Picture(FloatingAnchor) + "</style:header>",
            GraphicStyle(Position), "") : "";
        using var control = Source(body, styles, named, AnimatedPng, "image/png", "");
        using var configured = Source(body, styles, named, AnimatedPng, "image/png", Item(Setting, "boolean", flag));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(configured));
        AssertClippingError(error);

        configured.Position = 0;
        var sink = new DiagnosticSink();
        var output = await Convert(configured, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal(await ConvertBytes(control), output);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var actual = DocumentPictures.Read(path, header ? "word/header1.xml" : "word/document.xml");
            Assert.Empty(actual.Errors);
            var picture = Assert.Single(actual.Placements);
            Assert.False(picture.Inline);
            Assert.Equal(510 * 12700, picture.Width);
            Assert.Equal(System.Convert.ToHexString(SHA256.HashData(AnimatedPng)), picture.Sha256, ignoreCase: true);
        });
    }

    [Fact]
    public async Task AnAutomaticFloatingAnchorCanOverrideAnInlineElementAnchorInWriter()
    {
        var style = GraphicStyle(FloatingAnchor);
        using var source = Source(Picture(InlineAnchor), style, "", AnimatedPng, "image/png", Item(Setting, "boolean", "true"));
        AssertClippingError(await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source)));
    }

    [Fact]
    public async Task AnUnrepresentedFloatingPictureRetainsItsClippingDiagnostic()
    {
        var body = Picture(FloatingAnchor).Replace("Pictures/image.png", "https://example.invalid/picture.png", StringComparison.Ordinal);
        using var source = Source(body, GraphicStyle(Position), "", Png, "image/png", Item(Setting, "boolean", "true"));
        var sink = new DiagnosticSink();
        await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == "content.xml" && diagnostic.Message.Contains("external", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == "settings.xml" && diagnostic.Message.Contains(Setting, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("string", "false")]
    [InlineData("boolean", "on")]
    public async Task AClippingSettingStillRequiresAValidBoolean(string type, string value)
    {
        using var source = Source("<text:p/>", "", "", Png, "image/png", Item(Setting, type, value));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static void AssertClippingError(ConversionException error)
    {
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting, error.Diagnostic.Message, StringComparison.Ordinal);
    }

    private static string Picture(string anchor) => "<text:p>Picture " + Frame("svg:width=\"510pt\" svg:height=\"76pt\"")
        .Replace(InlineAnchor, anchor, StringComparison.Ordinal) + "</text:p>";

    private static string GraphicStyle(string properties)
        => $"<style:style style:name=\"I\" style:family=\"graphic\"><style:graphic-properties {properties}/></style:style>";

    private static MemoryStream Source(string body, string styles, string named, byte[] payload, string media, string flag)
    {
        var source = ImagePackage(body, styles, named, payload, media);
        AddSettings(source, Group("configuration-settings", Item("DoNotCaptureDrawObjsOnPage", "boolean", "true")
            + Item("UseFormerObjectPositioning", "boolean", "false") + flag));
        return source;
    }
}

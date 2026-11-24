using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeaderFooterTests;
using static Lokad.OdsOox.Tests.TextDocumentImageTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentFramePaintTests
{
    private const string Setting = "SubtractFlysAnchoredAtFlys";
    private const string Position = "style:wrap=\"run-through\" style:horizontal-rel=\"page\" style:vertical-rel=\"page\"";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData(false, "true")]
    [InlineData(true, " &#x9;0 ")]
    public async Task FramePaintPolicyIsInactiveForTextAndVectorShapes(bool vector, string value)
    {
        var body = vector ? Place("paragraph", 80, 90, false) : "<text:p>Text</text:p>";
        var styles = vector ? DocumentDrawingPageCaptureTests.GraphicProperties(Position) : "";
        using var baseline = Package(body, styles, "");
        using var configured = Package(body, styles, "");
        AddPolicy(baseline, null);
        AddPolicy(configured, value);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(configured));
    }

    [Theory]
    [InlineData("floating", "true")]
    [InlineData("style-anchor", "false")]
    [InlineData("header", "false")]
    public async Task AFrameKeepsThePaintDiagnosticAndItsNativeContent(string kind, string value)
    {
        using var baseline = Picture(kind);
        using var configured = Picture(kind);
        AddPolicy(baseline, null);
        AddPolicy(configured, value);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(configured));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting, error.Diagnostic.Message, StringComparison.Ordinal);

        configured.Position = 0;
        var sink = new DiagnosticSink();
        var output = await Convert(configured, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal(await ConvertBytes(baseline), output);
        using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Single(Read(zip, kind == "header" ? "word/header1.xml" : "word/document.xml").Descendants(A + "blip"));
    }

    [Fact]
    public async Task AResolvedInlineAnchorKeepsTheBodyFrameOutsideThePaintPolicy()
    {
        using var baseline = Picture("inline");
        using var configured = Picture("inline");
        AddPolicy(baseline, null);
        AddPolicy(configured, "true");
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(configured));
    }

    [Fact]
    public async Task AnOmittedFrameKeepsTheIndependentPaintDiagnostic()
    {
        var image = Frame("svg:width=\"40pt\" svg:height=\"30pt\"")
            .Replace("Pictures/image.png", "https://example.invalid/picture.png", StringComparison.Ordinal)
            .Replace("text:anchor-type=\"as-char\"", "text:anchor-type=\"paragraph\"", StringComparison.Ordinal);
        using var input = Package("<text:p>Text" + image + "</text:p>", GraphicProperties(Position, ""), "");
        AddPolicy(input, "true");
        var sink = new DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, d => d.Part == "settings.xml" && d.Message.Contains(Setting, StringComparison.Ordinal));
        Assert.Contains(sink.Diagnostics, d => d.Part == "content.xml" && d.Message.Contains("external", StringComparison.OrdinalIgnoreCase));
        using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Equal("Text", Assert.Single(Read(zip, "word/document.xml").Descendants(W + "t")).Value);
    }

    [Theory]
    [InlineData("string", "false", false)]
    [InlineData("boolean", "on", false)]
    [InlineData("boolean", "false", true)]
    public async Task TheFramePaintSettingRequiresOneBoolean(string type, string value, bool duplicate)
    {
        using var input = Package("<text:p>Text</text:p>", "", "");
        var item = Item(Setting, type, value);
        AddSettings(input, Group("configuration-settings", duplicate ? item + Item(Setting, "boolean", "true") : item));
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal("settings.xml", error.Diagnostic.Part);
        }
    }

    private static MemoryStream Picture(string kind)
    {
        var frame = Frame("svg:width=\"40pt\" svg:height=\"30pt\"");
        if (kind is "inline" or "style-anchor")
        {
            var anchor = kind == "inline" ? "as-char" : "paragraph";
            var styleAnchor = $"text:anchor-type=\"{anchor}\"";
            return ImagePackage("<text:p>Picture " + frame + "</text:p>",
                GraphicProperties("style:vertical-rel=\"baseline\"", styleAnchor), "", Png, "image/png");
        }
        var style = GraphicProperties(Position, "");
        if (kind == "header")
        {
            return ImagePackage("<text:p text:style-name=\"A\">Body</text:p>", BodyStyles,
                Styles("<style:header><text:p>Header " + frame + "</text:p></style:header>", InlineStyle, ""), Png, "image/png");
        }
        frame = frame.Replace("text:anchor-type=\"as-char\"", "text:anchor-type=\"paragraph\"", StringComparison.Ordinal);
        return ImagePackage("<text:p>Picture " + frame + "</text:p>", style, "", Png, "image/png");
    }

    private static string GraphicProperties(string positioning, string anchor)
        => $"<style:style style:name=\"I\" style:family=\"graphic\"><style:graphic-properties {positioning} {anchor}/></style:style>";

    private static void AddPolicy(MemoryStream input, string? value)
        => AddSettings(input, Group("configuration-settings",
            Item("UseFormerObjectPositioning", "boolean", "false")
            + Item("DoNotCaptureDrawObjsOnPage", "boolean", "true")
            + (value is null ? "" : Item(Setting, "boolean", value))));
}

using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentGraphicWritingModeTests
{
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";

    [Theory]
    [InlineData("paragraph")]
    [InlineData("as-char")]
    public async Task HorizontalGraphicDefaultKeepsNativeTextFrameOrientation(string anchor)
    {
        using var baseline = Source(anchor, null, null);
        using var input = Source(anchor, "lr-tb", null);
        var output = await ConvertBytes(input);
        Assert.Equal(await ConvertBytes(baseline), output);

        using var zip = new ZipArchive(new MemoryStream(output));
        var document = Read(zip, "word/document.xml");
        var frame = Assert.Single(document.Descendants(Wps + "wsp"));
        Assert.Null(frame.Element(Wps + "bodyPr")!.Attribute("vert"));
        Assert.Equal("Frame label", Text(Assert.Single(frame.Descendants(W + "txbxContent"))));
    }

    [Theory]
    [InlineData("rl-tb", null, "styles.xml")]
    [InlineData("tb-rl", null, "styles.xml")]
    [InlineData("lr-tb", "lr-tb", "content.xml")]
    [InlineData("lr-tb", "tb-rl", "content.xml")]
    public async Task OtherGraphicWritingModesKeepTheirLossDiagnostic(string defaultMode, string? localMode, string part)
    {
        using var baseline = Source("paragraph", null, null);
        using var input = Source("paragraph", defaultMode, localMode);
        var strict = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal(part, strict.Diagnostic.Part);
        Assert.Contains("writing-mode", strict.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var sink = new DiagnosticSink();
        Assert.Equal(await ConvertBytes(baseline), await Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(strict.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    private static MemoryStream Source(string anchor, string? defaultMode, string? localMode)
    {
        var body = $"""
            <text:p>Body<draw:frame draw:style-name="Frame" text:anchor-type="{anchor}" svg:width="100pt" svg:height="40pt">
              <draw:text-box><text:p>Frame label</text:p></draw:text-box>
            </draw:frame></text:p>
            """;
        var local = $"""
            <style:style style:name="Frame" style:family="graphic">
              <style:graphic-properties {WritingMode(localMode)}/>
            </style:style>
            """;
        var defaults = $"""
            <office:styles><style:default-style style:family="graphic">
              <style:graphic-properties {WritingMode(defaultMode)}/>
            </style:default-style></office:styles>
            """;
        return Package(body, local, defaults);
    }

    private static string WritingMode(string? mode) => mode is null ? "" : $"style:writing-mode=\"{mode}\"";
}

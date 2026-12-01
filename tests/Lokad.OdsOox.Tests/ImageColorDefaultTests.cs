using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class ImageColorDefaultTests
{
    private const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private const string Watermark = """color:color-mode="watermark" """;
    private static readonly byte[] RgbPng = System.Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGOQmHAJAAI+AXsmgDiYAAAAAElFTkSuQmCC");
    private static readonly byte[] ColorKeyPng = System.Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAABnRSTlMAGACQANKr+NDaAAAADElEQVR4nGOQmHAJAAI+AXsmgDiYAAAAAElFTkSuQmCC");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RasterColorDefaultsProduceTheSamePackageAsOmission(bool document)
    {
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var first = Input(document, "");
        using var second = Input(document, """
            color:color-mode="standard" color:color-inversion="0" color:gamma="000100.00000%"
            color:luminance=".0%" color:contrast="-0.0000%" color:red="000%" color:green="0.%" color:blue="0%"
            """);
        var omitted = await Convert(first, document, UnsupportedContentHandling.Strict, diagnostics);
        var explicitDefaults = await Convert(second, document, UnsupportedContentHandling.Strict, diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        Assert.Equal(omitted, explicitDefaults);
    }

    [Theory]
    [InlineData("color-mode", "greyscale")]
    [InlineData("color-mode", "mono")]
    [InlineData("color-mode", "watermark")]
    [InlineData("color-inversion", "true")]
    [InlineData("gamma", "100.000000000000000000000000000000001%")]
    [InlineData("gamma", "-100%")]
    [InlineData("contrast", "0.000000000000000000000000000000001%")]
    [InlineData("green", "+0%")]
    public async Task OtherRasterColorSettingsStillRequireLossPermission(string attribute, string value)
    {
        foreach (var document in new[] { false, true })
        {
            var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
            using var input = Input(document, $"color:{attribute}=\"{value}\"");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, UnsupportedContentHandling.Strict, diagnostics));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Contains($"{{{Draw}}}{attribute}", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
            diagnostics.Diagnostics.Clear();
            input.Position = 0;
            var fallback = await Convert(input, document, UnsupportedContentHandling.AllowLossy, diagnostics);
            var warning = Assert.Single(diagnostics.Diagnostics);
            Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
            Assert.Equal(error.Diagnostic.Message, warning.Message);
            using var package = new ZipArchive(new MemoryStream(fallback), ZipArchiveMode.Read);
            using var image = Assert.Single(package.Entries, part => part.FullName.EndsWith(".png", StringComparison.Ordinal)).Open();
            using var media = new MemoryStream();
            await image.CopyToAsync(media);
            Assert.Equal(TextDocumentImageTests.Png, media.ToArray());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectOpaqueWatermarkUsesOneNativeEffectWithoutRewritingMedia(bool document)
    {
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        const string neutral = """
            color:luminance="0%" color:contrast="-0%" color:red="0%" color:green="0%" color:blue="0%"
            color:gamma="100.0%" color:color-inversion="false"
            """;
        using var input = WatermarkInput(document, RgbPng, Graphic("I", Watermark + neutral), "", [WatermarkFrame(document)]);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains($"{{{Draw}}}color-mode", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var output = await Convert(input, document, UnsupportedContentHandling.AllowLossy, sink);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(error.Diagnostic.Part, diagnostic.Part);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("approximates the watermark using brightness and contrast", diagnostic.Message, StringComparison.Ordinal);
        await InspectWatermark(output, document, RgbPng, [true], null);
    }

    [Theory]
    [InlineData("color-key")]
    [InlineData("opacity")]
    [InlineData("inherited")]
    [InlineData("reset")]
    [InlineData("default-companion")]
    [InlineData("direct-companion")]
    [InlineData("unused")]
    public async Task ExcludedWatermarksKeepTheOriginalDiagnosticAndFallback(string exclusion)
    {
        foreach (var document in new[] { false, true })
        {
            var png = exclusion == "color-key" ? ColorKeyPng : RgbPng;
            var properties = exclusion switch
            {
                "inherited" => "",
                "reset" => """color:color-mode="standard" """,
                "opacity" => Watermark + """color:image-opacity="50%" """,
                "direct-companion" => Watermark + """color:contrast="15%" """,
                _ => Watermark
            };
            var named = exclusion switch
            {
                "inherited" or "reset" => "<office:styles>" + Graphic("Base", Watermark) + "</office:styles>",
                "default-companion" => $"""
                    <office:styles><style:default-style style:family="graphic"><style:graphic-properties
                       xmlns:color="{Draw}" color:contrast="15%"/></style:default-style></office:styles>
                    """,
                _ => ""
            };
            var parent = exclusion is "inherited" or "reset" ? """ style:parent-style-name="Base" """ : "";
            var frames = exclusion == "unused" ? Array.Empty<string>() : [WatermarkFrame(document)];
            using var input = WatermarkInput(document, png, Graphic("I", properties, parent), named, frames);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var output = await Convert(input, document, UnsupportedContentHandling.AllowLossy, sink);
            var mode = Assert.Single(sink.Diagnostics, item => item.Message.Contains($"{{{Draw}}}color-mode", StringComparison.Ordinal));
            Assert.Equal(exclusion is "inherited" or "reset" ? "styles.xml" : "content.xml", mode.Part);
            var prefix = document ? "This graphic effect or layout property has no native preservation mapping and is omitted."
                : "This source style property has no preservation mapping.";
            Assert.StartsWith(prefix, mode.Message, StringComparison.Ordinal);
            Assert.Equal(exclusion is "default-companion" or "direct-companion" ? 2 : 1, sink.Diagnostics.Count);
            await InspectWatermark(output, document, png, exclusion == "unused" ? [] : [false], exclusion == "opacity" ? "50000" : null);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedWatermarkReportsBothAppliedAndOmittedUsesOnce(bool document)
    {
        var direct = WatermarkFrame(document);
        var alternatives = direct.Replace("</draw:frame>",
            """<draw:image xlink:href="Pictures/image.png" xlink:type="simple"/></draw:frame>""", StringComparison.Ordinal);
        using var input = WatermarkInput(document, RgbPng, Graphic("I", Watermark), "", [WatermarkFrame(document), alternatives]);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, document, UnsupportedContentHandling.AllowLossy, sink);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Contains("approximates the watermark on qualified pictures", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("omits the effect on other uses", diagnostic.Message, StringComparison.Ordinal);
        await InspectWatermark(output, document, RgbPng, [true, false], null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReusingThePictureStyleOnAVectorDoesNotReportAnOmittedRasterEffect(bool document)
    {
        var anchor = document ? """text:anchor-type="paragraph" """ : "";
        var rectangle = $"""
            <draw:rect xmlns:draw="{Draw}" draw:style-name="I" {anchor}
               svg:width="72pt" svg:height="48pt" svg:x="18pt" svg:y="24pt"/>
            """;
        using var input = WatermarkInput(document, RgbPng, Graphic("I", Watermark), "", [WatermarkFrame(document), rectangle]);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, document, UnsupportedContentHandling.AllowLossy, sink);
        var diagnostic = Assert.Single(sink.Diagnostics, item => item.Message.Contains($"{{{Draw}}}color-mode", StringComparison.Ordinal));
        Assert.Contains("approximates the watermark using brightness and contrast", diagnostic.Message, StringComparison.Ordinal);
        await InspectWatermark(output, document, RgbPng, [true], null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationFromTheWatermarkDiagnosticInterruptsPackageCompletion(bool document)
    {
        using var input = WatermarkInput(document, RgbPng, Graphic("I", Watermark), "", [WatermarkFrame(document)]);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        using var output = new MemoryStream();
        var sink = new CancellingWatermarkSink(cancellation);
        var conversion = document
            ? TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, cancellation.Token)
            : SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, cancellation.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Contains("approximates the watermark", warning.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        output.Position = 0;
        Assert.Throws<InvalidDataException>(() => new ZipArchive(output, ZipArchiveMode.Read, true));
    }

    private sealed class CancellingWatermarkSink(CancellationTokenSource cancellation) : IConversionDiagnosticSink
    {
        public List<ConversionDiagnostic> Diagnostics { get; } = [];
        public void Report(ConversionDiagnostic diagnostic)
        {
            Diagnostics.Add(diagnostic);
            cancellation.Cancel();
        }
    }

    private static string Graphic(string name, string properties) => Graphic(name, properties, "");
    private static string Graphic(string name, string properties, string styleAttributes) => $"""
        <style:style style:name="{name}" style:family="graphic"{styleAttributes}><style:graphic-properties
           xmlns:color="{Draw}" {properties}/></style:style>
        """;

    private static string WatermarkFrame(bool document)
    {
        const string geometry = """svg:width="72pt" svg:height="48pt" svg:x="6pt" svg:y="8pt" """;
        return document ? TextDocumentImageTests.Frame(geometry).Replace("as-char", "paragraph", StringComparison.Ordinal)
            : SpreadsheetImageTests.Frame("""draw:style-name="I" """ + geometry);
    }

    private static MemoryStream WatermarkInput(bool document, byte[] png, string automatic, string named, string[] frames)
    {
        if (document)
        {
            automatic = automatic.Replace("<style:graphic-properties", """
                <style:graphic-properties style:horizontal-pos="from-left" style:horizontal-rel="page"
                  style:vertical-pos="from-top" style:vertical-rel="page" style:wrap="run-through"
                """, StringComparison.Ordinal);
            return TextDocumentImageTests.ImagePackage("<text:p>" + string.Concat(frames) + "</text:p>", automatic, named, png, "image/png");
        }
        var shapes = frames.Length == 0 ? "" : "<table:shapes>" + string.Concat(frames) + "</table:shapes>";
        return SpreadsheetImageTests.Source(SpreadsheetImageTests.Table(shapes + SpreadsheetImageTests.Cell("", "", "")),
            automatic, png, "image/png", named);
    }

    private static Task InspectWatermark(byte[] output, bool document, byte[] png, bool[] approximations, string? opacity)
    {
        void Check(string path)
        {
            using var zip = ZipFile.OpenRead(path);
            using var media = Assert.Single(zip.Entries, entry => entry.FullName.EndsWith(".png", StringComparison.Ordinal)).Open();
            using var buffer = new MemoryStream();
            media.CopyTo(buffer);
            Assert.Equal(png, buffer.ToArray());
            if (approximations.Length == 0) { return; }
            var drawing = SpreadsheetConversionTests.ReadXml(zip, document ? "word/document.xml" : "xl/drawings/drawing1.xml");
            var a = SpreadsheetImageTests.A;
            var blips = drawing.Descendants(a + "blip").ToArray();
            Assert.Equal(approximations.Length, blips.Length);
            for (var index = 0; index < blips.Length; index++)
            {
                var effect = blips[index].Element(a + "lum");
                if (approximations[index])
                {
                    Assert.Same(effect, Assert.Single(blips[index].Elements()));
                    Assert.Equal("77500", (string?)effect?.Attribute("bright"));
                    Assert.Equal("-70000", (string?)effect?.Attribute("contrast"));
                }
                else { Assert.Null(effect); }
                Assert.Equal(opacity, (string?)blips[index].Element(a + "alphaModFix")?.Attribute("amt"));
            }
        }
        return document ? DocumentOutputAssertions.Inspect(output, Check) : SpreadsheetOutputAssertions.Inspect(output, Check);
    }

    private static MemoryStream Input(bool document, string attributes)
    {
        var style = $"<style:style style:name=\"I\" style:family=\"graphic\"><style:graphic-properties xmlns:color=\"{Draw}\" {attributes}/></style:style>";
        const string geometry = "svg:width=\"72pt\" svg:height=\"48pt\"";
        return document
            ? TextDocumentImageTests.ImagePackage("<text:p>" + TextDocumentImageTests.Frame(geometry) + "</text:p>", style, "", TextDocumentImageTests.Png, "image/png")
            : SpreadsheetImageTests.Source(SpreadsheetImageTests.Table(SpreadsheetImageTests.Cell(SpreadsheetImageTests.Frame("draw:style-name=\"I\" " + geometry), "", "")),
                style, TextDocumentImageTests.Png, "image/png");
    }

    private static async Task<byte[]> Convert(MemoryStream input, bool document, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink diagnostics)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        try
        {
            if (document) { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, diagnostics, CancellationToken.None); }
            else { await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, diagnostics, CancellationToken.None); }
            return output.ToArray();
        }
        finally { Assert.Equal(0, budget.Current); }
    }
}

using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class ImageColorDefaultTests
{
    private const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";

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

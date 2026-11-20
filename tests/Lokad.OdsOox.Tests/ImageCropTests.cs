using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ImageCropTests
{
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/image-crop-expectations.json");

    [Theory]
    [InlineData("ods", false)]
    [InlineData("odt", false)]
    [InlineData("ods", true)]
    public async Task CropRetainsMediaAndFrameGeometry(string family, bool producerSyntax)
    {
        using var source = await SourceAsync(family);
        if (producerSyntax)
        {
            ChangeCrop(source, "styles.xml", "rect(1.5mm,3mm,2mm,5mm)", "rect(0.15cm 3mm 2mm 0.5cm)");
            ChangeCrop(source, "content.xml", "rect(-1mm,-3mm,0mm,5mm)", "rect(-1mm,-3mm,auto,5mm)");
        }
        using var output = new MemoryStream();
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await ConvertAsync(source, output, family, UnsupportedContentHandling.Strict, diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        void Inspect(string path) => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "image-crop"));
        if (family == "odt") { await DocumentOutputAssertions.Inspect(output.ToArray(), Inspect); }
        else { await SpreadsheetOutputAssertions.Inspect(output.ToArray(), Inspect); }
    }

    [Theory]
    [InlineData("rect(0mm,0mm,0mm)", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidContent)]
    [InlineData("rect(0mm,10mm,0mm,10mm)", ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit)]
    [InlineData("rect(0mm,-3mm,0mm,21mm)", ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit)]
    public async Task InvalidOrInvisibleCropsFailEvenWithLossPermission(string crop, ConversionFailure failure, ConversionDiagnosticCode code)
    {
        using var source = await SourceAsync("odt");
        ChangeCrop(source, "styles.xml", "rect(1.5mm,3mm,2mm,5mm)", crop);
        using var output = new MemoryStream();
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(source, output, "odt", UnsupportedContentHandling.AllowLossy, diagnostics));
        Assert.Equal(failure, error.Failure);
        Assert.Equal(code, error.Diagnostic.Code);
        Assert.Equal(error.Diagnostic, Assert.Single(diagnostics.Diagnostics));
    }

    [Fact]
    public async Task CropWithoutDensityRequiresLossPermission()
    {
        using var source = await SourceAsync("ods");
        ReplacePart(source, "Pictures/quadrants.png", _ => TextDocumentImageTests.Png);
        using var strict = new MemoryStream();
        var errors = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(source, strict, "ods", UnsupportedContentHandling.Strict, errors));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("physical density", error.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        using var lossy = new MemoryStream();
        var warnings = new SpreadsheetConversionTests.DiagnosticSink();
        await ConvertAsync(source, lossy, "ods", UnsupportedContentHandling.AllowLossy, warnings);
        Assert.Equal(3, warnings.Diagnostics.Count);
        Assert.All(warnings.Diagnostics, diagnostic => Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity));
        lossy.Position = 0;
        using var output = new ZipArchive(lossy);
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var drawings = SpreadsheetConversionTests.ReadXml(output, "xl/drawings/drawing1.xml");
        Assert.Equal(5, drawings.Descendants(a + "blip").Count());
        var remainingCrop = Assert.Single(drawings.Descendants(a + "srcRect"));
        Assert.Equal("12500", (string?)remainingCrop.Attribute("l"));
    }

    private static async Task<MemoryStream> SourceAsync(string family)
    {
        var source = new MemoryStream();
        await source.WriteAsync(await FeatureFixtureSource.ReadInputAsync("image-crop." + family + ".xml"));
        source.Position = 0;
        return source;
    }

    private static async Task ConvertAsync(MemoryStream source, MemoryStream output, string family, UnsupportedContentHandling policy,
        SpreadsheetConversionTests.DiagnosticSink diagnostics)
    {
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        try
        {
            if (family == "odt") { await TextDocumentConverter.ConvertAsync(source, output, new(policy), budget, diagnostics, CancellationToken.None); }
            else { await SpreadsheetConverter.ConvertAsync(source, output, new(policy), budget, diagnostics, CancellationToken.None); }
        }
        finally { Assert.Equal(0, budget.Current); }
    }

    private static void ChangeCrop(MemoryStream source, string part, string original, string replacement)
        => ReplacePart(source, part, bytes =>
        {
            var xml = Encoding.UTF8.GetString(bytes);
            Assert.Contains(original, xml, StringComparison.Ordinal);
            return Encoding.UTF8.GetBytes(xml.Replace(original, replacement, StringComparison.Ordinal));
        });

    private static void ReplacePart(MemoryStream source, string part, Func<byte[], byte[]> replace)
    {
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry(part)!;
            using var contents = new MemoryStream();
            using (var stream = entry.Open()) { stream.CopyTo(contents); }
            entry.Delete();
            using var target = archive.CreateEntry(part).Open();
            target.Write(replace(contents.ToArray()));
        }
        source.Position = 0;
    }
}

using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHyperlinkTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentImageTests
{
    private static string Fixtures => Path.Combine(AppContext.BaseDirectory, "fixtures");
    internal const string InlineStyle = "<style:style style:name=\"I\" style:family=\"graphic\"><style:graphic-properties style:vertical-pos=\"bottom\" style:vertical-rel=\"baseline\"/></style:style>";
    internal static byte[] Png => File.ReadAllBytes(Path.Combine(Fixtures, "features", "images.odt.parts", "Pictures", "tile with space.png"));
    internal static byte[] Jpeg => File.ReadAllBytes(Path.Combine(Fixtures, "features", "images.odt.parts", "Pictures", "photo.jpg"));
    internal static string Frame(string attributes) => "<draw:frame draw:name=\"test\" draw:style-name=\"I\" text:anchor-type=\"as-char\" " + attributes + "><draw:image xlink:href=\"Pictures/image.png\" xlink:type=\"simple\"/></draw:frame>";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmbeddedWriterChartRequiresLossPermissionAndRetainsItsPreview(bool automatic)
    {
        using var source = ChartPackage(true);
        DocumentSettingsTests.AddSettings(source, DocumentSettingsTests.Group("configuration-settings",
            DocumentSettingsTests.Item("ChartAutoUpdate", "boolean", automatic ? "true" : "false")));
        var strict = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("META-INF/manifest.xml", strict.Diagnostic.Part);
        Assert.Contains("editable Writer chart", strict.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        var sink = new DiagnosticSink();
        var output = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, item => item.Part == "META-INF/manifest.xml"
            && item.Message.Contains("editable Writer chart", StringComparison.Ordinal));
        await Inspect(output, path =>
        {
            var pictures = DocumentPictures.Read(path);
            Assert.Empty(pictures.Errors);
            var preview = Assert.Single(pictures.Placements);
            Assert.True(preview.Inline);
            Assert.Equal(System.Convert.ToHexString(SHA256.HashData(Png)), preview.Sha256, ignoreCase: true);
        });
    }

    [Fact]
    public async Task MissingWriterChartContentIsInvalidEvenWithLossPermission()
    {
        using var source = ChartPackage(false);
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("META-INF/manifest.xml", error.Diagnostic.Part);
    }

    [Fact]
    public async Task AuthoredImagesMeetSchemaPayloadGeometryMetadataAndNavigationIntent()
    {
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(Fixtures, "features", "images.odt.xml"), source);
            using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path =>
            {
                var pictures = DocumentPictures.Read(path);
                Assert.Empty(pictures.Errors);
                Assert.Equal(7, pictures.Placements.Count);
                Assert.Equal(4, pictures.Parts.Count);
                var differences = ContentExpectations.Check(path, Path.Combine(Fixtures, "expectations.json"), "images");
                Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
            });
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public async Task APageOnlyDocumentUsesOneRequiredCarrierParagraph()
    {
        using var input = ImagePackage("<draw:frame text:anchor-type=\"page\" text:anchor-page-number=\"1\" svg:width=\"20pt\" svg:height=\"12pt\"><draw:image xlink:href=\"Pictures/image.png\"/></draw:frame>", "", "", Png, "image/png");
        await Inspect(await ConvertBytes(input), path =>
        {
            var image = Assert.Single(DocumentPictures.Read(path).Placements);
            Assert.Equal(0, image.Paragraph);
            Assert.False(image.Inline);
            using var zip = ZipFile.OpenRead(path);
            Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        });
    }

    [Theory]
    [InlineData("top", -40)]
    [InlineData("middle", -20)]
    [InlineData("bottom", 0)]
    public async Task InlineBaselineAlignmentMapsToNativeRunPosition(string position, int expected)
    {
        using var input = ImagePackage("<text:p>" + Frame("svg:width=\"30pt\" svg:height=\"20pt\"") + "</text:p>", InlineStyle.Replace("bottom", position, StringComparison.Ordinal), "", Png, "image/png");
        await Inspect(await ConvertBytes(input), path => Assert.Equal(expected, Assert.Single(DocumentPictures.Read(path).Placements).Baseline));
    }

    [Fact]
    public async Task AFirstPageObjectPrecedesATableWithoutBeingBoundToACell()
    {
        using var input = ImagePackage("<draw:frame text:anchor-type=\"page\" text:anchor-page-number=\" +001 \" svg:width=\"20pt\" svg:height=\"12pt\"><draw:image xlink:href=\"Pictures/image.png\"/></draw:frame>" + TextDocumentTableEdgeTests.Table("<table:table-row><table:table-cell/></table:table-row>"), "", "", Png, "image/png");
        await Inspect(await ConvertBytes(input), path =>
        {
            var picture = Assert.Single(DocumentPictures.Read(path).Placements);
            Assert.Equal(0, picture.Paragraph); Assert.False(picture.LayoutInCell);
            using var zip = ZipFile.OpenRead(path);
            var body = Read(zip, "word/document.xml").Root?.Element(W + "body") ?? throw new InvalidDataException();
            Assert.Equal(new[] { W + "p", W + "tbl" }, body.Elements().Select(element => element.Name));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StandaloneFramesAfterBlocksOrInsideCellsRequireLossPermission(bool cell)
    {
        const string page = "<draw:frame text:anchor-type=\"page\" text:anchor-page-number=\"1\" svg:width=\"20pt\" svg:height=\"12pt\"><draw:image xlink:href=\"Pictures/image.png\"/></draw:frame>";
        var content = cell ? TextDocumentTableEdgeTests.Table("<table:table-row><table:table-cell>" + page + "<text:p>keep</text:p></table:table-cell></table:table-row>") : "<text:p>keep</text:p>" + page;
        using var input = ImagePackage(content, "", "", Png, "image/png");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        var diagnostics = new DiagnosticSink();
        var bytes = await Lossy(input, diagnostics);
        Assert.NotEmpty(diagnostics.Diagnostics);
        await Inspect(bytes, path =>
        {
            Assert.Empty(DocumentPictures.Read(path).Placements);
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal("keep", string.Concat(Read(zip, "word/document.xml").Descendants(W + "t").Select(e => e.Value)));
        });
    }

    [Theory]
    [InlineData("svg:width=\"-1pt\" svg:height=\"20pt\"")]
    [InlineData("svg:width=\"no\" svg:height=\"20pt\"")]
    public async Task InvalidGeometryFailsWithRefunds(string attributes)
    {
        using var input = ImagePackage("<text:p>" + Frame(attributes) + "</text:p>", InlineStyle, "", Png, "image/png");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("<draw:frame text:anchor-type=\"frame\"><draw:image xlink:href=\"Pictures/image.png\"/></draw:frame>")]
    [InlineData("<draw:frame text:anchor-type=\"as-char\" draw:transform=\"rotate(0.2)\"><draw:image xlink:href=\"Pictures/image.png\"/></draw:frame>")]
    [InlineData("<draw:frame text:anchor-type=\"as-char\"><draw:image xlink:href=\"https://example.invalid/image.png\"/></draw:frame>")]
    [InlineData("<draw:frame text:anchor-type=\"as-char\"><draw:image xlink:href=\"../outside.png\"/></draw:frame>")]
    [InlineData("<draw:frame text:anchor-type=\"as-char\"><draw:image xlink:href=\"Pictures/image.png\"><text:p>associated</text:p></draw:image></draw:frame>")]
    public async Task UnmappedImageBehaviorRequiresLossPermissionAndKeepsSurroundingText(string frame)
    {
        using var input = ImagePackage("<text:p>before " + frame + " after</text:p>", "", "", Png, "image/png");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Lossy(input, sink);
        Assert.NotEmpty(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Contains("before", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        Assert.Contains("after", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
    }

    [Theory]
    [InlineData("payload")]
    [InlineData("geometry")]
    [InlineData("anchor")]
    [InlineData("description")]
    [InlineData("click")]
    public async Task SchemaValidImageMutationsFailIndependentIntent(string mutation)
    {
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(Fixtures, "features", "images.odt.xml"), source);
            using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path =>
            {
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    if (mutation == "payload")
                    {
                        (zip.GetEntry("word/media/image2.png") ?? throw new InvalidDataException()).Delete();
                        using var stream = zip.CreateEntry("word/media/image2.png").Open();
                        stream.Write(File.ReadAllBytes(Path.Combine(Fixtures, "features", "images.odt.parts", "Pictures", "unused.png")));
                    }
                    else
                    {
                        var part = mutation == "click" ? "word/_rels/document.xml.rels" : "word/document.xml";
                        var doc = Read(zip, part);
                        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
                        if (mutation == "geometry") { doc.Descendants(wp + "extent").First().SetAttributeValue("cx", 228601); }
                        else if (mutation == "anchor") { doc.Descendants(wp + "positionH").First().SetAttributeValue("relativeFrom", "margin"); }
                        else if (mutation == "description") { doc.Descendants(wp + "docPr").Single(p => p.Attribute("descr") is not null).SetAttributeValue("descr", "changed"); }
                        else { doc.Descendants().First(e => (string?)e.Attribute("TargetMode") == "External").SetAttributeValue("Target", "https://example.invalid/changed"); }
                        (zip.GetEntry(part) ?? throw new InvalidDataException()).Delete();
                        using var stream = zip.CreateEntry(part).Open();
                        doc.Save(stream);
                    }
                }
                Assert.Empty(TargetValidation.Validate(path));
                Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(Fixtures, "expectations.json"), "images"));
            });
        }
        finally { File.Delete(source); }
    }

    [Theory]
    [InlineData("./Pictures/image.png")]
    [InlineData("Pictures/./image.png")]
    [InlineData("Pictures/folder/../image.png")]
    [InlineData("Pictures/%69mage.png")]
    [InlineData("Pictures/image%2Epng")]
    public async Task MemberIrisResolveAgainstThePackageWithoutReadingAnotherLocation(string href)
    {
        using var input = ImagePackage("<text:p>" + Frame("svg:width=\"30pt\" svg:height=\"18pt\"").Replace("Pictures/image.png", href, StringComparison.Ordinal) + "</text:p>", InlineStyle, "", Png, "image/png");
        await Inspect(await ConvertBytes(input), path => Assert.Single(DocumentPictures.Read(path).Placements));
    }

    [Theory]
    [InlineData("missing.png", ConversionFailure.InvalidInput)]
    [InlineData("Pictures/image.png#part", ConversionFailure.UnsupportedContent)]
    [InlineData("Pictures%2Fimage.png", ConversionFailure.UnsupportedContent)]
    [InlineData("Pictures/%2e%2e/image.png", ConversionFailure.UnsupportedContent)]
    [InlineData("Pictures/image%GG.png", ConversionFailure.InvalidInput)]
    public async Task InvalidOrUnrepresentedMemberTargetsFailExplicitly(string href, ConversionFailure failure)
    {
        using var input = ImagePackage("<text:p>" + Frame("svg:width=\"30pt\" svg:height=\"18pt\"").Replace("Pictures/image.png", href, StringComparison.Ordinal) + "</text:p>", InlineStyle, "", Png, "image/png");
        await TextDocumentTableEdgeTests.Reject(input, failure);
    }

    [Theory]
    [InlineData("signature")]
    [InlineData("crc")]
    [InlineData("truncated-png")]
    [InlineData("truncated-jpeg")]
    [InlineData("media")]
    public async Task BrokenEncodedContainersFailEvenWhenTheZipChecksumIsCorrect(string mutation)
    {
        var bytes = mutation == "truncated-jpeg" ? Jpeg[..^1] : Png;
        if (mutation == "signature") { bytes[0] = 0; }
        else if (mutation == "crc") { bytes[29] ^= 1; }
        else if (mutation == "truncated-png") { bytes = bytes[..^1]; }
        using var input = ImagePackage("<text:p>" + Frame("svg:width=\"30pt\" svg:height=\"18pt\"") + "</text:p>", InlineStyle, "", bytes, mutation is "media" or "truncated-jpeg" ? "image/jpeg" : "image/png");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("", 1524000, 914400)]
    [InlineData("svg:width=\"48pt\"", 609600, 365760)]
    public async Task MissingDimensionsRequirePermissionForTheDocumentedIntrinsicFallback(string dimensions, int width, int height)
    {
        using var input = ImagePackage("<text:p>" + Frame(dimensions) + "</text:p>", InlineStyle, "", Png, "image/png");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        var sink = new DiagnosticSink();
        await Inspect(await Lossy(input, sink), path =>
        {
            Assert.Single(sink.Diagnostics);
            var image = Assert.Single(DocumentPictures.Read(path).Placements);
            Assert.Equal(width, image.Width); Assert.Equal(height, image.Height);
        });
    }

    [Theory]
    [InlineData("Base")]
    [InlineData("missing")]
    public async Task InvalidGraphicParentGraphsFail(string parent)
    {
        using var input = ImagePackage("<text:p/>", "", "<office:styles><style:style style:family=\"graphic\" style:name=\"Base\" style:parent-style-name=\"" + parent + "\"/></office:styles>", Png, "image/png");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task NamedDefaultsAndAutomaticGraphicInheritancePreserveOverrides()
    {
        using var input = ImagePackage("<text:p>" + Frame("svg:width=\"30pt\" svg:height=\"18pt\"") + "</text:p>", "<style:style style:family=\"graphic\" style:name=\"I\" style:parent-style-name=\"Base\"><style:graphic-properties style:mirror=\"vertical\"/></style:style>", """
            <office:styles>
              <style:default-style style:family="graphic"><style:graphic-properties style:vertical-pos="bottom" style:vertical-rel="baseline"/></style:default-style>
              <style:style style:family="graphic" style:name="Base"><style:graphic-properties style:mirror="horizontal"/></style:style>
            </office:styles>
            """, Png, "image/png");
        await Inspect(await ConvertBytes(input), path =>
        {
            var image = Assert.Single(DocumentPictures.Read(path).Placements);
            Assert.False(image.FlipHorizontal); Assert.True(image.FlipVertical);
        });
    }

    internal static MemoryStream ImagePackage(string content, string automatic, string named, byte[] payload, string media)
        => ImagePackage(content, automatic, named, payload, media, "Pictures/image.png");

    internal static MemoryStream ImagePackage(string content, string automatic, string named, byte[] payload, string media, string path)
    {
        var output = Package(content, automatic, named);
        AddImage(output, path, payload, media);
        return output;
    }

    internal static void AddImage(MemoryStream output, string path, byte[] payload, string media)
    {
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var manifest = Read(zip, "META-INF/manifest.xml");
            XNamespace ns = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            manifest.Root?.Add(new XElement(ns + "file-entry", new XAttribute(ns + "full-path", path), new XAttribute(ns + "media-type", media)));
            (zip.GetEntry("META-INF/manifest.xml") ?? throw new InvalidDataException()).Delete();
            using (var stream = zip.CreateEntry("META-INF/manifest.xml").Open()) { manifest.Save(stream); }
            using var image = zip.CreateEntry(path, CompressionLevel.NoCompression).Open();
            image.Write(payload);
        }
        output.Position = 0;
    }

    private static MemoryStream ChartPackage(bool content)
    {
        var frame = Frame("svg:width=\"30pt\" svg:height=\"20pt\"")
            .Replace("<draw:image", "<draw:object xlink:href=\"./Chart\" xlink:type=\"simple\"/><draw:image", StringComparison.Ordinal);
        var output = ImagePackage("<text:p>Chart: " + frame + "</text:p>", InlineStyle, "", Png, "image/png");
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            const string manifestPart = "META-INF/manifest.xml";
            const string chartPart = "Chart/content.xml";
            var manifest = Read(zip, manifestPart);
            XNamespace ns = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            manifest.Root?.Add(new XElement(ns + "file-entry", new XAttribute(ns + "full-path", "Chart/"),
                new XAttribute(ns + "media-type", "application/vnd.oasis.opendocument.chart")));
            if (content)
            {
                manifest.Root?.Add(new XElement(ns + "file-entry", new XAttribute(ns + "full-path", chartPart), new XAttribute(ns + "media-type", "text/xml")));
                using var part = zip.CreateEntry(chartPart).Open();
                part.Write("""
                    <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:chart="urn:oasis:names:tc:opendocument:xmlns:chart:1.0" office:version="1.3">
                      <office:body><office:chart><chart:chart chart:class="chart:bar"><chart:plot-area/></chart:chart></office:chart></office:body>
                    </office:document-content>
                    """u8);
            }
            (zip.GetEntry(manifestPart) ?? throw new InvalidDataException()).Delete();
            using var stream = zip.CreateEntry(manifestPart).Open();
            manifest.Save(stream);
        }
        output.Position = 0;
        return output;
    }
}

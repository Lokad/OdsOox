using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SvgImageTests
{
    internal const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 96 48\"><rect width=\"96\" height=\"48\" fill=\"#cc2200\"/></svg>";
    private const string Dimensions = "svg:width=\"48pt\" svg:height=\"24pt\"";

    [Theory]
    [InlineData(false, "vector-raster")] [InlineData(true, "vector-raster")]
    [InlineData(false, "raster-vector")] [InlineData(true, "raster-vector")]
    [InlineData(false, "vector-only")] [InlineData(true, "vector-only")]
    [InlineData(false, "raster-only")] [InlineData(true, "raster-only")]
    [InlineData(false, "two-rasters")] [InlineData(true, "two-rasters")]
    [InlineData(false, "two-vectors")] [InlineData(true, "two-vectors")]
    public async Task AuthorPreferenceSelectsOneDrawingAndRetainsIndependentRasterCompatibility(bool document, string order)
    {
        using var input = Source(document, order, Dimensions, Encoding.UTF8.GetBytes(Svg));
        var bytes = await Convert(document, input);
        await Inspect(document, bytes, order.StartsWith("vector", StringComparison.Ordinal) || order == "two-vectors", order == "vector-raster", Encoding.UTF8.GetBytes(Svg));
    }

    [Theory]
    [InlineData("")] [InlineData("<svg/>")] [InlineData("<svg xmlns=\"other\"/>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\">")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"/><svg xmlns=\"http://www.w3.org/2000/svg\"/>")]
    [InlineData("<!DOCTYPE svg SYSTEM \"https://example.invalid/never-fetch.dtd\"><svg xmlns=\"http://www.w3.org/2000/svg\"/>")]
    public async Task MalformedSvgContainersFailEvenWhenUnreferencedAndUnderEitherPolicy(string svg)
    {
        foreach (var document in new[] { false, true })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(document, "raster-only", Dimensions, Encoding.UTF8.GetBytes(svg)); using var output = new MemoryStream();
                using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
                var error = await Assert.ThrowsAsync<ConversionException>(() => Run(document, input, output, policy, budget, sink));
                Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("Pictures/vector.svg", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Utf16ContainersRetainOriginalBytesThroughTheSharedStreamingValidation(bool document)
    {
        var payload = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("<?xml version=\"1.0\" encoding=\"utf-16\"?>" + Svg.Replace("</svg>", "<text>VIEW مرحبا 🧮</text></svg>", StringComparison.Ordinal))).ToArray();
        using var input = Source(document, "vector-only", Dimensions, payload); var bytes = await Convert(document, input);
        await Inspect(document, bytes, true, false, payload);
    }

    [Theory]
    [InlineData(false, "")] [InlineData(true, "")]
    [InlineData(false, "svg:width=\"48pt\"")] [InlineData(true, "svg:height=\"24pt\"")]
    public async Task UnboundSvgIntrinsicDimensionsRequireDiagnosedOmissionWithoutInventingRasterData(bool document, string dimensions)
    {
        using var input = Source(document, "vector-only", dimensions, Encoding.UTF8.GetBytes(Svg)); using var rejected = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(document, input, rejected, UnsupportedContentHandling.Strict, budget, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current); input.Position = 0;
        using var output = new MemoryStream(); var warnings = new SpreadsheetConversionTests.DiagnosticSink();
        await Run(document, input, output, UnsupportedContentHandling.AllowLossy, budget, warnings); Assert.Equal(0, budget.Current);
        Assert.Contains("SVG frame", Assert.Single(warnings.Diagnostics).Message, StringComparison.Ordinal);
        await WithFile(document, output.ToArray(), path =>
        {
            Assert.Empty(TargetValidation.Validate(path)); using var zip = ZipFile.OpenRead(path);
            Assert.All(zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal)), e =>
            { using var stream = e.Open(); Assert.Empty(XDocument.Load(stream).Descendants(SpreadsheetImageTests.A + "blip")); });
            Assert.Contains(zip.Entries, e => e.FullName.EndsWith(".svg", StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task SvgOnlyCellEndpointsSupplyGeometryWithoutRasterOrIntrinsicSize()
    {
        const string endpoints = "table:end-cell-address=\"$Pictures.$C$4\" table:end-x=\"12pt\" table:end-y=\"6pt\"";
        using var input = Source(false, "vector-only", endpoints, Encoding.UTF8.GetBytes(Svg));
        var bytes = await Convert(false, input);
        using var ignoredSize = Source(false, "vector-only", endpoints + " svg:width=\"999999999999in\" svg:height=\"100%\"", Encoding.UTF8.GetBytes(Svg));
        Assert.Equal(bytes, await Convert(false, ignoredSize));
        await WithFile(false, bytes, path =>
        {
            Assert.Empty(TargetValidation.Validate(path)); using var zip = ZipFile.OpenRead(path);
            var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); var x = SpreadsheetImageTests.D;
            var anchor = Assert.Single(drawing.Root?.Elements() ?? []); Assert.Equal(x + "twoCellAnchor", anchor.Name);
            Assert.Equal(new[] { "2", "152400", "3", "76200" }, anchor.Element(x + "to")?.Elements().Select(e => e.Value));
            var blip = Assert.Single(anchor.Descendants(SpreadsheetImageTests.A + "blip"));
            Assert.DoesNotContain(blip.Attributes(), a => a.Name.LocalName == "embed");
            Assert.Single(blip.Descendants(XName.Get("svgBlip", "http://schemas.microsoft.com/office/drawing/2016/SVG/main")));
        });
    }

    internal static MemoryStream Source(bool document, string order, string dimensions, byte[] svg)
    {
        var names = order switch
        {
            "vector-raster" => new[] { "vector.svg", "image.png" }, "raster-vector" => ["image.png", "vector.svg"],
            "vector-only" => ["vector.svg"], "raster-only" => ["image.png"], "two-rasters" => ["image.png", "image.png"],
            "two-vectors" => ["vector.svg", "other.svg"], _ => throw new ArgumentException(nameof(order))
        };
        var children = string.Concat(names.Select(n => "<draw:image xlink:href=\"Pictures/" + n + "\" xlink:type=\"simple\"/>"));
        var frame = "<draw:frame xmlns:draw=\"" + SpreadsheetImageTests.Draw + "\" draw:name=\"picture\" " + (document ? "draw:style-name=\"I\" text:anchor-type=\"as-char\" " : "text:anchor-type=\"paragraph\" ") + dimensions + ">" + children + "<svg:title>Vector title</svg:title><svg:desc>Original description</svg:desc></draw:frame>";
        var input = document ? TextDocumentImageTests.ImagePackage("<text:p>keep" + frame + "</text:p>", TextDocumentImageTests.InlineStyle, "", TextDocumentImageTests.Png, "image/png")
            : SpreadsheetImageTests.Source(SpreadsheetImageTests.Table(SpreadsheetImageTests.Cell("<text:p>keep</text:p>" + frame, "", "")), "", TextDocumentImageTests.Png, "image/png");
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            Add("Pictures/vector.svg", svg); Add("Pictures/other.svg", Encoding.UTF8.GetBytes(Svg.Replace("#cc2200", "#0022cc", StringComparison.Ordinal)));
            void Add(string name, byte[] bytes)
            {
                XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0"; var manifest = SpreadsheetConversionTests.ReadXml(zip, "META-INF/manifest.xml");
                manifest.Root?.Add(new XElement(m + "file-entry", new XAttribute(m + "full-path", name), new XAttribute(m + "media-type", "image/svg+xml")));
                zip.GetEntry("META-INF/manifest.xml")?.Delete(); using (var stream = zip.CreateEntry("META-INF/manifest.xml").Open()) { manifest.Save(stream); }
                using var payload = zip.CreateEntry(name).Open(); payload.Write(bytes);
            }
        }
        input.Position = 0; return input;
    }

    internal static async Task Inspect(bool document, byte[] bytes, bool vector, bool fallback, byte[] svg)
    {
        await WithFile(document, bytes, path =>
        {
            Assert.Empty(TargetValidation.Validate(path)); var primary = vector ? new PicturePart("image/svg+xml", Hash(svg)) : new("image/png", Hash(TextDocumentImageTests.Png));
            var compatible = fallback ? new PicturePart("image/png", Hash(TextDocumentImageTests.Png)) : null;
            if (document)
            {
                var actual = DocumentPictures.Read(path); Assert.Empty(actual.Errors); var picture = Assert.Single(actual.Placements);
                Assert.Equal(primary.Media, picture.Media); Assert.Equal(primary.Sha256, picture.Sha256); Assert.Equal(compatible, picture.Fallback);
                Assert.Equal("picture", picture.Name); Assert.Equal("Vector title", picture.Title); Assert.Equal("Original description", picture.Description);
                Assert.Equal(609600, picture.Width); Assert.Equal(304800, picture.Height); Assert.Equal(4, picture.Offset); Assert.True(picture.Inline); Assert.Equal(3, actual.Parts.Count);
            }
            else
            {
                var placement = new { name = "picture", title = "Vector title", description = "Original description", anchor = "oneCell", imageSha256 = primary.Sha256, fallback = compatible, flipHorizontal = false, flipVertical = false, start = new long[] { 0, 0, 0, 0 }, extent = new long[] { 609600, 304800 } };
                var media = new[] { new { type = "image/png", sha256 = Hash(TextDocumentImageTests.Png) }, new { type = "image/svg+xml", sha256 = Hash(svg) }, new { type = "image/svg+xml", sha256 = Hash(Encoding.UTF8.GetBytes(Svg.Replace("#cc2200", "#0022cc", StringComparison.Ordinal))) } };
                Assert.Empty(SpreadsheetPictures.Check(path, JsonSerializer.SerializeToElement(new { pictures = new { sheets = new[] { new { sheet = "Pictures", placements = new[] { placement } } }, media } })));
            }
            using var zip = ZipFile.OpenRead(path); var raw = zip.Entries.Where(e => e.FullName.EndsWith(".svg", StringComparison.Ordinal)).Select(e => { using var stream = e.Open(); using var copy = new MemoryStream(); stream.CopyTo(copy); return copy.ToArray(); }).ToArray();
            Assert.Contains(raw, data => data.SequenceEqual(svg)); Assert.Equal(2, raw.Length);
        });
    }
    internal static string Hash(byte[] bytes) => System.Convert.ToHexString(SHA256.HashData(bytes));
    internal static async Task<byte[]> Convert(bool document, MemoryStream input)
    { using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); await Run(document, input, output, UnsupportedContentHandling.Strict, budget, new SpreadsheetConversionTests.DiagnosticSink()); Assert.Equal(0, budget.Current); return output.ToArray(); }
    internal static Task Run(bool document, Stream input, Stream output, UnsupportedContentHandling policy, IMemoryBudget budget, IConversionDiagnosticSink sink)
        => document ? TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None) : SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
    internal static async Task WithFile(bool document, byte[] bytes, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (document ? ".docx" : ".xlsx"));
        try { await File.WriteAllBytesAsync(path, bytes); inspect(path); } finally { File.Delete(path); }
    }
}

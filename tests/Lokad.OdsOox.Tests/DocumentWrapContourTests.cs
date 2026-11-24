using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentWrapContourTests
{
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private const string Triangle = "0,0 100,50 0,100";

    [Theory]
    [InlineData("parallel", "outside", "wrapTight", "bothSides")]
    [InlineData("left", "full", "wrapThrough", "left")]
    [InlineData("right", "outside", "wrapTight", "right")]
    [InlineData("biggest", "full", "wrapThrough", "largest")]
    public async Task PictureContourRetainsEditedPolygonAndSide(string side, string mode, string targetKind, string targetSide)
    {
        using var source = Picture(Contour("0,0 100,0 100,100 50,50 0,100", "0 0 100 100", "160px", "96px"),
            "style:wrap=\"" + side + "\" style:wrap-contour=\"true\" style:wrap-contour-mode=\"" + mode + "\"",
            "paragraph", "80pt", "45pt", false);
        await DocumentLayoutSettingsTests.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var anchor = Assert.Single(Read(zip, "word/document.xml").Descendants(Wp + "anchor"));
            var wrap = Assert.Single(anchor.Elements(Wp + targetKind));
            Assert.Equal(targetSide, (string?)wrap.Attribute("wrapText"));
            var polygon = Assert.Single(wrap.Elements(Wp + "wrapPolygon"));
            Assert.Equal("1", (string?)polygon.Attribute("edited"));
            Assert.Equal(Wp + "start", polygon.Elements().First().Name);
            Assert.All(polygon.Elements().Skip(1), node => Assert.Equal(Wp + "lineTo", node.Name));
            Assert.Equal(new[] { (0, 0), (21600, 0), (21600, 21600), (10800, 10800), (0, 21600), (0, 0) },
                polygon.Elements().Select(Point));
            var view = DocumentPictures.Read(path);
            Assert.Empty(view.Errors);
            var picture = Assert.Single(view.Placements);
            Assert.Equal(System.Convert.ToHexString(SHA256.HashData(TextDocumentImageTests.Png)), picture.Sha256, ignoreCase: true);
        });
    }

    [Theory]
    [InlineData("80pt", "45pt")]
    [InlineData("120pt", "30pt")]
    public async Task PhysicalContourUsesOriginalImageSizeAcrossFrameResizes(string width, string height)
    {
        // The JFIF image is 192 by 128 pixels at 120 DPI. The declared contour viewport covers its left half.
        using var source = Picture(Contour("-10,-20 90,30 -10,80 -10,-20", "-10 -20 100 100", "0.8in", "76.8pt"),
            "style:wrap-contour=\"1\"", "paragraph", width, height, true);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)), ZipArchiveMode.Read);
        var document = Read(zip, "word/document.xml");
        var wrap = Assert.Single(document.Descendants(Wp + "wrapPolygon"));
        Assert.Equal(new[] { (0, 0), (10800, 10800), (0, 21600), (0, 0) }, wrap.Elements().Select(Point));
    }

    [Theory]
    [InlineData("style:wrap-contour=\"false\"", "paragraph", "160px", false)]
    [InlineData("style:wrap-contour=\"true\"", "as-char", "160px", false)]
    [InlineData("style:wrap-contour=\"true\"", "paragraph", "2in", false)]
    [InlineData("style:wrap-contour=\"true\"", "paragraph", "160px", true)]
    public async Task UnmappedPolygonRequiresLossPermissionAndKeepsThePicture(string style, string anchor, string width, bool recreate)
    {
        using var source = Picture(Contour(Triangle, "0 0 100 100", width, width.EndsWith("px", StringComparison.Ordinal) ? "96px" : "1in",
            recreate), style, anchor, "80pt", "45pt", false);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("frame contour", error.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var baseline = Picture("", "", anchor, "80pt", "45pt", false);
        Assert.Equal(await ConvertBytes(baseline), bytes);
    }

    [Theory]
    [InlineData("0,0 1,q 0,100", "0 0 100 100")]
    [InlineData("0,0 0,100", "0 0 100 100")]
    [InlineData(Triangle, "0 0 100 0")]
    public async Task MalformedContourGeometryFailsUnderLossPermission(string points, string viewBox)
    {
        using var source = Picture(Contour(points, viewBox, "160px", "96px"), "style:wrap-contour=\"true\"",
            "paragraph", "80pt", "45pt", false);
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
    }

    [Fact]
    public async Task ContourAdmissionAndCancellationRefund()
    {
        using var source = Picture(Contour(Triangle, "0 0 100 100", "160px", "96px"),
            "style:wrap-contour=\"true\"", "paragraph", "80pt", "45pt", false);
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task ShapeContoursWithoutPictureGeometryRequireLossPermission()
    {
        using var source = Package(DocumentDrawingPageCaptureTests.Place("paragraph", 0, 0, false),
            DocumentDrawingPageCaptureTests.GraphicProperties("style:wrap=\"parallel\" style:wrap-contour=\"true\""), "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("Contour wrapping on document shapes", error.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContourPathWarningCoversItsPictureFallback()
    {
        using var source = Picture(PathContour("M0 0 Q160 0 160 48 L0 96 Z"), "style:wrap-contour=\"true\"", "paragraph", "80pt", "45pt", false);
        var sink = new DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("frame contour path", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var baseline = Picture("", "", "paragraph", "80pt", "45pt", false);
        Assert.Equal(await ConvertBytes(baseline), bytes);
    }

    [Theory]
    [InlineData("M0 0 L160 48 L0 96 Z", "0 0 160 96", "0,0 160,48 0,96")]
    [InlineData("m-10,-20 160,48-160,48z", "-10 -20 160 96", "0,0 160,48 0,96")]
    [InlineData("M0 0L1.6e2 48H80V72L0 96z", "0 0 160 96", "0,0 160,48 80,48 80,72 0,96")]
    [InlineData("M0 0L160 48 0 96 0 0", "0 0 160 96", "0,0 160,48 0,96")]
    [InlineData("M0 .000000000931322574615478515625 L160 48.000000001 L0 96 Z", "0 0 160 96", "0,0 160,48 0,96")]
    public async Task ClosedContourPathProducesTheEquivalentNativePolygon(string path, string box, string points)
    {
        const string style = "style:wrap-contour=\"true\" style:wrap-contour-mode=\"outside\"";
        using var baseline = Picture(Contour(points, "0 0 160 96", "160px", "96px"), style, "paragraph", "80pt", "45pt", false);
        using var input = Picture(PathContour(path, box), style, "paragraph", "80pt", "45pt", false);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(input));
    }

    [Theory]
    [InlineData("M0 0L160 48 0 96")]
    [InlineData("m0 0h160v96l-80-48 -80 48")]
    public async Task ImplicitlyClosedContourPathMatchesExplicitClose(string path)
    {
        const string style = "style:wrap-contour=\"true\" style:wrap-contour-mode=\"full\"";
        using var explicitClose = Picture(PathContour(path + "z"), style, "paragraph", "80pt", "45pt", false);
        using var implicitClose = Picture(PathContour(path), style, "paragraph", "80pt", "45pt", false);
        Assert.Equal(await ConvertBytes(explicitClose), await ConvertBytes(implicitClose));
    }

    [Theory]
    [InlineData("M0 0L65 25 0 50zM90 50L160 72 90 96z")]
    [InlineData("M0 0L65 25 0 50M90 50L160 72 90 96")]
    [InlineData("M0 0L160 48 80 24")]
    [InlineData("M0 0L160 48")]
    [InlineData("M0 0L160 48 0 96zl160 48 0 48z")]
    [InlineData("M0 0A80 48 0 0 1 160 48L0 96z")]
    public async Task UnqualifiedContourPathRetainsOneLossDiagnosticAndSquareWrap(string path)
    {
        using var source = Picture(PathContour(path), "style:wrap-contour=\"true\"", "paragraph", "80pt", "45pt", false);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("frame contour path", error.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var baseline = Picture("", "", "paragraph", "80pt", "45pt", false);
        Assert.Equal(await ConvertBytes(baseline), bytes);
    }

    [Fact]
    public async Task MalformedContourPathFailsUnderLossPermission()
    {
        using var source = Picture(PathContour("M0 0 L160 Z"), "style:wrap-contour=\"true\"", "paragraph", "80pt", "45pt", false);
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
    }

    [Fact]
    public async Task ContourPathParserAndProjectionAdmissionAndCancellationRefund()
    {
        using var source = Picture(PathContour("M0 0 L160 48 0 96 Z"), "style:wrap-contour=\"true\"", "paragraph", "80pt", "45pt", false);
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), Convert, 32 * 1024 * 1024);
    }

    private static string PathContour(string path) => PathContour(path, "0 0 160 96");

    private static string PathContour(string path, string box) => "<draw:contour-path svg:width=\"160px\" svg:height=\"96px\" svg:viewBox=\""
        + box + "\" svg:d=\"" + path + "\"/>";

    private static (int X, int Y) Point(XElement element) => ((int?)element.Attribute("x") ?? -1, (int?)element.Attribute("y") ?? -1);

    private static string Contour(string points, string viewBox, string width, string height, bool recreate = false)
        => "<draw:contour-polygon draw:points=\"" + points + "\" svg:viewBox=\"" + viewBox + "\" svg:width=\"" + width
            + "\" svg:height=\"" + height + "\" draw:recreate-on-edit=\"" + (recreate ? "true" : "false") + "\"/>";

    private static MemoryStream Picture(string contour, string style, string anchor, string width, string height, bool jpeg)
        => TextDocumentImageTests.ImagePackage("<text:p>Before<draw:frame draw:style-name=\"Picture\" text:anchor-type=\"" + anchor
            + "\" svg:width=\"" + width + "\" svg:height=\"" + height + "\"><draw:image xlink:href=\"Pictures/image.png\"/>"
            + contour + "</draw:frame>After</text:p>",
            "<style:style style:name=\"Picture\" style:family=\"graphic\"><style:graphic-properties " + style + "/></style:style>",
            "", jpeg ? TextDocumentImageTests.Jpeg : TextDocumentImageTests.Png, jpeg ? "image/jpeg" : "image/png");
}

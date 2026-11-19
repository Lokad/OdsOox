using System.IO.Compression;
using System.IO.Packaging;
using System.Security.Cryptography;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PackageThumbnailTests
{
    private const string SourcePart = "Thumbnails/thumbnail.png";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PackageThumbnailAndDrawingRolesHaveDistinctNativeBindings(bool document, bool referenced)
    {
        var png = TextDocumentImageTests.Png;
        using var source = Source(document, referenced, png, "image/png");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Convert(source, output, document, UnsupportedContentHandling.Strict, budget, sink);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);

        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (document ? ".docx" : ".xlsx"));
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            Assert.Empty(TargetValidation.Validate(path));
            AssertThumbnail(path, System.Convert.ToHexString(SHA256.HashData(png)));
            using var zip = ZipFile.OpenRead(path);
            var images = zip.Entries.Where(entry => entry.FullName.StartsWith(document ? "word/media/" : "xl/media/", StringComparison.Ordinal));
            if (referenced)
            {
                var media = Assert.Single(images);
                using var drawing = media.Open();
                Assert.Equal(SHA256.HashData(png), SHA256.HashData(drawing));
                var storyPart = document ? "word/document.xml" : "xl/drawings/drawing1.xml";
                var story = TextDocumentConversionTests.Read(zip, storyPart);
                XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                var id = (string?)Assert.Single(story.Descendants(SpreadsheetImageTests.A + "blip")).Attribute(r + "embed");
                Assert.NotNull(id);
                var errors = new List<string>();
                Assert.Equal(media.FullName, DocumentPackage.RelatedPart(zip, storyPart, "image", id, errors, true));
                Assert.Empty(errors);
            }
            else
            {
                Assert.Empty(images);
                if (document)
                {
                    var relationships = TextDocumentConversionTests.Read(zip, "word/_rels/document.xml.rels");
                    Assert.DoesNotContain(relationships.Root?.Elements() ?? [], relation =>
                        ((string?)relation.Attribute("Type"))?.EndsWith("/image", StringComparison.Ordinal) == true);
                }
                else { Assert.Null(zip.GetEntry("xl/drawings/drawing1.xml")); }
            }
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task InvalidThumbnailDeclarationsAndContainersFailUnderBothPolicies(bool document, bool badMediaType)
    {
        using var source = Source(document, false, badMediaType ? TextDocumentImageTests.Png : TextDocumentImageTests.Jpeg,
            badMediaType ? "image/jpeg" : "image/png");
        foreach (var handling in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var exception = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, output, document, handling, budget, sink));
            Assert.Equal(ConversionFailure.InvalidInput, exception.Failure);
            Assert.Equal(badMediaType ? "META-INF/manifest.xml" : SourcePart, exception.Diagnostic.Part);
            Assert.Same(exception.Diagnostic, Assert.Single(sink.Diagnostics));
            Assert.Equal(0, budget.Current);
            source.Position = 0;
        }
    }

    [Fact]
    public async Task ReferencedThumbnailCopiesReleaseBothImageAdmissions()
    {
        using var source = Source(false, true, TextDocumentImageTests.Png, "image/png");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    internal static void AssertThumbnail(string path, string? sha256)
    {
        using var container = Package.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using OpenXmlPackage package = path.EndsWith(".docx", StringComparison.Ordinal)
            ? WordprocessingDocument.Open(container) : SpreadsheetDocument.Open(container);
        var parts = package.GetPartsOfType<ThumbnailPart>();
        if (sha256 is null) { Assert.Empty(parts); return; }
        var part = Assert.Single(parts);
        Assert.Equal("image/png", part.ContentType);
        using var payload = part.GetStream(FileMode.Open, FileAccess.Read);
        Assert.Equal(sha256, System.Convert.ToHexString(SHA256.HashData(payload)));
    }

    private static Task Convert(Stream source, Stream output, bool document, UnsupportedContentHandling handling,
        IMemoryBudget budget, IConversionDiagnosticSink sink) => document
        ? TextDocumentConverter.ConvertAsync(source, output, new(handling), budget, sink, CancellationToken.None)
        : SpreadsheetConverter.ConvertAsync(source, output, new(handling), budget, sink, CancellationToken.None);

    private static MemoryStream Source(bool document, bool referenced, byte[] image, string media)
    {
        const string extent = "svg:width=\"12pt\" svg:height=\"12pt\"";
        var frame = !referenced ? "" : (document ? TextDocumentImageTests.Frame(extent)
            : SpreadsheetImageTests.Frame(extent)).Replace("Pictures/image.png", SourcePart, StringComparison.Ordinal);
        var source = document
            ? TextDocumentConversionTests.Package("<text:p>Preview control" + frame + "</text:p>", referenced ? TextDocumentImageTests.InlineStyle : "", "")
            : SpreadsheetStyleTests.Package("", "", SpreadsheetImageTests.Table(SpreadsheetImageTests.Cell(frame, "", "office:value-type=\"float\" office:value=\"23\"")));
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            const string part = "META-INF/manifest.xml";
            var manifest = TextDocumentConversionTests.Read(zip, part);
            XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            manifest.Root?.Add(new XElement(m + "file-entry", new XAttribute(m + "full-path", SourcePart), new XAttribute(m + "media-type", media)));
            zip.GetEntry(part)?.Delete();
            using (var stream = zip.CreateEntry(part).Open()) { manifest.Save(stream); }
            using var payload = zip.CreateEntry(SourcePart).Open();
            payload.Write(image);
        }
        source.Position = 0;
        return source;
    }
}

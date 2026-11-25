using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Packaging;
using System.Runtime.InteropServices;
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
    public async Task ThumbnailRegenerationPolicyLeavesTheSavedPreviewIntact(bool document, bool active)
    {
        using var baseline = Source(document, false, TextDocumentImageTests.Png, "image/png");
        using var source = Source(document, false, TextDocumentImageTests.Png, "image/png");
        AddSavePolicy(baseline, "");
        AddSavePolicy(source, DocumentSettingsTests.Item("SaveThumbnail", "boolean", active ? "true" : " 0 "));
        using var expected = new MemoryStream(); using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Convert(baseline, expected, document, UnsupportedContentHandling.Strict, budget, sink);
        Assert.Empty(sink.Diagnostics);

        if (active)
        {
            using var rejected = new MemoryStream();
            var error = await Assert.ThrowsAsync<ConversionException>(() =>
                Convert(source, rejected, document, UnsupportedContentHandling.Strict, budget, sink));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal("settings.xml", error.Diagnostic.Part);
            Assert.Contains("SaveThumbnail=true", error.Diagnostic.Message, StringComparison.Ordinal);
            Assert.Same(error.Diagnostic, Assert.Single(sink.Diagnostics));
            Assert.Equal(0, budget.Current);
            sink.Diagnostics.Clear();
            source.Position = 0;
            await Convert(source, output, document, UnsupportedContentHandling.AllowLossy, budget, sink);
            Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        }
        else
        {
            await Convert(source, output, document, UnsupportedContentHandling.Strict, budget, sink);
            Assert.Empty(sink.Diagnostics);
        }
        Assert.Equal(expected.ToArray(), output.ToArray());
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false, "short", "0", false)]
    [InlineData(true, "short", "0", false)]
    [InlineData(false, "boolean", "off", false)]
    [InlineData(true, "boolean", "off", false)]
    [InlineData(false, "boolean", "false", true)]
    [InlineData(true, "boolean", "false", true)]
    public async Task ThumbnailRegenerationRequiresAUniqueBoolean(bool document, string type, string value, bool duplicate)
    {
        using var source = Source(document, false, TextDocumentImageTests.Png, "image/png");
        var flag = DocumentSettingsTests.Item("SaveThumbnail", type, value);
        AddSavePolicy(source, duplicate ? flag + flag : flag);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, output, document, policy, budget, sink));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal("settings.xml", error.Diagnostic.Part);
            Assert.Same(error.Diagnostic, Assert.Single(sink.Diagnostics));
            Assert.Equal(0, budget.Current);
            source.Position = 0;
        }
    }

    private static void AddSavePolicy(MemoryStream source, string policy)
        => DocumentSettingsTests.AddSettings(source, DocumentSettingsTests.Group("configuration-settings", policy));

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

    [Fact]
    public async Task AnUnchangedPngDoesNotQualifyADetachedMetafileImage()
    {
        var png = TextDocumentImageTests.Png;
        using var source = Source(true, false, png, "image/png");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try
        {
            await File.WriteAllBytesAsync(path, await TextDocumentConversionTests.ConvertBytes(source));
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = Assert.Single(zip.Entries, candidate => candidate.FullName.EndsWith("/thumbnail.emf", StringComparison.Ordinal));
                var name = part.FullName;
                byte[] bytes;
                using (var input = part.Open()) { bytes = ReadAll(input); }
                var drawing = Assert.Single(PlusRecords(bytes), record => (Word(record.Span) & 0xFFFF) == 0x401A);
                Assert.True(MemoryMarshal.TryGetArray(drawing, out var recordBytes));
                bytes[recordBytes.Offset + 2] ^= 1;
                part.Delete();
                using var updated = zip.CreateEntry(name).Open();
                updated.Write(bytes);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertThumbnail(path, System.Convert.ToHexString(SHA256.HashData(png))));
        }
        finally { File.Delete(path); }
    }

    internal static void AssertThumbnail(string path, string? sha256)
    {
        using var container = Package.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using OpenXmlPackage package = path.EndsWith(".docx", StringComparison.Ordinal)
            ? WordprocessingDocument.Open(container) : SpreadsheetDocument.Open(container);
        var parts = package.GetPartsOfType<ThumbnailPart>();
        if (sha256 is null) { Assert.Empty(parts); return; }
        var part = Assert.Single(parts);
        Assert.Equal("image/x-emf", part.ContentType);
        using var payload = part.GetStream(FileMode.Open, FileAccess.Read);
        var previews = PlusRecords(ReadAll(payload)).ToArray();
        var bitmap = Assert.Single(previews, record => (Word(record.Span) & 0xFFFF) == 0x4008).Span;
        var draw = Assert.Single(previews, record => (Word(record.Span) & 0xFFFF) == 0x401A).Span;
        Assert.Equal(5U, Word(bitmap) >> 24);
        Assert.Equal(1U, Word(bitmap[16..]));
        Assert.Equal(1U, Word(bitmap[36..]));
        Assert.Equal((Word(bitmap) >> 16) & 255, (Word(draw) >> 16) & 255);
        Assert.Equal(2U, Word(draw[16..]));

        var image = bitmap[40..];
        Assert.True(image[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
        var width = BinaryPrimitives.ReadUInt32BigEndian(image[16..]);
        var height = BinaryPrimitives.ReadUInt32BigEndian(image[20..]);
        Assert.Equal(width, Word(bitmap[20..]));
        Assert.Equal(height, Word(bitmap[24..]));
        Assert.Equal((float)width, BinaryPrimitives.ReadSingleLittleEndian(draw[28..]));
        Assert.Equal((float)height, BinaryPrimitives.ReadSingleLittleEndian(draw[32..]));
        Assert.Equal((float)width, BinaryPrimitives.ReadSingleLittleEndian(draw[44..]));
        Assert.Equal((float)height, BinaryPrimitives.ReadSingleLittleEndian(draw[48..]));
        var pngEnd = 8;
        while (true)
        {
            var chunk = image[pngEnd..];
            pngEnd += checked(12 + BinaryPrimitives.ReadInt32BigEndian(chunk));
            if (chunk[4..8].SequenceEqual("IEND"u8)) { break; }
        }
        Assert.InRange(image.Length - pngEnd, 0, 3);
        Assert.Equal(sha256, System.Convert.ToHexString(SHA256.HashData(image[..pngEnd])));
    }

    private static IEnumerable<ReadOnlyMemory<byte>> PlusRecords(byte[] source)
    {
        Assert.Equal(1U, Word(source));
        Assert.Equal(0x464D4520U, Word(source.AsSpan(40)));
        Assert.Equal((uint)source.Length, Word(source.AsSpan(48)));
        var offset = 0;
        var last = 0U;
        while (offset < source.Length)
        {
            last = Word(source.AsSpan(offset));
            var recordLength = checked((int)Word(source.AsSpan(offset + 4)));
            Assert.InRange(recordLength, 8, source.Length - offset);
            if (last == 70 && Word(source.AsSpan(offset + 12)) == 0x2B464D45)
            {
                var end = offset + 12 + checked((int)Word(source.AsSpan(offset + 8)));
                Assert.InRange(end, offset + 16, offset + recordLength);
                for (var start = offset + 16; start < end;)
                {
                    var length = checked((int)Word(source.AsSpan(start + 4)));
                    Assert.InRange(length, 12, end - start);
                    yield return source.AsMemory(start, length);
                    start += length;
                }
            }
            offset += recordLength;
        }
        Assert.Equal(14U, last);
    }

    private static uint Word(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes);

    private static byte[] ReadAll(Stream input)
    {
        using var bytes = new MemoryStream();
        input.CopyTo(bytes);
        return bytes.ToArray();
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

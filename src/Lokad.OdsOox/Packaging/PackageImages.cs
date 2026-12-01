using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record PackageImage(string Source, string Media, string Part, string Relationship)
{
    public ImageMetrics Metrics { get; set; } = ImageMetrics.Unspecified;
    public bool IsSvg => Media == "image/svg+xml";
}

internal sealed class PackageImages : IDisposable
{
    private readonly OdfPackage package;
    private readonly IMemoryBudget budget;
    private readonly ConversionContext context;
    private readonly IMemoryReservation memory;
    private readonly Dictionary<string, PackageImage> images = new(StringComparer.Ordinal);
    private readonly Dictionary<GeneratedRectangle, PackageImage> generatedRectangles = [];
    private readonly PackageImage? thumbnail;
    private bool thumbnailReferencedAsImage;
    private uint drawingId;
    public IEnumerable<PackageImage> Parts => thumbnail is null || thumbnailReferencedAsImage
        ? images.Values : images.Values.Where(image => !ReferenceEquals(image, thumbnail));
    public IEnumerable<PackageImage> GeneratedParts => generatedRectangles.Values;

    public PackageImages(OdfPackage package, IMemoryBudget budget, ConversionContext context)
    {
        this.package = package;
        this.budget = budget;
        this.context = context;
        memory = context.Reserve(budget, 0);
        long retained = 0;
        foreach (var (name, media) in package.Images)
        {
            retained = checked(retained + 1024 + name.Length * 4L);
            context.Grow(memory, checked((retained + 65535) / 65536 * 65536));
            var ordinal = images.Count.ToString(CultureInfo.InvariantCulture);
            var extension = media switch { "image/png" => ".png", "image/jpeg" => ".jpg", _ => ".svg" };
            var image = new PackageImage(name, media, "media/image" + ordinal + extension, "i" + ordinal);
            images.Add(name, image);
            if (name == OdfPackage.ThumbnailPath) { thumbnail = image; }
        }
    }

    public PackageImage? Reference(string href)
    {
        var part = OdfMemberReference.Resolve(package, href, "image", context);
        if (part is null) { return null; }
        if (!images.TryGetValue(part, out var image))
        { context.Unsupported("This image media type has no implemented native mapping; the image is omitted."); return null; }
        if (ReferenceEquals(image, thumbnail)) { thumbnailReferencedAsImage = true; }
        return image;
    }

    public uint NextDrawingId(uint count = 1)
    {
        if (count > uint.MaxValue - drawingId) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Native drawing identifiers exceed the unsigned integer range."); }
        var first = drawingId + 1;
        drawingId += count;
        return first;
    }

    public PackageImage AddGeneratedRectangle(int width, int height, string color)
    {
        var rectangle = new GeneratedRectangle(width, height, color);
        if (generatedRectangles.TryGetValue(rectangle, out var reused)) { return reused; }
        context.Grow(memory, checked(memory.Bytes + 1024));
        var ordinal = generatedRectangles.Count.ToString(CultureInfo.InvariantCulture);
        var image = new PackageImage("", "image/svg+xml", "media/note-rectangle" + ordinal + ".svg", "noteRectangle" + ordinal);
        generatedRectangles.Add(rectangle, image);
        return image;
    }

    // Note drawings are known only after the authored media has already streamed.
    public async Task WriteGeneratedRectanglesAsync(StreamingZipWriter archive, string directory)
    {
        if (generatedRectangles.Count == 0) { return; }
        using var scratch = context.Reserve(budget, 4096);
        foreach (var (rectangle, image) in generatedRectangles)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            // Use one view-box unit per point, as in the inline SVG control.
            var width = (rectangle.Width / 12700m).ToString(CultureInfo.InvariantCulture);
            var height = (rectangle.Height / 12700m).ToString(CultureInfo.InvariantCulture);
            var svg = $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" viewBox=\"0 0 {width} {height}\">"
                + $"<rect x=\"0\" y=\"0\" width=\"{width}\" height=\"{height}\" fill=\"#{rectangle.Color}\"/></svg>";
            await using var target = await archive.OpenPartAsync(directory + "/" + image.Part).ConfigureAwait(false);
            await target.WriteAsync(Encoding.UTF8.GetBytes(svg), context.CancellationToken).ConfigureAwait(false);
        }
    }

    // Media precedes content XML, so no content reader shares the package's cursor.
    // Header metrics become available without retaining or decoding a raster payload.
    public async Task WritePartsAsync(StreamingZipWriter archive, string directory)
    {
        if (images.Count == 0) { return; }
        using var scratch = context.Reserve(budget, 320 * 1024);
        var buffer = new byte[65536];
        foreach (var image in images.Values)
        {
            var part = ReferenceEquals(image, thumbnail) ? ThumbnailMetafile.Part : directory + "/" + image.Part;
            await WritePartAsync(archive, part, image, buffer).ConfigureAwait(false);
        }
    }

    // An explicit drawing reference needs a distinct image part. The two relationship
    // types must remain usable by consumers that assign one part type to each URI.
    public async Task WriteReferencedThumbnailAsync(StreamingZipWriter archive, string directory)
    {
        if (!thumbnailReferencedAsImage || thumbnail is null) { return; }
        using var scratch = context.Reserve(budget, 320 * 1024);
        await WritePartAsync(archive, directory + "/" + thumbnail.Part, thumbnail, new byte[65536]).ConfigureAwait(false);
    }

    private async Task WritePartAsync(StreamingZipWriter archive, string part, PackageImage image, byte[] buffer)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        await using var source = await package.OpenPartAsync(image.Source).ConfigureAwait(false);
        await using var destination = await archive.OpenPartAsync(part).ConfigureAwait(false);
        if (image.IsSvg)
        {
            // Parse only the XML container. Neither rendering nor resource resolution
            // belongs in the converter; the original encoded SVG bytes stay intact.
            using var copy = new ImageCopyStream(source, destination);
            await using var xml = new XmlPart(copy, budget, context);
            var root = false;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType != XmlNodeType.Element || root) { continue; }
                if (!xml.Is("http://www.w3.org/2000/svg", "svg")) { context.Invalid("An SVG image requires an svg root in the SVG namespace."); }
                root = true;
            }
            if (!root) { context.Invalid("An SVG image has no document element."); }
            return;
        }
        var validator = new ImageContainer(image.Media, context);
        var token = context.CancellationToken;
        var count = await source.ReadAtLeastAsync(buffer, buffer.Length, false, token).ConfigureAwait(false);
        validator.Append(buffer.AsSpan(0, count));
        ThumbnailMetafile? preview = null;
        if (part == ThumbnailMetafile.Part)
        {
            var (width, height) = validator.Dimensions;
            preview = ThumbnailMetafile.Create(width, height, package.PartLength(image.Source), context);
            await destination.WriteAsync(preview.Value.Header, token).ConfigureAwait(false);
        }
        while (count != 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            count = await source.ReadAtLeastAsync(buffer, buffer.Length, false, token).ConfigureAwait(false);
            validator.Append(buffer.AsSpan(0, count));
        }
        image.Metrics = validator.Finish();
        if (preview is { } metafile) { await destination.WriteAsync(metafile.Trailer, token).ConfigureAwait(false); }
    }

    public async Task WriteThumbnailRelationshipAsync(XmlWriter writer)
    {
        if (thumbnail is null) { return; }
        const string relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
        await writer.WriteStartElementAsync(null, "Relationship", relationships).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Id", null, "rIdThumbnail").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Type", null, relationships + "/metadata/thumbnail").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Target", null, ThumbnailMetafile.Part).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public async Task WriteThumbnailContentTypeAsync(XmlWriter writer)
    {
        if (thumbnail is null) { return; }
        const string types = "http://schemas.openxmlformats.org/package/2006/content-types";
        await writer.WriteStartElementAsync(null, "Override", types).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "PartName", null, "/" + ThumbnailMetafile.Part).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "ContentType", null, ThumbnailMetafile.Media).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public void Dispose() => memory.Dispose();

    private readonly record struct GeneratedRectangle(int Width, int Height, string Color);
}

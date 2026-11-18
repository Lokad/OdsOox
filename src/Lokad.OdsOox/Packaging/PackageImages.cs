using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record PackageImage(string Source, string Media, string Part, string Relationship)
{
    public ImageMetrics Metrics { get; set; } = new(0, 0, 96, 96);
    public bool IsSvg => Media == "image/svg+xml";
}

internal sealed class PackageImages : IDisposable
{
    private readonly OdfPackage package;
    private readonly IMemoryBudget budget;
    private readonly ConversionContext context;
    private readonly IMemoryReservation memory;
    private readonly Dictionary<string, PackageImage> images = new(StringComparer.Ordinal);
    private uint drawingId;
    public IEnumerable<PackageImage> Parts => images.Values;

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
            images.Add(name, new(name, media, "media/image" + ordinal + extension, "i" + ordinal));
        }
    }

    public PackageImage? Reference(string href)
    {
        var part = OdfMemberReference.Resolve(package, href, "image", context);
        if (part is null) { return null; }
        if (!images.TryGetValue(part, out var image))
        { context.Unsupported("This image media type has no implemented native mapping; the image is omitted."); return null; }
        return image;
    }

    public uint NextDrawingId(uint count = 1)
    {
        if (count > uint.MaxValue - drawingId) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Native drawing identifiers exceed the unsigned integer range."); }
        var first = drawingId + 1;
        drawingId += count;
        return first;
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
            context.CancellationToken.ThrowIfCancellationRequested();
            await using var source = await package.OpenPartAsync(image.Source).ConfigureAwait(false);
            await using var destination = await archive.OpenPartAsync(directory + "/" + image.Part).ConfigureAwait(false);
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
                continue;
            }
            var validator = new ImageContainer(image.Media, context);
            int count;
            while ((count = await source.ReadAtLeastAsync(buffer, buffer.Length, false, context.CancellationToken).ConfigureAwait(false)) != 0)
            {
                validator.Append(buffer.AsSpan(0, count));
                await destination.WriteAsync(buffer.AsMemory(0, count), context.CancellationToken).ConfigureAwait(false);
            }
            image.Metrics = validator.Finish();
        }
    }

    public void Dispose() => memory.Dispose();
}

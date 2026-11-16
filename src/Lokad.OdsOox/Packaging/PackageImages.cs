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
        if (href.Length == 0 || href.Any(c => c < ' ')) { context.Invalid("An image member IRI is empty or contains a control character."); }
        for (var index = 0; index < href.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (href[index] != '%') { continue; }
            if (index + 2 >= href.Length || !char.IsAsciiHexDigit(href[index + 1]) || !char.IsAsciiHexDigit(href[index + 2])) { context.Invalid("An image member IRI contains an invalid percent escape."); }
            var code = href.AsSpan(index + 1, 2);
            if (code.Equals("2f", StringComparison.OrdinalIgnoreCase) || code.Equals("5c", StringComparison.OrdinalIgnoreCase))
            { context.Unsupported("Encoded separators or dot segments in image member IRIs have no qualified mapping; the image is omitted."); return null; }
            index += 2;
        }
        foreach (var range in href.AsSpan().Split('/'))
        {
            var segment = href.AsSpan()[range];
            if (segment.Contains('%') && Uri.UnescapeDataString(segment.ToString()) is "." or "..")
            { context.Unsupported("Encoded dot segments in image member IRIs have no qualified mapping; the image is omitted."); return null; }
        }
        if (!Uri.TryCreate(href, UriKind.RelativeOrAbsolute, out var relative)) { context.Invalid("The image member IRI is invalid."); }
        if (relative.IsAbsoluteUri || href[0] == '/' || href.Contains('\\'))
        { context.Unsupported("External image sources are not fetched or mapped; the image is omitted."); return null; }
        if (!Uri.TryCreate(new Uri("https://package.invalid/odf/content.xml"), href, out var uri)) { context.Invalid("The image member IRI is invalid."); }
        if (!uri.AbsolutePath.StartsWith("/odf/", StringComparison.Ordinal) || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        { context.Unsupported("An image target outside the package, query or fragment has no implemented mapping; the image is omitted."); return null; }
        var part = Uri.UnescapeDataString(uri.AbsolutePath[5..]);
        if (!package.Contains(part)) { context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, "A referenced image package part is missing."); }
        if (!images.TryGetValue(part, out var image))
        { context.Unsupported("This image media type has no implemented native mapping; the image is omitted."); return null; }
        return image;
    }

    public uint NextDrawingId()
    {
        if (drawingId == uint.MaxValue) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Native drawing identifiers exceed the unsigned integer range."); }
        return ++drawingId;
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
            while ((count = await source.ReadAsync(buffer, context.CancellationToken).ConfigureAwait(false)) != 0)
            {
                validator.Append(buffer.AsSpan(0, count));
                await destination.WriteAsync(buffer.AsMemory(0, count), context.CancellationToken).ConfigureAwait(false);
            }
            image.Metrics = validator.Finish();
        }
    }

    public void Dispose() => memory.Dispose();
}

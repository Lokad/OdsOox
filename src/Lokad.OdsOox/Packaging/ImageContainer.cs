using System.Buffers.Binary;

namespace Lokad.OdsOox;

internal readonly record struct ImageMetrics(uint Width, uint Height, decimal DpiX, decimal DpiY,
    bool HasPhysicalDensity, bool HasExif, bool HasAnimationControl)
{
    public static readonly ImageMetrics Unspecified = new(0, 0, 96, 96, false, false, false);
    public bool IsSimpleOpaquePng { get; init; }
}

// Checks encoded containers and metadata while bytes are copied. It neither decodes pixels
// nor certifies compressed scan data. No storage is proportional to image dimensions.
internal sealed class ImageContainer(string media, ConversionContext context)
{
    private readonly byte[] header = new byte[32];
    private int state;
    private uint number;
    private uint remaining;
    private uint kind;
    private uint crc;
    private int captured;
    private uint width;
    private uint height;
    private decimal dpiX = 96;
    private decimal dpiY = 96;
    private bool hasPhysicalDensity;
    private bool hasExif;
    private bool hasAnimationControl;
    private bool opaquePngHeader;
    private bool hasOnlyBasicPngChunks = true;
    private bool imageData;
    private bool palette;
    private byte color;
    private bool ended;
    private byte marker;

    public void Append(ReadOnlySpan<byte> bytes)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (media == "image/png") { Png(bytes); }
        else { foreach (var value in bytes) { Jpeg(value); } }
    }

    public ImageMetrics Finish()
    {
        if (!ended || !imageData) { Bad(); }
        var dimensions = Dimensions;
        return new(dimensions.Width, dimensions.Height, dpiX, dpiY, hasPhysicalDensity, hasExif, hasAnimationControl)
        { IsSimpleOpaquePng = opaquePngHeader && hasOnlyBasicPngChunks };
    }

    public (uint Width, uint Height) Dimensions
    {
        get
        {
            if (width == 0 || height == 0) { Bad(); }
            return (width, height);
        }
    }

    private void Png(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        while (!bytes.IsEmpty)
        {
            if (ended) { Bad(); }
            if (state == 0)
            {
                if (bytes[0] != signature[captured++]) { Bad(); }
                bytes = bytes[1..];
                if (captured == 8) { captured = 0; state = 1; }
            }
            else if (state == 1 || state == 2 || state == 4)
            {
                number = (number << 8) | bytes[0];
                bytes = bytes[1..];
                if (++captured != 4) { continue; }
                captured = 0;
                if (state == 1)
                {
                    if (number > int.MaxValue) { Bad(); }
                    remaining = number; number = 0; state = 2;
                }
                else if (state == 2)
                {
                    kind = number;
                    BinaryPrimitives.WriteUInt32BigEndian(header, kind);
                    crc = ZipChecksum.Update(uint.MaxValue, header.AsSpan(0, 4));
                    if (width == 0 && kind != 0x49484452 || kind == 0x49484452 && width != 0) { Bad(); }
                    if (kind == 0x49484452 && remaining != 13 || kind == 0x49454e44 && (remaining != 0 || !imageData)) { Bad(); }
                    if (kind == 0x504c5445)
                    {
                        if (imageData || palette || remaining == 0 || remaining > 768 || remaining % 3 != 0) { Bad(); }
                        palette = true;
                    }
                    if (kind == 0x49444154) { if (color == 3 && !palette) { Bad(); } imageData = true; }
                    if ((header[0] & 32) == 0 && kind is not (0x49484452 or 0x504c5445 or 0x49444154 or 0x49454e44))
                    { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.UnsupportedInput, "The PNG contains an unknown critical chunk."); }
                    number = 0; state = remaining == 0 ? 4 : 3;
                }
                else
                {
                    if (number != ~crc) { Bad(); }
                    hasOnlyBasicPngChunks &= kind is 0x49484452 or 0x49444154 or 0x49454e44; // IHDR, IDAT, IEND.
                    if (kind == 0x49484452) { PngHeader(); }
                    else if (kind == 0x70485973 && capturedData == 9 && header[8] == 1)
                    {
                        var x = BinaryPrimitives.ReadUInt32BigEndian(header);
                        var y = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
                        if (x != 0 && y != 0)
                        { dpiX = x * 0.0254m; dpiY = y * 0.0254m; hasPhysicalDensity = true; }
                    }
                    hasExif |= kind == 0x65584966; // eXIf
                    hasAnimationControl |= kind == 0x6163544c; // acTL
                    ended = kind == 0x49454e44;
                    capturedData = 0; number = 0; state = 1;
                }
            }
            else
            {
                var count = (int)Math.Min(remaining, (uint)bytes.Length);
                var data = bytes[..count];
                crc = ZipChecksum.Update(crc, data);
                if (kind is 0x49484452 or 0x70485973)
                {
                    var copied = Math.Min(header.Length - capturedData, data.Length);
                    data[..copied].CopyTo(header.AsSpan(capturedData)); capturedData += copied;
                }
                bytes = bytes[count..]; remaining -= (uint)count;
                if (remaining == 0) { number = 0; state = 4; }
            }
        }
    }

    private int capturedData;
    private void PngHeader()
    {
        width = BinaryPrimitives.ReadUInt32BigEndian(header);
        height = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
        color = header[9];
        var depth = header[8];
        var validDepth = color switch { 0 => depth is 1 or 2 or 4 or 8 or 16, 2 or 4 or 6 => depth is 8 or 16, 3 => depth is 1 or 2 or 4 or 8, _ => false };
        if (width == 0 || width > int.MaxValue || height == 0 || height > int.MaxValue || !validDepth || header[10] != 0 || header[11] != 0 || header[12] > 1) { Bad(); }
        // The measured effect covers 8-bit RGB without interlace or ancillary chunks.
        opaquePngHeader = color == 2 && depth == 8 && header[12] == 0;
    }

    private void Jpeg(byte value)
    {
        if (ended) { Bad(); }
        switch (state)
        {
            case 0:
                if (value != 255) { Bad(); } state = 1; break;
            case 1:
                if (value != 216) { Bad(); } state = 2; break;
            case 2:
                if (value != 255) { Bad(); } state = 3; break;
            case 3:
                if (value == 255) { break; }
                Marker(value); break;
            case 4: number = (uint)value << 8; state = 5; break;
            case 5:
                number |= value;
                if (number < 2) { Bad(); }
                remaining = number - 2; captured = 0; state = 6;
                if (remaining == 0) { Segment(); }
                break;
            case 6:
                if (captured < header.Length) { header[captured++] = value; }
                if (--remaining == 0) { Segment(); }
                break;
            case 7: if (value == 255) { state = 8; } break;
            case 8:
                if (value == 255) { break; }
                if (value == 0 || value is >= 208 and <= 215) { state = 7; break; }
                Marker(value); break;
        }
    }

    private void Marker(byte value)
    {
        if (value == 217) { if (!imageData || width == 0) { Bad(); } ended = true; return; }
        if (value is 0 or 216 or >= 208 and <= 215) { Bad(); }
        marker = value;
        state = value == 1 ? 2 : 4;
    }

    private void Segment()
    {
        if (marker is >= 192 and <= 207 && marker is not (196 or 200 or 204))
        {
            if (captured < 6 || width != 0) { Bad(); }
            height = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(1));
            width = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(3));
            if (width == 0 || height == 0 || number != 8 + header[5] * 3) { Bad(); }
        }
        else if (marker == 224 && captured >= 14 && header.AsSpan(0, 5).SequenceEqual("JFIF\0"u8))
        {
            var x = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(8));
            var y = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(10));
            if (x != 0 && y != 0 && header[7] is 1 or 2)
            { dpiX = header[7] == 1 ? x : x * 2.54m; dpiY = header[7] == 1 ? y : y * 2.54m; hasPhysicalDensity = true; }
        }
        if (marker == 225 && captured >= 6 && header.AsSpan(0, 6).SequenceEqual("Exif\0\0"u8)) { hasExif = true; }
        if (marker == 218)
        {
            if (width == 0 || captured < 4 || number != 6 + header[0] * 2) { Bad(); }
            imageData = true; state = 7;
        }
        else { state = 2; }
    }

    private void Bad() => context.Invalid("The encoded image container is malformed or disagrees with its declared media type.");
}

using System.Buffers.Binary;

namespace Lokad.OdsOox;

// Office package thumbnails accept EMF. Its EMF+ bitmap object can store the
// authored PNG directly, with no pixel buffer, decoding or re-encoding.
internal readonly record struct ThumbnailMetafile(byte[] Header, byte[] Trailer)
{
    public const string Part = "docProps/thumbnail.emf";
    public const string Media = "image/x-emf";
    private const uint Comment = 70;
    private const uint EmfPlus = 0x2B464D45;
    private const uint GraphicsVersion = 0xDBC01002;
    private const uint Dpi = 96;

    public static ThumbnailMetafile Create(uint width, uint height, long imageBytes, ConversionContext context)
    {
        const int headerBytes = 188;
        const int trailerBytes = 100;
        var padding = (int)((4 - imageBytes % 4) % 4);
        var frameWidth = Frame(width);
        var frameHeight = Frame(height);
        var metafileBytes = headerBytes + imageBytes + padding + trailerBytes;
        if (frameWidth > int.MaxValue || frameHeight > int.MaxValue || (uint)(float)width != width
            || (uint)(float)height != height || metafileBytes >= uint.MaxValue)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                "The package preview exceeds the native thumbnail dimensions or record size.");
        }

        var payloadSize = (uint)(imageBytes + padding);
        var header = new byte[headerBytes];
        Write(header,
        [
            // EMR_HEADER: pixel bounds, frame in hundredths of a millimeter,
            // signature, version, total size, record count and reference device.
            1, 88, 0, 0, width - 1, height - 1, 0, 0, (uint)frameWidth, (uint)frameHeight,
            0x464D4520, 0x00010000, (uint)metafileBytes, 5, 1, 0, 0, 0, 960, 960, 254, 254,
            // EmfPlusHeader: EMF+ only, with a display device at 96 DPI.
            Comment, 44, 32, EmfPlus, 0x4001, 28, 16, GraphicsVersion, 1, Dpi, Dpi,
            // EmfPlusObject in slot 1: a compressed bitmap followed by the PNG.
            Comment, 108 + payloadSize, 96 + payloadSize, EmfPlus,
            0x0501_4008, 40 + payloadSize, 28 + payloadSize, GraphicsVersion, 1, width, height, 0, 0, 1
        ]);

        var trailer = new byte[trailerBytes + padding];
        var x = BitConverter.SingleToUInt32Bits(width);
        var y = BitConverter.SingleToUInt32Bits(height);
        Write(trailer.AsSpan(padding),
        [
            // EmfPlusDrawImage: draw bitmap 1 from and to its full pixel rectangle.
            0x0001_401A, 52, 40, uint.MaxValue, 2, 0, 0, x, y, 0, 0, x, y,
            // EmfPlusEndOfFile, then EMR_EOF without a palette.
            Comment, 28, 16, EmfPlus, 0x4002, 12, 0, 14, 20, 0, 16, 20
        ]);
        return new(header, trailer);

        static ulong Frame(uint pixels) => ((ulong)pixels * 2540 + Dpi / 2) / Dpi;

        static void Write(Span<byte> destination, ReadOnlySpan<uint> fields)
        {
            foreach (var value in fields)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(destination, value);
                destination = destination[sizeof(uint)..];
            }
        }
    }
}

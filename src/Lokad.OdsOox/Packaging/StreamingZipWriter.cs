using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Lokad.OdsOox;

// One forward-only ZIP32 writer on both target frameworks. In particular, entry finalization
// awaits DeflateStream.DisposeAsync directly instead of ZipArchive's .NET 10 sync wrapper.
internal sealed class StreamingZipWriter : IDisposable
{
    private readonly Stream output;
    private readonly ConversionContext context;
    private readonly IMemoryReservation metadata;
    private readonly List<Part> parts = [];
    private long position;
    private bool active;
    private bool finished;
    private const ushort Flags = 0x0808; // UTF-8 names, signed data descriptor.
    private const ushort Date = 0x2821; // 2000-01-01, no ambient clock or timezone.

    public StreamingZipWriter(Stream output, IMemoryBudget budget, ConversionContext context)
    {
        this.output = output;
        this.context = context;
        metadata = context.Reserve(budget, 4096);
    }

    public async ValueTask<Stream> OpenPartAsync(string name)
    {
        if (active || finished) { throw new InvalidOperationException("ZIP parts must be written sequentially before finalization."); }
        if (parts.Count == ushort.MaxValue - 1) { Limit(); }
        if (parts.Count == parts.Capacity)
        {
            var capacity = parts.Capacity == 0 ? 8 : checked(parts.Capacity * 2);
            // Entry/name metadata plus sorting-free final directory buffers and capacity overlap.
            context.Grow(metadata, checked(4096 + capacity * 1024L));
            parts.Capacity = capacity;
        }
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var part = new Part(nameBytes, checked((uint)position));
        var header = new byte[30];
        U32(header, 0, 0x04034b50);
        U16(header, 4, 20);
        U16(header, 6, Flags);
        U16(header, 8, 8);
        U16(header, 12, Date);
        U16(header, 26, checked((ushort)nameBytes.Length));
        await WriteAsync(header).ConfigureAwait(false);
        await WriteAsync(nameBytes).ConfigureAwait(false);
        parts.Add(part);
        active = true;
        return new PartStream(this, part, position, new DeflateStream(new Destination(this), CompressionLevel.Optimal, true));
    }

    public async Task FinishAsync()
    {
        if (active || finished) { throw new InvalidOperationException("The ZIP writer is not ready for finalization."); }
        var start = position;
        var header = new byte[46];
        foreach (var part in parts)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            Array.Clear(header);
            U32(header, 0, 0x02014b50);
            U16(header, 4, 20);
            U16(header, 6, 20);
            U16(header, 8, Flags);
            U16(header, 10, 8);
            U16(header, 14, Date);
            U32(header, 16, part.Crc);
            U32(header, 20, part.CompressedLength);
            U32(header, 24, part.Length);
            U16(header, 28, checked((ushort)part.Name.Length));
            U32(header, 42, part.Offset);
            await WriteAsync(header).ConfigureAwait(false);
            await WriteAsync(part.Name).ConfigureAwait(false);
        }
        var end = new byte[22];
        U32(end, 0, 0x06054b50);
        U16(end, 8, checked((ushort)parts.Count));
        U16(end, 10, checked((ushort)parts.Count));
        U32(end, 12, checked((uint)(position - start)));
        U32(end, 16, checked((uint)start));
        await WriteAsync(end).ConfigureAwait(false);
        finished = true;
    }

    private async ValueTask WriteAsync(ReadOnlyMemory<byte> bytes)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (bytes.Length >= uint.MaxValue - position) { Limit(); }
        await output.WriteAsync(bytes, context.CancellationToken).ConfigureAwait(false);
        position += bytes.Length;
    }

    private void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
        "The output exceeds the implemented ZIP32 package bounds.");

    public void Dispose() => metadata.Dispose();

    private sealed class Part(byte[] name, uint offset)
    {
        public byte[] Name { get; } = name;
        public uint Offset { get; } = offset;
        public uint Crc { get; set; }
        public uint Length { get; set; }
        public uint CompressedLength { get; set; }
    }

    private sealed class PartStream(StreamingZipWriter owner, Part part, long start, DeflateStream deflate) : Stream
    {
        private uint crc = uint.MaxValue;
        private long length;
        private bool disposed;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            owner.context.CancellationToken.ThrowIfCancellationRequested();
            if (buffer.Length >= uint.MaxValue - length) { owner.Limit(); }
            crc = ZipChecksum.Update(crc, buffer.Span);
            await deflate.WriteAsync(buffer, owner.context.CancellationToken).ConfigureAwait(false);
            length += buffer.Length;
        }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => WriteAsync(buffer.AsMemory(offset, count), token).AsTask();
        public override async ValueTask DisposeAsync()
        {
            if (disposed) { return; }
            disposed = true;
            await deflate.DisposeAsync().ConfigureAwait(false);
            part.Crc = ~crc;
            part.Length = checked((uint)length);
            part.CompressedLength = checked((uint)(owner.position - start));
            var descriptor = new byte[16];
            U32(descriptor, 0, 0x08074b50);
            U32(descriptor, 4, part.Crc);
            U32(descriptor, 8, part.CompressedLength);
            U32(descriptor, 12, part.Length);
            await owner.WriteAsync(descriptor).ConfigureAwait(false);
            owner.active = false;
        }
        public override Task FlushAsync(CancellationToken token) => deflate.FlushAsync(owner.context.CancellationToken);
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !disposed;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("Use asynchronous ZIP writes.");
        public override void Flush() => throw new NotSupportedException("Use asynchronous ZIP flush.");
    }

    private sealed class Destination(StreamingZipWriter owner) : Stream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token) => owner.WriteAsync(buffer);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => WriteAsync(buffer.AsMemory(offset, count), token).AsTask();
        public override Task FlushAsync(CancellationToken token) => owner.output.FlushAsync(owner.context.CancellationToken);
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("Use asynchronous ZIP writes.");
        public override void Flush() => throw new NotSupportedException("Use asynchronous ZIP flush.");
    }

    private static void U16(byte[] buffer, int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), value);
    private static void U32(byte[] buffer, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset), value);
}

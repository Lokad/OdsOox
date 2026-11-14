using System.Buffers.Binary;
using System.Text;

namespace Lokad.OdsOox.Tests;

internal class AsyncOnlyStream(Stream inner, bool seekable) : Stream
{
    public bool Disposed { get; private set; }
    public override bool CanRead => inner.CanRead;
    public override bool CanWrite => inner.CanWrite;
    public override bool CanSeek => seekable && inner.CanSeek;
    public override long Length => CanSeek ? inner.Length : throw new NotSupportedException();
    public override long Position { get => CanSeek ? inner.Position : throw new NotSupportedException(); set => inner.Position = value; }
    public override long Seek(long offset, SeekOrigin origin) => CanSeek ? inner.Seek(offset, origin) : throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Flush() => throw new InvalidOperationException("Synchronous flush.");
    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
    public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("Synchronous read.");
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) => inner.ReadAsync(buffer, cancellationToken);
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override void Write(byte[] buffer, int offset, int count) => throw new InvalidOperationException("Synchronous write.");
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken) => inner.WriteAsync(buffer, cancellationToken);
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
}

internal sealed class FinalizationGateStream(Stream inner) : AsyncOnlyStream(inner, false)
{
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool gated;
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        if (!gated && buffer.Span.IndexOf(new byte[] { 0x50, 0x4b, 0x01, 0x02 }) >= 0)
        {
            gated = true;
            Entered.SetResult();
            await Release.Task;
        }
        // Deliberately finish an outstanding buffer user even if cancellation was requested.
        await base.WriteAsync(buffer, CancellationToken.None);
    }
}

internal sealed class ParsingGateStream(Stream inner, long payloadOffset) : AsyncOnlyStream(inner, true)
{
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool gated;
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (!gated && Position == payloadOffset)
        {
            gated = true;
            Entered.SetResult();
            await Release.Task;
        }
        return await base.ReadAsync(buffer, CancellationToken.None);
    }
}

internal sealed class YieldingInputStream(Stream inner) : AsyncOnlyStream(inner, true)
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        await Task.Yield();
        return await base.ReadAsync(buffer, cancellationToken);
    }
}

// The generated test packages use seekable ZIP output and ordinary local headers.
// Count actual payload reads, independently of the converter's internal planning calls.
internal sealed class ZipPartReadStream(byte[] source, string part) : AsyncOnlyStream(new MemoryStream(source, false), true)
{
    private readonly long payload = FindPayload(source, part);
    public int PartReads { get; private set; }
    public long BytesRead { get; private set; }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var startsPart = Position == payload;
        var count = await base.ReadAsync(buffer, cancellationToken);
        if (startsPart && count != 0) { PartReads++; }
        BytesRead += count;
        return count;
    }

    private static long FindPayload(byte[] source, string part)
    {
        var offset = 0;
        while (offset <= source.Length - 30 && BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(offset)) == 0x04034b50)
        {
            var header = source.AsSpan(offset, 30);
            if ((BinaryPrimitives.ReadUInt16LittleEndian(header[6..]) & 8) != 0) { throw new InvalidDataException("Test ZIP requires fixed local sizes."); }
            var compressed = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(header[18..]));
            var name = BinaryPrimitives.ReadUInt16LittleEndian(header[26..]);
            var extra = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
            var payload = checked(offset + 30 + name + extra);
            if (Encoding.UTF8.GetString(source, offset + 30, name) == part) { return payload; }
            offset = checked(payload + compressed);
        }
        throw new InvalidDataException("Test ZIP part is missing.");
    }
}

internal sealed class ZipPartGateStream(Stream inner, string part) : AsyncOnlyStream(inner, false)
{
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly byte[] marker = System.Text.Encoding.UTF8.GetBytes(part);
    private bool opened;
    private bool gated;

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        if (opened && !gated)
        {
            gated = true;
            Entered.SetResult();
            await Release.Task;
        }
        if (buffer.Span.IndexOf(marker) >= 0) { opened = true; }
        // Keep the borrowed buffer in use until released, even after cancellation.
        await base.WriteAsync(buffer, CancellationToken.None);
    }
}

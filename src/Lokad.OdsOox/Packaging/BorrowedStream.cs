namespace Lokad.OdsOox;

// Does not dispose the borrowed stream. Supplying the conversion token even during archive
// finalization makes cancellation observable in framework calls that have no token parameter.
internal sealed class BorrowedStream(Stream inner, CancellationToken cancellationToken, bool writeOnly) : Stream
{
    public override bool CanRead => !writeOnly && inner.CanRead;
    public override bool CanWrite => writeOnly && inner.CanWrite;
    public override bool CanSeek => !writeOnly && inner.CanSeek;
    public override long Length => CanSeek ? inner.Length : throw new NotSupportedException();
    public override long Position
    {
        get => CanSeek ? inner.Position : throw new NotSupportedException();
        set
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanSeek) { throw new NotSupportedException(); }
            inner.Position = value;
        }
    }
    public override long Seek(long offset, SeekOrigin origin)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return CanSeek ? inner.Seek(offset, origin) : throw new NotSupportedException();
    }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Flush() { cancellationToken.ThrowIfCancellationRequested(); inner.Flush(); }
    public override Task FlushAsync(CancellationToken token) => inner.FlushAsync(cancellationToken);
    public override int Read(byte[] buffer, int offset, int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return inner.Read(buffer, offset, count);
    }
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return inner.ReadAsync(buffer, cancellationToken);
    }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
        => ReadAsync(buffer.AsMemory(offset, count), token).AsTask();
    public override void Write(byte[] buffer, int offset, int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        inner.Write(buffer, offset, count);
    }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return inner.WriteAsync(buffer, cancellationToken);
    }
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token)
        => WriteAsync(buffer.AsMemory(offset, count), token).AsTask();
}

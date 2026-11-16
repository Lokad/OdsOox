namespace Lokad.OdsOox;

// The enclosing owner admits capacity (including growth overlap) and outlives all readers.
internal sealed class XmlSnapshotBuffer(ConversionContext context, Action<int> admit, string capacityMessage) : Stream
{
    private byte[] buffer = [];
    private int length;
    private bool aborted;
    public int Capacity => buffer.Length;
    public void Abort() => aborted = true;
    public Stream Open() => new MemoryStream(buffer, 0, length, false, false);
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> value, CancellationToken token)
    {
        if (aborted) { return ValueTask.CompletedTask; }
        context.CancellationToken.ThrowIfCancellationRequested();
        if (value.Length > int.MaxValue - length)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, capacityMessage); }
        var needed = length + value.Length;
        if (needed > buffer.Length)
        {
            var capacity = (int)Math.Min(int.MaxValue, Math.Max(needed, Math.Max(4096L, buffer.Length * 2L)));
            admit(capacity);
            var replacement = new byte[capacity];
            buffer.AsSpan(0, length).CopyTo(replacement);
            buffer = replacement;
        }
        value.Span.CopyTo(buffer.AsSpan(length));
        length = needed;
        return ValueTask.CompletedTask;
    }
    public override Task WriteAsync(byte[] value, int offset, int count, CancellationToken token) => WriteAsync(value.AsMemory(offset, count), token).AsTask();
    public override Task FlushAsync(CancellationToken token) { if (!aborted) { context.CancellationToken.ThrowIfCancellationRequested(); } return Task.CompletedTask; }
    public override bool CanRead => false;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => length;
    public override long Position { get => length; set => throw new NotSupportedException(); }
    public override void Flush() => throw new NotSupportedException();
    public override void Write(byte[] value, int offset, int count) => throw new NotSupportedException();
    public override int Read(byte[] value, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

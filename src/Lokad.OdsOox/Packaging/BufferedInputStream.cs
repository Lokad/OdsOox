namespace Lokad.OdsOox;

// Owns admitted source bytes, not the caller's stream. Segments avoid whole-input growth copies
// and allow the existing ZIP32 reader to keep using long stream positions.
internal sealed class BufferedInputStream : Stream
{
    private const int SegmentSize = 64 * 1024;
    private const long SegmentCharge = SegmentSize + 64L;
    private readonly List<byte[]> segments = [];
    private readonly IMemoryReservation reservation;
    private readonly ConversionContext context;
    private long length;
    private long position;
    private bool disposed;

    private BufferedInputStream(IMemoryReservation reservation, ConversionContext context)
    { this.reservation = reservation; this.context = context; }

    public static async Task<BufferedInputStream> CreateAsync(Stream input, IMemoryBudget budget, ConversionContext context)
    {
        var reservation = context.Reserve(budget, 4096);
        BufferedInputStream? result = null;
        try
        {
            result = new(reservation, context);
            await result.FillAsync(input).ConfigureAwait(false);
            return result;
        }
        catch { result?.Dispose(); reservation.Dispose(); throw; }
    }

    private async Task FillAsync(Stream input)
    {
        byte[]? pending = null;
        try
        {
            while (true)
            {
                var capacity = segments.Count == segments.Capacity ? Math.Max(4, checked(segments.Capacity * 2)) : segments.Capacity;
                // During list growth both pointer arrays are live, alongside the next byte segment.
                context.Grow(reservation, checked(RetainedBytes + SegmentCharge
                    + (capacity == segments.Capacity ? 0 : (long)capacity * IntPtr.Size)));
                segments.Capacity = capacity;
                _ = reservation.TryResize(checked(RetainedBytes + SegmentCharge));
                pending = new byte[SegmentSize];
                var count = 0;
                while (count < pending.Length)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var read = await input.ReadAsync(pending.AsMemory(count), context.CancellationToken).ConfigureAwait(false);
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (read == 0)
                    {
                        if (count != 0) { segments.Add(pending); }
                        pending = null;
                        _ = reservation.TryResize(RetainedBytes);
                        return;
                    }
                    count += read;
                    length = checked(length + read);
                }
                segments.Add(pending);
                pending = null;
            }
        }
        finally { pending = null; }
    }

    private long RetainedBytes => checked(4096 + segments.Count * SegmentCharge + (long)segments.Capacity * IntPtr.Size);
    public override bool CanRead => !disposed;
    public override bool CanSeek => !disposed;
    public override bool CanWrite => false;
    public override long Length { get { ObjectDisposedException.ThrowIf(disposed, this); return length; } }
    public override long Position
    {
        get { ObjectDisposedException.ThrowIf(disposed, this); return position; }
        set { ObjectDisposedException.ThrowIf(disposed, this); ArgumentOutOfRangeException.ThrowIfNegative(value); position = value; }
    }
    public override long Seek(long offset, SeekOrigin origin)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        context.CancellationToken.ThrowIfCancellationRequested();
        var basis = origin switch { SeekOrigin.Begin => 0, SeekOrigin.Current => position, SeekOrigin.End => length, _ => throw new ArgumentOutOfRangeException(nameof(origin)) };
        var next = checked(basis + offset);
        if (next < 0) { throw new IOException("Cannot seek before the buffered input."); }
        position = next;
        return position;
    }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (position >= length) { return 0; }
        var count = (int)Math.Min(buffer.Length, length - position);
        var copied = 0;
        while (copied < count)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var index = (int)(position / SegmentSize); var offset = (int)(position % SegmentSize);
            var take = Math.Min(count - copied, SegmentSize - offset);
            segments[index].AsSpan(offset, take).CopyTo(buffer[copied..]);
            position += take; copied += take;
        }
        return count;
    }
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    { cancellationToken.ThrowIfCancellationRequested(); return ValueTask.FromResult(Read(buffer.Span)); }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override void Flush() { ObjectDisposedException.ThrowIf(disposed, this); }
    public override Task FlushAsync(CancellationToken cancellationToken)
    { cancellationToken.ThrowIfCancellationRequested(); Flush(); return Task.CompletedTask; }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            segments.Clear(); segments.Capacity = 0;
            reservation.Dispose();
        }
        base.Dispose(disposing);
    }
}

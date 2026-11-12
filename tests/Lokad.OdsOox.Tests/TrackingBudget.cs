using System.Diagnostics.CodeAnalysis;

namespace Lokad.OdsOox.Tests;

// Test host adapter. The converter only receives the IMemoryBudget interface.
internal sealed class TrackingBudget : IMemoryScope
{
    private readonly object gate = new();
    private readonly Scope root;
    public long Limit { get; set; }
    public long Current { get; private set; }
    public long Peak { get; private set; }
    public int Admissions { get; private set; }
    public int RefuseAt { get; set; } = int.MaxValue;
    public bool Disposed => root.Disposed;
    public Action? BeforeAdmission { get; set; }
    public List<long> Requests { get; } = [];

    public TrackingBudget(long limit) { Limit = limit; root = new Scope(this); }
    public IMemoryScope CreateScope() => root.CreateScope();
    public bool TryReserve(long bytes, [NotNullWhen(true)] out IMemoryReservation? reservation) => root.TryReserve(bytes, out reservation);
    public void Dispose() => root.Dispose();

    private bool Admit(long bytes)
    {
        Admissions++;
        Requests.Add(bytes);
        BeforeAdmission?.Invoke();
        if (Admissions == RefuseAt || bytes > Limit - Current) { return false; }
        Current += bytes;
        Peak = Math.Max(Peak, Current);
        return true;
    }

    private sealed class Scope(TrackingBudget owner) : IMemoryScope
    {
        private readonly List<IDisposable> children = [];
        public bool Disposed { get; private set; }
        public IMemoryScope CreateScope()
        {
            lock (owner.gate)
            {
                ObjectDisposedException.ThrowIf(Disposed, this);
                var scope = new Scope(owner);
                children.Add(scope);
                return scope;
            }
        }
        public bool TryReserve(long bytes, [NotNullWhen(true)] out IMemoryReservation? reservation)
        {
            lock (owner.gate)
            {
                ObjectDisposedException.ThrowIf(Disposed, this);
                ArgumentOutOfRangeException.ThrowIfNegative(bytes);
                if (!owner.Admit(bytes)) { reservation = null; return false; }
                var result = new Reservation(this, owner, bytes);
                children.Add(result);
                reservation = result;
                return true;
            }
        }
        public void Dispose()
        {
            lock (owner.gate)
            {
                if (Disposed) { return; }
                foreach (var child in children) { child.Dispose(); }
                Disposed = true;
            }
        }
    }

    private sealed class Reservation(Scope scope, TrackingBudget owner, long initial) : IMemoryReservation
    {
        private long bytes = initial;
        private bool disposed;
        public long Bytes { get { lock (owner.gate) { return bytes; } } }
        public bool TryResize(long value)
        {
            lock (owner.gate)
            {
                ObjectDisposedException.ThrowIf(disposed || scope.Disposed, this);
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                if (value > bytes && !owner.Admit(value - bytes)) { return false; }
                if (value < bytes) { owner.Current -= bytes - value; }
                bytes = value;
                return true;
            }
        }
        public void Dispose()
        {
            lock (owner.gate)
            {
                if (disposed) { return; }
                owner.Current -= bytes;
                bytes = 0;
                disposed = true;
            }
        }
    }
}

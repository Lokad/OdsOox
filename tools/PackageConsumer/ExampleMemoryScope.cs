using System.Diagnostics.CodeAnalysis;
using Lokad.OdsOox;

namespace Lokad.OdsOox.Examples;

// Development/example host adapter: tracks owned live estimates, optionally with an immediate cap.
// Production applications supply their own shared host allowance.
public sealed class ExampleMemoryScope : IMemoryScope
{
    private sealed class State(long limit)
    {
        public object Gate { get; } = new();
        public long Bytes;
        public long Peak;
        public long Limit { get; } = limit;
    }
    private readonly State state;
    private readonly ExampleMemoryScope? parent;
    private readonly HashSet<IDisposable> children = [];
    private bool disposed;
    public long LiveBytes { get { lock (state.Gate) { return state.Bytes; } } }
    public long PeakBytes { get { lock (state.Gate) { return state.Peak; } } }
    public bool IsDisposed { get { lock (state.Gate) { return disposed; } } }
    public ExampleMemoryScope() { state = new State(long.MaxValue); }
    /// <summary>Creates a development host with one nonnegative byte allowance shared by its scopes.</summary>
    /// <param name="limit">The simultaneous live estimate cap; zero permits only zero-byte reservations.</param>
    public ExampleMemoryScope(long limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        state = new State(limit);
    }
    private ExampleMemoryScope(State state, ExampleMemoryScope parent) { this.state = state; this.parent = parent; }

    public IMemoryScope CreateScope()
    {
        lock (state.Gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var child = new ExampleMemoryScope(state, this);
            children.Add(child);
            return child;
        }
    }

    public bool TryReserve(long bytes, [NotNullWhen(true)] out IMemoryReservation? reservation)
    {
        lock (state.Gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(bytes);
            if (bytes > state.Limit - state.Bytes) { reservation = null; return false; }
            state.Bytes += bytes;
            state.Peak = Math.Max(state.Peak, state.Bytes);
            var child = new Reservation(this, bytes);
            children.Add(child);
            reservation = child;
            return true;
        }
    }

    public void Dispose()
    {
        lock (state.Gate)
        {
            if (disposed) { return; }
            while (children.Count != 0) { children.First().Dispose(); }
            disposed = true;
            parent?.children.Remove(this);
        }
    }

    private sealed class Reservation(ExampleMemoryScope owner, long initial) : IMemoryReservation
    {
        private bool disposed;
        private long bytes = initial;
        public long Bytes { get { lock (owner.state.Gate) { return bytes; } } }
        public bool TryResize(long value)
        {
            lock (owner.state.Gate)
            {
                ObjectDisposedException.ThrowIf(disposed || owner.disposed, this);
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                if (value > bytes && value - bytes > owner.state.Limit - owner.state.Bytes) { return false; }
                owner.state.Bytes += value - bytes;
                owner.state.Peak = Math.Max(owner.state.Peak, owner.state.Bytes);
                bytes = value;
                return true;
            }
        }
        public void Dispose()
        {
            lock (owner.state.Gate)
            {
                if (disposed) { return; }
                owner.state.Bytes -= bytes;
                bytes = 0;
                disposed = true;
                owner.children.Remove(this);
            }
        }
    }
}

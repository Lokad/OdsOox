using Lokad.OdsOox.Examples;

namespace Lokad.OdsOox.Tests;

public sealed class ExampleMemoryScopeTests
{
    [Fact]
    public void ExampleCapSharesAllowanceAndRefusalLeavesOwnedBytesUnchanged()
    {
        using var root = new ExampleMemoryScope(10); using var scope = root.CreateScope();
        Assert.True(scope.TryReserve(6, out var first)); Assert.NotNull(first);
        Assert.False(root.TryReserve(5, out var refused)); Assert.Null(refused); Assert.Equal(6, root.LiveBytes);
        Assert.True(root.TryReserve(4, out var second)); Assert.NotNull(second); Assert.Equal(10, root.PeakBytes);
        Assert.False(first.TryResize(7)); Assert.Equal(6, first.Bytes); Assert.Equal(10, root.LiveBytes);
        second.Dispose(); Assert.True(first.TryResize(10)); Assert.Equal(10, root.LiveBytes);
        scope.Dispose(); Assert.Equal(0, first.Bytes); Assert.Equal(0, root.LiveBytes);
        Assert.Throws<ObjectDisposedException>(() => first.TryResize(0));
        Assert.True(root.TryReserve(10, out var reused)); Assert.NotNull(reused); reused.Dispose();
        Assert.Equal(0, root.LiveBytes); Assert.False(root.IsDisposed);
    }

    [Fact]
    public void ZeroExampleCapAllowsEmptyScopesAndReservationsButRejectsPositiveGrowth()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExampleMemoryScope(-1));
        using var root = new ExampleMemoryScope(0); using var scope = root.CreateScope();
        Assert.True(scope.TryReserve(0, out var empty)); Assert.NotNull(empty);
        Assert.False(empty.TryResize(1)); Assert.Equal(0, empty.Bytes); Assert.Equal(0, root.PeakBytes);
        Assert.False(root.TryReserve(1, out var refused)); Assert.Null(refused);
        root.Dispose(); Assert.Equal(0, empty.Bytes); empty.Dispose(); scope.Dispose();
        Assert.Throws<ObjectDisposedException>(() => empty.TryResize(0));
    }
}

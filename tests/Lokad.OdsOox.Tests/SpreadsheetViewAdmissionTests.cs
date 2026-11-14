
namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetViewAdmissionTests
{
    private static MemoryStream Source(int rows)
    {
        var global = SpreadsheetViewTests.Item("ActiveTable", "string", "Grid") + SpreadsheetViewTests.Item("ViewId", "string", new string('v', 9000));
        var properties = SpreadsheetViewTests.Item("HorizontalSplitMode", "short", "2") + SpreadsheetViewTests.Item("HorizontalSplitPosition", "int", "2")
            + SpreadsheetViewTests.Item("VerticalSplitMode", "short", "2") + SpreadsheetViewTests.Item("VerticalSplitPosition", "int", "3")
            + SpreadsheetViewTests.Item("CursorPositionX", "int", "4") + SpreadsheetViewTests.Item("ZoomValue", "int", "125");
        return SpreadsheetViewTests.Input(SpreadsheetViewTests.Settings(SpreadsheetViewTests.View(global, properties)), rows);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ViewParsingAndRetainedStateRefundEveryRefusalAndCancellation(bool cancel)
    {
        using var original = Source(1); var source = original.ToArray();
        await ConversionAdmissionAssertions.SweepAsync(source, SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    [Theory]
    [InlineData("xl/worksheets/sheet1.xml")]
    [InlineData("xl/workbook.xml")]
    public async Task ViewStateStaysOwnedAcrossOutstandingWorksheetAndWorkbookIo(string part)
    {
        using var input = Source(1); using var bytes = new MemoryStream(); using var output = new ZipPartGateStream(bytes, part); using var budget = new TrackingBudget(8 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task ConcurrentAsyncViewsMatchBytesOnOneBorrowedRoot()
    {
        using var original = Source(1); var source = original.ToArray(); using var expected = await SpreadsheetFormulaTests.Convert(original); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(source), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input; using var output = new MemoryStream(); using var forward = new AsyncOnlyStream(output, false);
            await SpreadsheetConversionTests.Convert(input, forward, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray()); Assert.False(forward.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(input => input.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30)); Assert.All(tasks, t => Assert.False(t.IsCompleted));
        foreach (var input in inputs) { input.Release.SetResult(); } await Task.WhenAll(tasks); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task OrdinaryRowsDoNotAccumulateViewState()
    {
        var peaks = new List<long>();
        foreach (var rows in new[] { 10, 2000 })
        {
            using var input = Source(rows); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }
}

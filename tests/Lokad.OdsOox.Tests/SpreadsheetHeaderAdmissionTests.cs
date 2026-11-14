
namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetHeaderAdmissionTests
{
    private static MemoryStream Source(int emptySpans) => SpreadsheetHeaderTests.Source("<style:header><text:p>"
        + string.Concat(Enumerable.Repeat("<text:span/>", emptySpans)) + "<text:span>header <text:span>nested</text:span></text:span></text:p></style:header><style:footer><text:p>Page <text:page-number>1</text:page-number></text:p></style:footer>", SpreadsheetHeaderTests.Geometry, "");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrintStoriesRefundEveryRefusalAndCancellation(bool cancel)
    {
        using var original = Source(0); var source = original.ToArray();
        await ConversionAdmissionAssertions.SweepAsync(source, SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    [Fact]
    public async Task HeaderDefinitionsRemainOwnedUntilOutstandingWorksheetIoCompletes()
    {
        using var input = Source(0); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "xl/worksheets/sheet1.xml", PartWritePoint.AfterHeader); using var budget = new TrackingBudget(8 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task SequentialEmptySpansDoNotAccumulateLiveHeaderScratch()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 20000 })
        {
            using var input = Source(count); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(0, budget.Current); peaks.Add(budget.Peak);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task ConcurrentStoryConversionsShareTheBorrowedAllowanceAndMatchBytes()
    {
        using var original = Source(0); var source = original.ToArray(); using var expected = await SpreadsheetFormulaTests.Convert(original); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(source), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input; using var output = new MemoryStream(); using var forward = new AsyncOnlyStream(output, false);
            await SpreadsheetConversionTests.Convert(input, forward, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(expected.ToArray(), output.ToArray()); Assert.False(forward.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(input => input.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30)); Assert.All(tasks, t => Assert.False(t.IsCompleted));
        foreach (var input in inputs) { input.Release.SetResult(); } await Task.WhenAll(tasks); Assert.Equal(0, budget.Current);
    }
}

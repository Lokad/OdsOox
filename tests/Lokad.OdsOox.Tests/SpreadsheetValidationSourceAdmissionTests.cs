
namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetValidationSourceAdmissionTests
{
    [Theory]
    [InlineData(false, "[$Other.$A$1:.$A$3]")]
    [InlineData(true, "[$Other.$A$1:.$A$3]")]
    [InlineData(false, "MissingChoice")]
    [InlineData(true, "MissingChoice")]
    [InlineData(false, "[$Other.A1:.A3]")]
    [InlineData(true, "[$Other.A1:.A3]")]
    public Task SourceCompilationAndAliasWritingRefundEveryRefusedOrCanceledAdmission(bool cancel, string expression)
        => CheckAdmissions(cancel, expression, false, true);

    [Theory]
    [InlineData(false, "[$Other.A1:.A3]", false)]
    [InlineData(true, "[$Other.A1:.A3]", false)]
    [InlineData(false, "[.B2:.C4]", false)]
    [InlineData(true, "[.B2:.C4]", false)]
    [InlineData(false, "[$Other.A1:.A3]", true)]
    [InlineData(true, "[$Other.A1:.A3]", true)]
    [InlineData(false, "[.B2:.C4]", true)]
    [InlineData(true, "[.B2:.C4]", true)]
    public Task DeferredSourceCompilationRefundsEveryRefusedOrCanceledAdmission(bool cancel, string expression, bool bound)
        => CheckAdmissions(cancel, expression, true, bound);

    private static async Task CheckAdmissions(bool cancel, string expression, bool omittedBase, bool bound)
    {
        using var original = omittedBase ? SpreadsheetValidationSourceTests.SourceWithoutBase(expression, bound) : SpreadsheetValidationSourceTests.Source(expression);
        await ConversionAdmissionAssertions.SweepAsync(original.ToArray(), SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }

    [Fact]
    public Task LiveSourceAliasesStayOwnedThroughHeldCanceledWorkbookWrites() => CheckHeldWrite(false);

    [Fact]
    public Task DeferredSourceAliasesStayOwnedThroughHeldCanceledWorkbookWrites() => CheckHeldWrite(true);

    private static async Task CheckHeldWrite(bool omittedBase)
    {
        using var input = Source("[$Other.$A$1:.$B$3]", omittedBase); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "xl/workbook.xml", PartWritePoint.AfterHeader);
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var task = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(output.Entered.Task, task).WaitAsync(TimeSpan.FromSeconds(30)); if (task.IsCompleted) { await task; }
        await output.Entered.Task; var held = budget.Current; Assert.True(held > 2 * 1024 * 1024);
        cancellation.Cancel(); Assert.False(task.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task); Assert.Equal(0, budget.Current); Assert.False(output.Disposed); Assert.False(budget.Disposed);
    }

    [Fact]
    public Task ConcurrentAsyncOnlySourceListsRefundTheSharedBudget() => CheckConcurrent(false);

    [Fact]
    public Task ConcurrentDeferredAsyncOnlySourceListsRefundTheSharedBudget() => CheckConcurrent(true);

    private static async Task CheckConcurrent(bool omittedBase)
    {
        using var original = Source("[$Other.$A$1:.$A$3]", omittedBase); var bytes = original.ToArray(); using var expected = await SpreadsheetFormulaTests.Convert(original); using var budget = new TrackingBudget(64 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(bytes), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input; using var output = new MemoryStream(); using var forward = new AsyncOnlyStream(output, false);
            await SpreadsheetConversionTests.Convert(input, forward, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray()); Assert.False(forward.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(i => i.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30));
        foreach (var input in inputs) { input.Release.SetResult(); } await Task.WhenAll(tasks); Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Source(string expression, bool omittedBase)
        => omittedBase ? SpreadsheetValidationSourceTests.SourceWithoutBase(expression) : SpreadsheetValidationSourceTests.Source(expression);
}

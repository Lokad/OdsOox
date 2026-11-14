
namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetRelativeNameAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RebasedNamesRefundEveryRefusedOrCanceledAdmissionAndPermitReuse(bool cancel)
    {
        using var original = Source("Entry", 40); var bytes = original.ToArray();
        await ConversionAdmissionAssertions.SweepAsync(bytes, SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task NamesAndBaseIdentitiesStayOwnedThroughHeldCanceledWorkbookWrites()
    {
        using var input = Source("Entry", 40); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "xl/workbook.xml", PartWritePoint.AfterHeader);
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var task = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(output.Entered.Task, task).WaitAsync(TimeSpan.FromSeconds(30));
        if (task.IsCompleted) { await task; }
        await output.Entered.Task; var held = budget.Current; Assert.True(held > 2 * 1024 * 1024);
        cancellation.Cancel(); Assert.False(task.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task); Assert.Equal(0, budget.Current); Assert.False(output.Disposed); Assert.False(budget.Disposed);
    }

    [Fact]
    public async Task RepeatedBaseSheetTextRetainsOnlyTheDistinctIdentity()
    {
        var peaks = new List<long>();
        foreach (var sheet in new[] { "E", new string('E', 31) })
        {
            using var input = Source(sheet, 2000); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
        }
        // The 2,000 names and compiled expressions are identical in size. Only one
        // retained base identity changes length; per-occurrence copies would add 240 KB.
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyRelativeNamesRefundTheSharedBudget()
    {
        using var original = Source("Entry", 40); var bytes = original.ToArray(); using var expected = await SpreadsheetFormulaTests.Convert(original); using var budget = new TrackingBudget(64 * 1024 * 1024);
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

    private static MemoryStream Source(string sheet, int count)
    {
        var definitions = string.Concat(Enumerable.Range(0, count).Select(i => i % 2 == 0
            ? "<table:named-expression table:name=\"Name_" + i + "\" table:expression=\"[" + sheet + ".B2:.C2]\" table:base-cell-address=\"" + sheet + ".C3\"/>"
            : "<table:named-range table:name=\"Name_" + i + "\" table:cell-range-address=\"" + sheet + ".D4\" table:base-cell-address=\"" + sheet + ".C3\"/>"));
        return SpreadsheetStyleTests.Package("", "", "<table:named-expressions>" + definitions + "</table:named-expressions><table:table table:name=\"" + sheet + "\"><table:table-column table:number-columns-repeated=\"20\"/><table:table-row><table:table-cell table:number-columns-repeated=\"20\" table:formula=\"of:=SUM(Name_0)\" office:value-type=\"float\" office:value=\"99\"/></table:table-row></table:table>");
    }
}

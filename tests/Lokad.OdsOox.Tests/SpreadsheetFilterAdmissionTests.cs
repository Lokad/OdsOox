
namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFilterAdmissionTests
{
    private static MemoryStream Source() => SpreadsheetFilterTests.Source(
        SpreadsheetFilterTests.Header + SpreadsheetFilterTests.Data("Red", "5", "") + SpreadsheetFilterTests.Data("Blue", "2", "table:visibility=\"filter\""),
        "<table:filter-and><table:filter-or>" + SpreadsheetFilterTests.Term(0, "=", "Red", "text") + SpreadsheetFilterTests.Term(0, "=", "Green", "text")
        + "</table:filter-or>" + SpreadsheetFilterTests.Term(1, ">", "3", "number") + "</table:filter-and>",
        "table:display-filter-buttons=\"true\"", "Entry.A1:B3");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryPlanningAndFilteringAdmissionRefundsAndAllowsReuse(bool cancel)
    {
        using var original = Source(); var bytes = original.ToArray();
        await ConversionAdmissionAssertions.SweepAsync(bytes, SpreadsheetConversionTests.Convert, cancel, 16 * 1024 * 1024);
    }

    [Fact]
    public async Task PlannedCriteriaAndNamesStayOwnedAcrossHeldCanceledWorksheetWrites()
    {
        using var input = Source(); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "xl/worksheets/sheet1.xml", PartWritePoint.AfterHeader);
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyFilterConversionsShareTheBorrowedAllowance()
    {
        using var original = Source(); var bytes = original.ToArray(); using var expected = await SpreadsheetFormulaTests.Convert(original); using var budget = new TrackingBudget(32 * 1024 * 1024);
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

    [Fact]
    public async Task AdditionalOrdinaryRowsDoNotRetainFilterHistory()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 2000 })
        {
            var row = SpreadsheetFilterTests.Data("Red", "5", "");
            using var input = SpreadsheetFilterTests.Source(SpreadsheetFilterTests.Header + string.Concat(Enumerable.Repeat(row, count)),
                SpreadsheetFilterTests.Term(1, ">", "3", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:B2001");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task OmittedPredicatePayloadIsReleasedBeforeWorksheetIo()
    {
        var held = new List<long>();
        foreach (var length in new[] { 10, 50000 })
        {
            var first = SpreadsheetFilterTests.Range(SpreadsheetFilterTests.Term(1, ">", "1", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2");
            var omitted = SpreadsheetFilterTests.Range(SpreadsheetFilterTests.Term(0, "=", new string('X', length), "text"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2")
                .Replace("table:name=\"Data\"", "table:name=\"Extra\"", StringComparison.Ordinal);
            using var input = SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Entry\"><table:table-column table:number-columns-repeated=\"2\"/>"
                + SpreadsheetFilterTests.Header + SpreadsheetFilterTests.Data("Red", "5", "") + "</table:table><table:database-ranges>" + first + omitted + "</table:database-ranges>");
            using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "xl/worksheets/sheet1.xml", PartWritePoint.AfterHeader); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var conversion = SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); held.Add(budget.Current); output.Release.SetResult(); await conversion;
            Assert.Equal(0, budget.Current);
        }
        Assert.InRange(held[1] - held[0], -65536, 65536);
    }
}

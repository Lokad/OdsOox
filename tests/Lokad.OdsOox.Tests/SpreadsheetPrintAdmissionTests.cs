using System.Text;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPrintAdmissionTests
{
    private static MemoryStream Source() => SpreadsheetPrintTests.Input(SpreadsheetPrintTests.Letter + " style:scale-to-X=\"1\" style:print=\"headers grid objects charts drawings zero-values\"",
        "table:print-ranges=\"'Plan O''Brien 🧮'.A1:'Plan O''Brien 🧮'.C9 'Plan O''Brien 🧮'.E1:'Plan O''Brien 🧮'.F2\"", "<style:table-properties style:page-number=\"3\"/>");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrintDefinitionsAndAreasRefundEveryRefusalAndCancellation(bool cancel)
    {
        using var original = Source(); var source = original.ToArray(); using var expected = new MemoryStream(); using var baseline = new TrackingBudget(8 * 1024 * 1024);
        await SpreadsheetConversionTests.Convert(original, expected, baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        for (var request = 1; request <= baseline.Admissions; request++)
        {
            using var input = new MemoryStream(source); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
            if (cancel) { var point = request; budget.BeforeAdmission = () => { if (budget.Admissions == point) { cancellation.Cancel(); } }; }
            else { budget.RefuseAt = request; }
            var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
            if (cancel) { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); }
            else { var error = await Assert.ThrowsAsync<ConversionException>(() => conversion); Assert.Equal(ConversionFailure.ResourceLimit, error.Failure); }
            Assert.Equal(0, budget.Current); Assert.False(budget.Disposed); budget.RefuseAt = int.MaxValue; budget.BeforeAdmission = null; input.Position = 0; output.SetLength(0);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(expected.ToArray(), output.ToArray()); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("xl/workbook.xml")]
    [InlineData("xl/worksheets/sheet1.xml")]
    public async Task PrintStateRemainsOwnedUntilOutstandingPartIoCompletes(string part)
    {
        using var input = Source(); using var backing = new MemoryStream(); using var output = new PrintGateStream(backing, part); using var budget = new TrackingBudget(8 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    private sealed class PrintGateStream(Stream inner, string part) : AsyncOnlyStream(inner, false)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly byte[] marker = Encoding.UTF8.GetBytes(part);
        private bool opened; private bool gated;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            if (opened && !gated) { gated = true; Entered.SetResult(); await Release.Task; }
            if (buffer.Span.IndexOf(marker) >= 0) { opened = true; }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }

    [Fact]
    public async Task ConcurrentAsyncPrintConversionsShareTheBorrowedAllowanceAndMatchBytes()
    {
        using var original = Source(); var source = original.ToArray(); using var expected = await SpreadsheetFormulaTests.Convert(original); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(source), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input; using var output = new MemoryStream(); using var forward = new AsyncOnlyStream(output, false);
            await SpreadsheetConversionTests.Convert(input, forward, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(expected.ToArray(), output.ToArray()); Assert.False(forward.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(input => input.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30)); Assert.All(tasks, t => Assert.False(t.IsCompleted));
        foreach (var input in inputs) { input.Release.SetResult(); } await Task.WhenAll(tasks); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task OrdinaryRowsDoNotAccumulatePrintMetadata()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 2000 })
        {
            using var input = SpreadsheetStyleTests.Package(SpreadsheetPrintTests.Definitions(SpreadsheetPrintTests.Letter), "", "<table:table table:name=\"Rows\" table:print-ranges=\"Rows.A1:Rows.A2000\"><table:table-column/>"
                + string.Concat(Enumerable.Repeat("<table:table-row><table:table-cell office:value-type=\"string\"><text:p>row</text:p></table:table-cell></table:table-row>", count)) + "</table:table>");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }
}

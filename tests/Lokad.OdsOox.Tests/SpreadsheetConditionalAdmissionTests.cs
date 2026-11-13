using System.Text;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetConditionalAdmissionTests
{
    private static MemoryStream Source(int count)
    {
        var style = SpreadsheetConditionalTests.Style("Guard", SpreadsheetConditionalTests.Map("cell-content()>0", "Red") + SpreadsheetConditionalTests.Map("cell-content()<=0", "Green"));
        style += SpreadsheetConditionalTests.Style("Double", "<style:text-properties style:text-underline-type=\"double\"/>")
            + SpreadsheetConditionalTests.Style("Row", SpreadsheetConditionalTests.Map("cell-content()>0", "Underline"));
        var common = SpreadsheetConditionalTests.Common.Replace("</office:styles>",
            SpreadsheetConditionalTests.Style("Underline", "<style:text-properties style:text-underline-style=\"solid\"/>") + "</office:styles>", StringComparison.Ordinal);
        var row = SpreadsheetConditionalTests.Row("table:default-cell-style-name=\"Row\"", SpreadsheetConditionalTests.Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"1\""));
        return SpreadsheetStyleTests.Package(common, "<office:automatic-styles>" + style + "</office:automatic-styles>",
            SpreadsheetConditionalTests.Table("<table:table-column table:default-cell-style-name=\"Double\"/><table:table-column/>", string.Concat(Enumerable.Repeat(row, count))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryAdmissionRefundsAfterRefusalOrCancellationAndAllowsReuse(bool cancel)
    {
        using var original = Source(3); var bytes = original.ToArray(); using var expected = new MemoryStream(); using var baseline = new TrackingBudget(16 * 1024 * 1024);
        await SpreadsheetConversionTests.Convert(original, expected, baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        for (var point = 1; point <= baseline.Admissions; point++)
        {
            using var input = new MemoryStream(bytes); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
            if (cancel) { var at = point; budget.BeforeAdmission = () => { if (budget.Admissions == at) { cancellation.Cancel(); } }; }
            else { budget.RefuseAt = point; }
            var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
            if (cancel) { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); }
            else { var error = await Assert.ThrowsAsync<ConversionException>(() => conversion); Assert.Equal(ConversionFailure.ResourceLimit, error.Failure); }
            Assert.Equal(0, budget.Current); Assert.False(budget.Disposed); budget.RefuseAt = int.MaxValue; budget.BeforeAdmission = null;
            input.Position = 0; output.SetLength(0);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray()); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("xl/styles.xml")]
    [InlineData("xl/worksheets/sheet1.xml")]
    public async Task ConditionalPlansStayOwnedDuringHeldCanceledWrites(string part)
    {
        using var input = Source(2); using var backing = new MemoryStream(); using var output = new Gate(backing, part);
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 65536);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyConversionsShareTheBorrowedAllowanceAndProduceIdenticalBytes()
    {
        using var original = Source(2); var bytes = original.ToArray(); using var expected = await SpreadsheetFormulaTests.Convert(original); using var budget = new TrackingBudget(32 * 1024 * 1024);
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
    public async Task CoalescedConditionalRowsDoNotRetainProcessedHistory()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 2000 })
        {
            using var input = Source(count); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    private sealed class Gate(Stream inner, string part) : AsyncOnlyStream(inner, false)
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
}

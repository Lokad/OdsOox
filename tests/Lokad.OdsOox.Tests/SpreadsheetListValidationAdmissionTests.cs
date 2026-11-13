using System.Text;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetListValidationAdmissionTests
{
    private static MemoryStream Source() => SpreadsheetValidationTests.Source(
        SpreadsheetListValidationTests.Rule(SpreadsheetListValidationTests.Condition("of:", ["One", "comma, entry", "_x0041_ 🧮"]), "", ""),
        "<table:table-row table:number-rows-repeated=\"3\"><table:table-cell table:content-validation-name=\"Rule\" table:number-columns-repeated=\"4\" office:value-type=\"float\" office:value=\"99\" table:formula=\"of:=[$'_OdsOoxValidation'.$A$1]\"/></table:table-row>");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ListParsingAndFinalSourcesRefundEveryRefusedOrCanceledAdmission(bool cancel)
    {
        using var original = Source(); var bytes = original.ToArray(); using var expected = new MemoryStream(); using var baseline = new TrackingBudget(16 * 1024 * 1024);
        await SpreadsheetConversionTests.Convert(original, expected, baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        for (var point = 1; point <= baseline.Admissions; point++)
        {
            using var input = new MemoryStream(bytes); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
            if (cancel) { var at = point; budget.BeforeAdmission = () => { if (budget.Admissions == at) { cancellation.Cancel(); } }; }
            else { budget.RefuseAt = point; }
            var task = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
            if (cancel) { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task); }
            else { var error = await Assert.ThrowsAsync<ConversionException>(() => task); Assert.Equal(ConversionFailure.ResourceLimit, error.Failure); }
            Assert.Equal(0, budget.Current); Assert.False(budget.Disposed); budget.RefuseAt = int.MaxValue; budget.BeforeAdmission = null;
            input.Position = 0; output.SetLength(0);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray()); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("xl/worksheets/sheet2.xml")]
    [InlineData("xl/workbook.xml")]
    public async Task ListValuesAndNamesStayOwnedThroughHeldCanceledFinalWrites(string part)
    {
        using var input = Source(); using var backing = new MemoryStream(); using var output = new Gate(backing, part);
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var task = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(task.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrdinaryAndCoalescedListRowsDoNotRetainProcessedHistory(bool validated)
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 2000 })
        {
            var row = "<table:table-row>" + (validated ? SpreadsheetValidationTests.Cell : "") + "</table:table-row>";
            using var input = SpreadsheetValidationTests.Source(SpreadsheetListValidationTests.Rule(SpreadsheetListValidationTests.Condition("of:", ["One", "Two"]), "", ""),
                string.Concat(Enumerable.Repeat(row, count)));
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedMissingWorksheetReferencesRetainOnlyDistinctIdentities(bool hyperlink)
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 2000 })
        {
            var cell = hyperlink
                ? "<table:table-cell table:content-validation-name=\"Rule\" office:value-type=\"string\"><text:p><text:a xlink:href=\"#'_OdsOoxValidation'.$A$1\">missing</text:a></text:p></table:table-cell>"
                : "<table:table-cell table:content-validation-name=\"Rule\" office:value-type=\"float\" office:value=\"99\" table:formula=\"of:=[$'_OdsOoxValidation'.$A$1]\"/>";
            using var input = SpreadsheetValidationTests.Source(SpreadsheetListValidationTests.Rule(SpreadsheetListValidationTests.Condition("of:", ["One", "Two"]), "", ""),
                string.Concat(Enumerable.Repeat("<table:table-row>" + cell + "</table:table-row>", count)));
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyListConversionsKeepIndependentSourcesAndRefundTheSharedBudget()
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
    public async Task EscapedEntryParsingObservesCancellationBeforeReportingItsNativeBound()
    {
        var rule = SpreadsheetListValidationTests.Rule(SpreadsheetListValidationTests.Condition("of:", [new string('"', 32_768)]), "", "");
        using var original = SpreadsheetValidationTests.Source(rule, "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
        var bytes = original.ToArray(); using var baselineOutput = new MemoryStream(); using var baseline = new TrackingBudget(32 * 1024 * 1024);
        var unsupported = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(original, baselineOutput, baseline,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, unsupported.Diagnostic.Code); Assert.Equal(0, baseline.Current);

        using var input = new MemoryStream(bytes); using var output = new MemoryStream(); using var cancellation = new CancellationTokenSource();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        // Cancel at the last observed admission before the failing parse, without depending
        // on a particular reservation size or wall-clock scheduling of the parser.
        budget.BeforeAdmission = () => { if (budget.Admissions == baseline.Admissions) { cancellation.Cancel(); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SpreadsheetConversionTests.Convert(input, output, budget,
            new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token));
        Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
    }

    private sealed class Gate(Stream inner, string part) : AsyncOnlyStream(inner, false)
    {
        private readonly byte[] marker = Encoding.UTF8.GetBytes(part);
        private bool opened; private bool gated;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            if (opened && !gated) { gated = true; Entered.SetResult(); await Release.Task; }
            if (buffer.Span.IndexOf(marker) >= 0) { opened = true; }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }
}

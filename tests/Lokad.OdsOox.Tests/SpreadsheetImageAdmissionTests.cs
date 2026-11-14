
namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetImageAdmissionTests
{
    private static MemoryStream Source() => SpreadsheetImageTests.Source(SpreadsheetImageTests.Table(SpreadsheetImageTests.Cell(
        SpreadsheetImageTests.Frame("svg:x=\"0.1in\" svg:y=\"0.2in\" svg:width=\"1in\" svg:height=\"0.5in\""), "table:number-rows-repeated=\"2\"", "table:number-columns-repeated=\"2\"")),
        "", TextDocumentImageTests.Png, "image/png");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MediaAndPlacementStateRefundEveryRefusalAndCancellation(bool cancel)
    {
        using var original = Source(); var bytes = original.ToArray();
        await ConversionAdmissionAssertions.SweepAsync(bytes, SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    [Theory]
    [InlineData("xl/media/image0.png")]
    [InlineData("xl/drawings/drawing1.xml")]
    [InlineData("xl/drawings/_rels/drawing1.xml.rels")]
    public async Task MediaAndMetadataRemainOwnedUntilOutstandingWritesComplete(string part)
    {
        using var input = Source(); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, part); using var budget = new TrackingBudget(8 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task ConcurrentImageConversionsShareTheBorrowedAllowanceAndMatchBytes()
    {
        using var original = Source(); var bytes = original.ToArray(); using var expected = await SpreadsheetFormulaTests.Convert(original); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(bytes), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input; using var output = new MemoryStream(); using var forward = new AsyncOnlyStream(output, false);
            await SpreadsheetConversionTests.Convert(input, forward, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray()); Assert.False(forward.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(i => i.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30)); Assert.All(tasks, t => Assert.False(t.IsCompleted));
        foreach (var input in inputs) { input.Release.SetResult(); } await Task.WhenAll(tasks); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task OrdinaryRowsDoNotAccumulatePictureState()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 2000 })
        {
            var first = SpreadsheetImageTests.Cell(SpreadsheetImageTests.Frame("svg:width=\"1in\" svg:height=\"0.5in\""), "", "");
            var rest = string.Concat(Enumerable.Repeat("<table:table-row><table:table-cell office:value-type=\"string\"><text:p>row</text:p></table:table-cell></table:table-row>", count));
            using var input = SpreadsheetImageTests.Source(SpreadsheetImageTests.Table(first + rest), "", TextDocumentImageTests.Png, "image/png"); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(0, budget.Current); peaks.Add(budget.Peak);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }
}

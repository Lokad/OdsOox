using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentInsertionAdmissionTests
{
    [Fact]
    public async Task AttributionMembershipPlansAndRepeatReplayRefundRefusalAndCancellation()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("document-insertions.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task HistoryOwnersStayChargedUntilHeldMainPartIoCompletes()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("document-insertions.odt.xml");
        using var input = new MemoryStream(fixture.Input, false); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/document.xml", PartWritePoint.Header);
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
        input.Position = 0; using var recovery = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, recovery, budget, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, recovery.ToArray()); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyInsertionsShareAllowanceAndRemainDeterministic()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("document-insertions.odt.xml");
        using var budget = new TrackingBudget(64 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(fixture.Input), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input; using var backing = new MemoryStream(); using var output = new AsyncOnlyStream(backing, false);
            await TextDocumentConversionTests.Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.Equal(fixture.Output, backing.ToArray()); Assert.False(input.Disposed); Assert.False(output.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(input => input.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.All(tasks, t => Assert.False(t.IsCompleted)); foreach (var input in inputs) { input.Release.SetResult(); }
        await Task.WhenAll(tasks); Assert.Equal(0, budget.Current);
    }
}

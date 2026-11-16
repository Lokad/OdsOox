using Lokad.OdsOox.FixtureTool;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.DocumentDeletionTests;
using static Lokad.OdsOox.Tests.DocumentInsertionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentDeletionAdmissionTests
{
    [Fact]
    public async Task DeletedBodiesMetadataPlansAndReplayRefundEveryRefusalAndCancellation()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("document-deletions.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task TerminalJoinsAndRepeatedCurrentPropertiesRefundEveryRefusalAndCancellation()
    {
        var body = Content("<table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell><text:p text:style-name=\"P\">before</text:p><text:change text:change-id=\"d\"/></table:table-cell><table:table-cell><text:p>after</text:p></table:table-cell></table:table-row></table:table>", Deletion("<text:p text:style-name=\"P\">first</text:p><text:p text:style-name=\"P\">last</text:p>"), null);
        using var source = TextDocumentConversionTests.Package(body, "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:text-align=\"center\"/></style:style>", "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task DeletedBodyOwnersStayChargedThroughHeldPayloadIo()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("document-deletions.odt.xml");
        using var input = new MemoryStream(fixture.Input, false); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/document.xml", PartWritePoint.AfterHeader);
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 2 * 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
        input.Position = 0; using var recovery = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, recovery, budget, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, recovery.ToArray()); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyDeletionsShareAllowanceAndRemainDeterministic()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("document-deletions.odt.xml");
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

    [Fact]
    public async Task ReusedLargeBodiesRemainOneLiveDefinitionInsteadOfAccumulatingCopies()
    {
        var single = await Measure(1); var repeated = await Measure(32);
        Assert.InRange(repeated - single, 0, 256 * 1024);
        static async Task<long> Measure(int copies)
        {
            const int length = 100_000;
            using var input = Source("<text:p>A" + string.Concat(Enumerable.Repeat("<text:change text:change-id=\"d\"/>", copies)) + "B</text:p>", Deletion("<text:p>" + new string('x', length) + "</text:p>"), null);
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            await TextDocumentConversionTests.Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None); Assert.Equal(0, budget.Current);
            await DocumentOutputAssertions.Inspect(output.ToArray(), path =>
            {
                var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(new[] { "AB" }, history.AcceptedParagraphs);
                var prior = Assert.Single(history.RejectedParagraphs); Assert.Equal(length * copies + 2, prior.Length);
                Assert.StartsWith("A", prior); Assert.EndsWith("B", prior); Assert.True(prior.AsSpan(1, prior.Length - 2).IndexOfAnyExcept('x') < 0);
            });
            return budget.Peak;
        }
    }

    [Fact]
    public async Task FailedMetadataCapturePreservesTheSinkExceptionAndMakesNoCleanupAdmissions()
    {
        using var input = Source("<text:p>before<text:change text:change-id=\"d\"/>after</text:p>", Deletion("<text:p>old</text:p>").Replace("2026-11-16", "2026-02-30", StringComparison.Ordinal), null);
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new FailingSink(budget);
        Assert.Same(sink.Failure, await Assert.ThrowsAsync<IOException>(() => TextDocumentConversionTests.Convert(input, output, budget, sink, CancellationToken.None)));
        Assert.Equal(0, sink.CleanupAdmissions); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed); Assert.True(input.CanRead && output.CanWrite);
    }

    private sealed class FailingSink(TrackingBudget budget) : IConversionDiagnosticSink
    {
        public IOException Failure { get; } = new("Diagnostic storage failed.");
        public int CleanupAdmissions { get; private set; }
        public void Report(ConversionDiagnostic diagnostic)
        {
            Assert.Equal(ConversionDiagnosticCode.InvalidContent, diagnostic.Code);
            budget.BeforeAdmission = () => CleanupAdmissions++;
            throw Failure;
        }
    }
}

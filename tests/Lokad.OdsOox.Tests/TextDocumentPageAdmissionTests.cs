using System.IO.Compression;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentPageTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentPageAdmissionTests
{
    private const string Body = "<text:p text:style-name=\"A\">first</text:p><text:section text:name=\"outer\" text:style-name=\"Cols\"><text:p>columns</text:p><text:p text:style-name=\"Next\">next column</text:p><text:section text:name=\"inner\"><text:p>one</text:p></text:section></text:section><text:p text:style-name=\"B\">wide</text:p>";
    private const string BreakStyles = FlowStyles + "<style:style style:name=\"Next\" style:family=\"paragraph\"><style:paragraph-properties fo:break-before=\"column\"/></style:style>";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PageStyleAndBoundaryOwnersRefundEveryRefusalOrCancellation(bool cancel)
    {
        using var original = Package(Body, BreakStyles, PageStyles);
        var source = original.ToArray();
        using var baseline = new TrackingBudget(16 * 1024 * 1024);
        using var expected = new MemoryStream();
        await Convert(original, expected, baseline, new DiagnosticSink(), CancellationToken.None);
        for (var point = 1; point <= baseline.Admissions; point++)
        {
            using var input = new MemoryStream(source); using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            using var cancellation = new CancellationTokenSource();
            if (cancel)
            {
                var target = point;
                budget.BeforeAdmission = () => { if (budget.Admissions == target) { cancellation.Cancel(); } };
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Convert(input, output, budget, new DiagnosticSink(), cancellation.Token));
            }
            else
            {
                budget.RefuseAt = point;
                var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None));
                Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
            }
            Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
            budget.RefuseAt = int.MaxValue; budget.BeforeAdmission = null;
            input.Position = 0; output.SetLength(0);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray()); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task SequentialParagraphsDoNotAccumulateLayoutPlanStorage()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 1, 3000 })
        {
            using var input = Package("<text:p text:style-name=\"A\">first</text:p>" + string.Concat(Enumerable.Repeat("<text:p>body</text:p>", count)), FlowStyles, PageStyles);
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            Assert.Single(Read(zip, "word/document.xml").Descendants(W + "sectPr"));
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task DeepSectionsYieldWithoutLosingNamesOrText()
    {
        const int depth = 200;
        using var input = Package(string.Concat(Enumerable.Range(0, depth).Select(i => "<text:section text:name=\"s" + i + "\">")) + "<text:p>deep</text:p>" + string.Concat(Enumerable.Repeat("</text:section>", depth)), "", "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var document = Read(zip, "word/document.xml");
        Assert.Equal(depth, document.Descendants(W + "bookmarkStart").Count());
        Assert.Equal("deep", document.Descendants(W + "t").Single().Value); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task LayoutOwnersRemainLiveUntilHeldOutputAndCancellationFinish()
    {
        using var input = Package(Body, BreakStyles, PageStyles);
        using var backing = new MemoryStream(); using var output = new LayoutGateStream(backing);
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = Convert(input, output, budget, new DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var held = budget.Current; Assert.True(held > 0);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    private sealed class LayoutGateStream(Stream inner) : AsyncOnlyStream(inner, false)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool gated;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            if (!gated && buffer.Span.IndexOf("word/styles.xml"u8) >= 0)
            {
                gated = true; Entered.SetResult(); await Release.Task;
            }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyLayoutConversionsShareAllowanceAndMatchOrdinaryStreams()
    {
        using var original = Package(Body, BreakStyles, PageStyles);
        var source = original.ToArray(); var expected = await ConvertBytes(original);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(source), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input; using var backing = new MemoryStream(); using var output = new AsyncOnlyStream(backing, false);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected, backing.ToArray()); Assert.False(input.Disposed); Assert.False(output.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(input => input.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.All(tasks, task => Assert.False(task.IsCompleted));
        foreach (var input in inputs) { input.Release.SetResult(); }
        await Task.WhenAll(tasks); Assert.Equal(0, budget.Current);
    }
}

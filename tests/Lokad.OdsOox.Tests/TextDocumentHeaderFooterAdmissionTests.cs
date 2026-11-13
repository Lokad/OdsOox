using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeaderFooterTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentHeaderFooterAdmissionTests
{
    private static MemoryStream Source()
    {
        string Headers(string master) => string.Concat(new[] { "header", "header-left", "header-first", "footer", "footer-left", "footer-first" }.Select(kind => "<style:" + kind + "><text:p><text:a xlink:href=\"https://example.invalid/" + master + "/" + kind + "\">label</text:a></text:p></style:" + kind + ">"));
        return Package("<text:p text:style-name=\"A\">one</text:p><text:p text:style-name=\"B\">two</text:p>", BodyStyles,
            Styles(Headers("A"), "", "<style:master-page style:name=\"B\" style:page-layout-name=\"Page\">" + Headers("B") + "</style:master-page>"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HeaderFooterAndLocalRelationshipOwnersRefundEveryRefusalOrCancellation(bool cancel)
    {
        using var original = Source(); var source = original.ToArray();
        using var baseline = new TrackingBudget(16 * 1024 * 1024); using var expected = new MemoryStream();
        await Convert(original, expected, baseline, new DiagnosticSink(), CancellationToken.None);
        for (var point = 1; point <= baseline.Admissions; point++)
        {
            using var input = new MemoryStream(source); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            using var cancellation = new CancellationTokenSource();
            if (cancel)
            {
                var target = point; budget.BeforeAdmission = () => { if (budget.Admissions == target) { cancellation.Cancel(); } };
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Convert(input, output, budget, new DiagnosticSink(), cancellation.Token));
            }
            else
            {
                budget.RefuseAt = point;
                var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None));
                Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
            }
            Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
            budget.RefuseAt = int.MaxValue; budget.BeforeAdmission = null; input.Position = 0; output.SetLength(0);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray()); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task HeaderSourceAndOutputBuffersStayOwnedUntilHeldIoFinishes()
    {
        using var input = Source(); using var backing = new MemoryStream(); using var output = new HeaderGateStream(backing);
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = Convert(input, output, budget, new DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyStoriesShareAllowanceAndProduceIdenticalBytes()
    {
        using var original = Source(); var source = original.ToArray(); var expected = await ConvertBytes(original);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(source), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input; using var backing = new MemoryStream(); using var output = new AsyncOnlyStream(backing, false);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected, backing.ToArray()); Assert.False(input.Disposed); Assert.False(output.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(input => input.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.All(tasks, t => Assert.False(t.IsCompleted)); foreach (var input in inputs) { input.Release.SetResult(); }
        await Task.WhenAll(tasks); Assert.Equal(0, budget.Current);
    }

    private sealed class HeaderGateStream(Stream inner) : AsyncOnlyStream(inner, false)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool gated;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            if (!gated && buffer.Span.IndexOf("word/header1.xml"u8) >= 0) { gated = true; Entered.SetResult(); await Release.Task; }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }

    [Fact]
    public async Task LargeHeaderParagraphsStreamWithoutRetainingTheirText()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 1, 100000 })
        {
            var text = string.Concat(Enumerable.Repeat("a世界🧮", count));
            using var input = Package("<text:p text:style-name=\"A\">body</text:p>", BodyStyles, Styles("<style:header><text:p>" + text + "</text:p></style:header>", "", ""));
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None); peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
            using var zip = new System.IO.Compression.ZipArchive(output, System.IO.Compression.ZipArchiveMode.Read, true);
            Assert.Equal(text, string.Concat(Read(zip, "word/header1.xml").Descendants(W + "t").Select(t => t.Value)));
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }
}

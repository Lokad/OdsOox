using System.IO.Compression;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentTableEdgeTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentTableAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TableStylesGridNestedOwnersAndRepeatBuffersRefundEveryFailure(bool cancel)
    {
        var text = string.Concat(Enumerable.Repeat("世界🧮a", 1200));
        using var original = Package(Table("<table:table-row table:number-rows-repeated=\"2\"><table:table-cell>" + Table("<table:table-row>" + Cell + "</table:table-row>") + "<text:p>" + text + "</text:p></table:table-cell></table:table-row>"),
            "<style:style style:family=\"table-cell\" style:name=\"C\"><style:text-properties fo:font-size=\"12pt\"/></style:style>", "");
        var source = original.ToArray();
        using var baseline = new TrackingBudget(32 * 1024 * 1024);
        using var expected = new MemoryStream();
        await Convert(original, expected, baseline, new DiagnosticSink(), CancellationToken.None);
        for (var point = 1; point <= baseline.Admissions; point++)
        {
            using var input = new MemoryStream(source);
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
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
                Assert.Equal(ConversionDiagnosticCode.MemoryRefused, error.Diagnostic.Code);
            }
            Assert.Equal(0, budget.Current);
            Assert.False(budget.Disposed);
            budget.BeforeAdmission = null;
            budget.RefuseAt = int.MaxValue;
            input.Position = 0;
            output.SetLength(0);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray());
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task OrdinaryAndRepeatedRowsHaveBoundedLiveStorage()
    {
        var peaks = new List<long>();
        foreach (var rows in new[] { "<table:table-row>" + Cell + "</table:table-row>", string.Concat(Enumerable.Repeat("<table:table-row>" + Cell + "</table:table-row>", 2000)), "<table:table-row table:number-rows-repeated=\"2000\">" + Cell + "</table:table-row>" })
        {
            using var input = Package(Table(rows), "", "");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak);
            Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
        Assert.InRange(peaks[2] - peaks[0], 0, 1024 * 1024);
    }

    [Fact]
    public async Task DeeplyNestedTablesUseAdmittedHeapFrames()
    {
        var body = "<text:p>bottom</text:p>";
        for (var depth = 0; depth < 120; depth++) { body = Table("<table:table-row><table:table-cell>" + body + "</table:table-cell></table:table-row>"); }
        using var input = Package(body, "", "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.True(budget.Peak > 120 * 64 * 1024);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(120, Read(zip, "word/document.xml").Descendants(W + "tbl").Count());
    }

    [Fact]
    public async Task TablesHaveIdenticalBytesWithAsyncOnlyStreamsAndConcurrentBorrowedBudgets()
    {
        using var original = Package(Table("<table:table-row table:number-rows-repeated=\"3\">" + Cell + "</table:table-row>"), "", "");
        var source = original.ToArray();
        var expected = await ConvertBytes(original);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            using var input = new AsyncOnlyStream(new MemoryStream(source), true);
            using var backing = new MemoryStream();
            using var output = new AsyncOnlyStream(backing, false);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.False(input.Disposed);
            Assert.False(output.Disposed);
            Assert.Equal(expected, backing.ToArray());
        }));
        Assert.Equal(0, budget.Current);
        using var unbounded = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        using var replay = new MemoryStream(source);
        using var sink = new MemoryStream();
        await TextDocumentConverter.ConvertAsync(replay, sink, new(UnsupportedContentHandling.Strict), unbounded, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(expected, sink.ToArray());
        Assert.Equal(0, unbounded.LiveBytes);
    }

    [Fact]
    public async Task CancellationRetainsTableStylesThroughOutstandingStylesPartIo()
    {
        using var input = Package(Table("<table:table-row>" + Cell + "</table:table-row>"), "", "");
        using var backing = new MemoryStream();
        using var output = new StylesGateStream(backing);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var conversion = Convert(input, output, budget, new DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var held = budget.Current;
        Assert.True(held > 65536);
        cancellation.Cancel();
        Assert.False(conversion.IsCompleted);
        Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current);
        Assert.False(output.Disposed);
    }

    private sealed class StylesGateStream(Stream inner) : AsyncOnlyStream(inner, false)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool gated;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            if (!gated && buffer.Span.IndexOf("word/styles.xml"u8) >= 0)
            {
                gated = true;
                Entered.SetResult();
                await Release.Task;
            }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }
}

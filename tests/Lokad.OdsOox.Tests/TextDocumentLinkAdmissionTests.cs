using System.IO.Compression;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHyperlinkTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentLinkAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BookmarkIndexesDeferredBoundariesAndRelationshipsRefundEveryFailure(bool cancel)
    {
        var markers = string.Concat(Enumerable.Range(0, 65).Select(i => "<text:bookmark text:name=\"M" + i + "\"/>"));
        var links = string.Concat(Enumerable.Range(0, 20).Select(i => Link("https://example.invalid/" + i + "/" + new string('x', 400), "label", null)));
        using var original = Package("<text:p>a " + markers + "z</text:p>" + TextDocumentTableEdgeTests.Table("<table:table-row table:number-rows-repeated=\"2\"><table:table-cell><text:p>" + links + "</text:p></table:table-cell></table:table-row>"), "", "");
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
    public async Task RepeatedTargetsKeepOneRelationshipAndBoundedLiveStorage()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 1, 2000 })
        {
            using var input = Package("<text:p>" + string.Concat(Enumerable.Repeat(Link("https://example.invalid/", "text", null), count)) + "</text:p>", "", "");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak);
            Assert.Equal(0, budget.Current);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            Assert.Single(Read(zip, "word/_rels/document.xml.rels").Descendants(), e => (string?)e.Attribute("TargetMode") == "External");
            Assert.Equal(count, Read(zip, "word/document.xml").Descendants(W + "hyperlink").Count());
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task LinkedTextStreamsInBoundedUnicodeChunksAndPreservesAsyncConcurrentBytes()
    {
        var content = "<text:p>" + Link("#M", string.Concat(Enumerable.Repeat("世界🧮", 15000)), null) + "<text:bookmark text:name=\"M\"/></text:p>";
        using var original = Package(content, "", "");
        var source = original.ToArray();
        var expected = await ConvertBytes(original);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(source), 0)).ToArray();
        var conversions = inputs.Select(async input =>
        {
            using var owned = input;
            using var backing = new MemoryStream();
            using var output = new AsyncOnlyStream(backing, false);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected, backing.ToArray());
            Assert.False(input.Disposed);
            Assert.False(output.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(input => input.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.All(conversions, conversion => Assert.False(conversion.IsCompleted));
        Assert.True(budget.Current >= 2 * 1024 * 1024);
        foreach (var input in inputs) { input.Release.SetResult(); }
        await Task.WhenAll(conversions);
        Assert.Equal(0, budget.Current);
        using var unbounded = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        using var replay = new MemoryStream(source);
        using var sink = new MemoryStream();
        await TextDocumentConverter.ConvertAsync(replay, sink, new(UnsupportedContentHandling.Strict), unbounded, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(expected, sink.ToArray());
        Assert.Equal(0, unbounded.LiveBytes);
    }

    [Fact]
    public async Task CancellationKeepsRelationshipStorageUntilOutstandingIoCompletes()
    {
        using var input = Package("<text:p>" + Link("https://example.invalid/", "label", null) + "</text:p>", "", "");
        using var backing = new MemoryStream();
        using var output = new RelationshipGateStream(backing);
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

    private sealed class RelationshipGateStream(Stream inner) : AsyncOnlyStream(inner, false)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool gated;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            if (!gated && buffer.Span.IndexOf("word/_rels/document.xml.rels"u8) >= 0)
            {
                gated = true;
                Entered.SetResult();
                await Release.Task;
            }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }
}

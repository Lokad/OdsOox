using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentNoteTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentNoteAdmissionTests
{
    private static MemoryStream Source()
    {
        var bodies = string.Concat(Enumerable.Range(0, 4).Select(i => Note(i % 2 == 0 ? "footnote" : "endnote", i == 2 ? "*" : "1", "<text:p><text:a xlink:href=\"https://example.invalid/note/" + i + "\">label</text:a></text:p>", "")));
        var repeated = "<table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row><table:table-cell table:number-columns-repeated=\"2\"><text:p>copy" + Note("footnote", "1", "<text:p>repeated body</text:p>", "") + "</text:p></table:table-cell></table:table-row></table:table>";
        return Package("<text:p>calls " + bodies + "</text:p>" + repeated, "", "<office:styles><text:notes-configuration text:note-class=\"footnote\" text:start-value=\"3\"/></office:styles>");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoteAndLocalRelationshipOwnersRefundEveryRefusalOrCancellation(bool cancel)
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
    public async Task NoteSourceAndOutputBuffersStayOwnedUntilHeldIoFinishes()
    {
        using var input = Source(); using var backing = new MemoryStream(); using var output = new NoteGateStream(backing);
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = Convert(input, output, budget, new DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyNotesShareAllowanceAndProduceIdenticalBytes()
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

    private sealed class NoteGateStream(Stream inner) : AsyncOnlyStream(inner, false)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool gated;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            if (!gated && buffer.Span.IndexOf("word/footnotes.xml"u8) >= 0) { gated = true; Entered.SetResult(); await Release.Task; }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }

    [Fact]
    public async Task LargeNoteParagraphsStreamWithoutRetainingTheirText()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 1, 100000 })
        {
            var text = string.Concat(Enumerable.Repeat("aä¸–ç•ŒðŸ§®", count));
            using var input = Package("<text:p>call" + Note("footnote", "1", "<text:p>" + text + "</text:p>", "") + "</text:p>", "", "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None); peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
            using var zip = new System.IO.Compression.ZipArchive(output, System.IO.Compression.ZipArchiveMode.Read, true);
            Assert.Equal(text, string.Concat(Read(zip, "word/footnotes.xml").Descendants(W + "t").Select(t => t.Value)));
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }
}

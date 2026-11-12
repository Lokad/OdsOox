using System.IO.Compression;
using System.Text;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentListAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ListDefinitionsPatternsHintsAndInstancesRefundEveryRefusalOrCancellation(bool cancel)
    {
        const string automatic = TextDocumentListTests.Numbers + "<style:style style:name=\"P\" style:family=\"paragraph\" style:list-style-name=\"N\"/>";
        var items = string.Concat(Enumerable.Range(0, 20).Select(index => "<text:list-item text:start-value=\"" + (index * 3 + 1) + "\"><text:p text:style-name=\"P\">x</text:p></text:list-item>"));
        using var original = Package("<text:list xml:id=\"a\">" + items + "</text:list><text:list text:style-name=\"N\" text:continue-list=\"a\"><text:list-item><text:p>end</text:p></text:list-item></text:list>", automatic, "");
        var source = original.ToArray();
        using var baseline = new TrackingBudget(16 * 1024 * 1024);
        using var expected = new MemoryStream();
        await Convert(original, expected, baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        for (var point = 1; point <= baseline.Admissions; point++)
        {
            using var input = new MemoryStream(source);
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            using var cancellation = new CancellationTokenSource();
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (cancel)
            {
                var target = point;
                budget.BeforeAdmission = () => { if (budget.Admissions == target) { cancellation.Cancel(); } };
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Convert(input, output, budget, sink, cancellation.Token));
            }
            else
            {
                budget.RefuseAt = point;
                var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, sink, CancellationToken.None));
                Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
                Assert.Equal(ConversionDiagnosticCode.MemoryRefused, error.Diagnostic.Code);
            }
            Assert.Equal(0, budget.Current);
            Assert.False(budget.Disposed);
            budget.RefuseAt = int.MaxValue;
            budget.BeforeAdmission = null;
            input.Position = 0;
            output.SetLength(0);
            await Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray());
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task SequentialItemsUseOneNativeInstanceAndBoundedLiveMetadata()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 1, 2000 })
        {
            using var input = Package("<text:list text:style-name=\"N\">" + string.Concat(Enumerable.Repeat("<text:list-item><text:p>x</text:p></text:list-item>", count)) + "</text:list>", TextDocumentListTests.Numbers, "");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            Assert.Single(Read(zip, "word/numbering.xml").Descendants(W + "num"));
            Assert.Equal(count, Read(zip, "word/document.xml").Descendants(W + "numPr").Count());
            Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task CancellationKeepsListTablesOwnedUntilTheNumberingPartWriteCompletes()
    {
        var definitions = string.Concat(Enumerable.Range(0, 100).Select(i => "<text:list-style style:name=\"N" + i + "\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"/></text:list-style>"));
        using var input = Package("<text:list text:style-name=\"N0\"><text:list-item><text:p>x</text:p></text:list-item></text:list>", definitions, "");
        using var backing = new MemoryStream();
        using var output = new NumberingGateStream(backing);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var conversion = Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var held = budget.Current;
        Assert.True(held > 2 * 1024 * 1024);
        cancellation.Cancel();
        Assert.False(conversion.IsCompleted);
        Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current);
        Assert.False(output.Disposed);
    }

    internal sealed class NumberingGateStream(Stream inner) : AsyncOnlyStream(inner, false)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool gated;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            if (!gated && buffer.Span.IndexOf("word/numbering.xml"u8) >= 0)
            {
                gated = true;
                Entered.SetResult();
                await Release.Task;
            }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }
}

using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeadingTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentHeadingAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HeadingHierarchiesPatternsAndRestartsRefundEveryRefusalOrCancellation(bool cancel)
    {
        var custom = string.Concat(Enumerable.Range(0, 17).Select(i => "<text:list-style style:name=\"N" + i + "\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"/></text:list-style><style:style style:name=\"C" + i + "\" style:family=\"paragraph\" style:list-style-name=\"N" + i + "\"/>"));
        var headings = string.Concat(Enumerable.Range(0, 17).Select(i => H(1, "custom", "text:style-name=\"C" + i + "\"")));
        using var original = Package(H(1, "a", "") + H(2, "b", "") + H(2, "c", "text:restart-numbering=\"true\" text:start-value=\"7\"") + headings
            + TextDocumentTableEdgeTests.Table("<table:table-row table:number-rows-repeated=\"2\"><table:table-cell>" + H(2, "repeat", "") + "</table:table-cell></table:table-row>"), "",
            "<office:styles>" + Outline + custom + "</office:styles>");
        var source = original.ToArray();
        using var baseline = new TrackingBudget(16 * 1024 * 1024);
        using var expected = new MemoryStream();
        await Convert(original, expected, baseline, new DiagnosticSink(), CancellationToken.None);
        for (var point = 1; point <= baseline.Admissions; point++)
        {
            using var input = new MemoryStream(source);
            using var output = new MemoryStream();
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
    public async Task SequentialHeadingsReuseTheirPatternAndInstanceWithBoundedLiveStorage()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 1, 2000 })
        {
            using var input = Package(string.Concat(Enumerable.Repeat(H(1, "title", ""), count)), "", "<office:styles>" + Outline + "</office:styles>");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            Assert.Single(Read(zip, "word/numbering.xml").Descendants(W + "num"));
            Assert.Equal(count, Read(zip, "word/document.xml").Descendants(W + "numPr").Count());
            Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task HeadingHierarchyOwnershipSurvivesHeldNumberingIoAndCancellation()
    {
        using var input = Package(H(1, "title", "") + H(2, "child", ""), "", "<office:styles>" + Outline + "</office:styles>");
        using var backing = new MemoryStream();
        using var output = new TextDocumentListAdmissionTests.NumberingGateStream(backing);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var conversion = Convert(input, output, budget, new DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var held = budget.Current;
        Assert.True(held > 1024 * 1024);
        cancellation.Cancel();
        Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task AsyncOnlyConcurrentAndUnboundedHeadingConversionsAgree()
    {
        using var original = Package(H(1, "title", "") + H(2, "child", "") + H(1, "restart", "text:restart-numbering=\"true\" text:start-value=\"7\""), "", "<office:styles>" + Outline + "</office:styles>");
        var source = original.ToArray(); var expected = await ConvertBytes(original);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(source), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input;
            using var backing = new MemoryStream();
            using var output = new AsyncOnlyStream(backing, false);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected, backing.ToArray()); Assert.False(input.Disposed); Assert.False(output.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(input => input.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.All(tasks, task => Assert.False(task.IsCompleted));
        foreach (var input in inputs) { input.Release.SetResult(); }
        await Task.WhenAll(tasks); Assert.Equal(0, budget.Current);
        using var unbounded = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        using var replay = new MemoryStream(source); using var unboundedOutput = new MemoryStream();
        await TextDocumentConverter.ConvertAsync(replay, unboundedOutput, new(UnsupportedContentHandling.Strict), unbounded, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(expected, unboundedOutput.ToArray()); Assert.Equal(0, unbounded.LiveBytes);
    }
}

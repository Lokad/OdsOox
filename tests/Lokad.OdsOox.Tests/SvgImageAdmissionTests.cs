using System.Text;

namespace Lokad.OdsOox.Tests;

public sealed class SvgImageAdmissionTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task SvgXmlWindowsAlternativesRepeatsAndStoriesRefundEveryRefusalAndCancellation(bool document)
    {
        var prepared = await FeatureFixtureSource.CreateAsync("svg-images." + (document ? "odt" : "ods") + ".xml");
        await ConversionAdmissionAssertions.SweepAsync(prepared.Input,
            document ? TextDocumentConversionTests.Convert : SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task SvgValidationKeepsBorrowedStorageUntilPendingRawByteWriteCompletes(bool document)
    {
        var random = new Random(671); var comment = new string(Enumerable.Range(0, 250000).Select(_ => (char)random.Next(65, 123)).ToArray());
        var svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><!--" + comment + "--></svg>");
        using var input = SvgImageTests.Source(document, "vector-only", "svg:width=\"48pt\" svg:height=\"24pt\"", svg);
        using var backing = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var output = new ZipPartGateStream(backing, (document ? "word" : "xl") + "/media/image1.svg");
        using var cancellation = new CancellationTokenSource();
        var convert = document ? TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token)
            : SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current;
        Assert.True(held > 1024 * 1024); cancellation.Cancel(); Assert.False(convert.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => convert);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed); Assert.True(input.CanRead);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task EncodedSvgSizeDoesNotBecomeRetainedPayloadStorage(bool document)
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 100000 })
        {
            var svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\">" + string.Concat(Enumerable.Repeat("<rect width=\"1\" height=\"1\"/>", count)) + "</svg>");
            using var input = SvgImageTests.Source(document, "vector-only", "svg:width=\"48pt\" svg:height=\"24pt\"", svg); using var output = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024);
            await SvgImageTests.Run(document, input, output, UnsupportedContentHandling.Strict, budget, new SpreadsheetConversionTests.DiagnosticSink());
            Assert.Equal(0, budget.Current); peaks.Add(budget.Peak);
            await SvgImageTests.Inspect(document, output.ToArray(), true, false, svg);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }
}

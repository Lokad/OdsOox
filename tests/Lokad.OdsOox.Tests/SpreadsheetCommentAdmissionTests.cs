
namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetCommentAdmissionTests
{
    private static MemoryStream Source() => SpreadsheetCommentTests.Source(
        SpreadsheetCommentTests.Note("<dc:creator>Ada _x0041_</dc:creator><text:p>Body <text:span text:style-name=\"B\">bold</text:span> ðŸ§®</text:p>", "office:display=\"true\" svg:width=\"2in\" xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" draw:style-name=\"Shadow\""),
        SpreadsheetNoteShadowTests.Style + "<style:style style:name=\"B\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style>", "table:number-rows-repeated=\"3\"", "table:number-columns-repeated=\"4\"");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryNoteAdmissionRefundsAfterRefusalOrCancellationAndAllowsReuse(bool cancel)
    {
        using var original = Source(); var bytes = original.ToArray();
        await ConversionAdmissionAssertions.SweepAsync(bytes, SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    [Theory]
    [InlineData("xl/comments1.xml")]
    [InlineData("xl/drawings/notes1.vml")]
    [InlineData("xl/worksheets/_rels/sheet1.xml.rels")]
    public async Task NoteBodiesAndBindingsStayOwnedAcrossHeldCanceledWrites(string part)
    {
        using var input = Source(); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, part);
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyNoteConversionsShareTheBorrowedBudget()
    {
        using var original = Source(); var bytes = original.ToArray(); using var expected = await SpreadsheetFormulaTests.Convert(original); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(bytes), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input; using var output = new MemoryStream(); using var forward = new AsyncOnlyStream(output, false);
            await SpreadsheetConversionTests.Convert(input, forward, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray()); Assert.False(forward.Disposed);
        }).ToArray();
        await Task.WhenAll(inputs.Select(i => i.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30)); Assert.All(tasks, t => Assert.False(t.IsCompleted));
        foreach (var input in inputs) { input.Release.SetResult(); } await Task.WhenAll(tasks); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ProcessedOrdinaryRowsDoNotAccumulateNoteHistory()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 10, 2000 })
        {
            using var input = Source(); using var zip = new System.IO.Compression.ZipArchive(input, System.IO.Compression.ZipArchiveMode.Update, true);
            var content = SpreadsheetConversionTests.ReadXml(zip, "content.xml"); System.Xml.Linq.XNamespace t = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var table = content.Descendants(t + "table").Single(); table.Add(Enumerable.Range(0, count).Select(_ => new System.Xml.Linq.XElement(t + "table-row")));
            zip.GetEntry("content.xml")?.Delete(); using (var stream = zip.CreateEntry("content.xml").Open()) { content.Save(stream); } zip.Dispose(); input.Position = 0;
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }
}

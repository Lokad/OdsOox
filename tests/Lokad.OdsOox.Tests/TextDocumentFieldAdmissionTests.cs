using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeaderFooterTests;
using static Lokad.OdsOox.Tests.TextDocumentTemporalTests;
using static Lokad.OdsOox.Tests.TextDocumentMetadataTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentFieldAdmissionTests
{
    private static MemoryStream Source()
    {
        var note = TextDocumentNoteTests.Note("footnote", "1", "<text:p>note <text:page-count>1</text:page-count> <text:time style:data-style-name=\"T\">14:05:06</text:time></text:p>", "text:id=\"n\"");
        var date = Data("date", "D", IsoDate + "<number:text>" + new string('x', 2048) + "</number:text>", "");
        var replay = "<table:table xmlns:q=\"http://openoffice.org/2004/writer\" table:name=\"Replay\"><table:table-column table:number-columns-repeated=\"2\"/><table:table-row><table:table-cell table:number-columns-repeated=\"2\"><text:p><text:variable-set text:name=\"Client\" office:value-type=\"string\" text:formula=\"q:&quot;Red&quot;\">Red</text:variable-set><text:sequence text:name=\"Figure\" text:formula=\"q:Figure+1\">1</text:sequence></text:p></table:table-cell></table:table-row></table:table>";
        return WithMetadata(Package(TextDocumentVariableTests.Declarations + replay + "<text:p>" + TextDocumentVariableTests.Set("Red 世界 🧮", "value") + " " + TextDocumentVariableTests.Get + " " + TextDocumentVariableTests.Seq("Figure+1", "1", "text:ref-name=\"figure\"") + " <text:user-field-get text:name=\"User\">Global</text:user-field-get><text:variable-set text:name=\"Client\" office:value-type=\"string\">Buffered</text:variable-set><text:variable-set xmlns:ooow=\"http://openoffice.org/2004/writer\" text:name=\"Client\" office:value-type=\"string\" text:formula=\"ooow:&quot;Literal&quot;\">Literal</text:variable-set></text:p><text:p text:style-name=\"A\"><text:bookmark text:name=\"target weird🧮\"/>body <text:page-number>1</text:page-number>; <text:note-ref text:ref-name=\"n\" text:note-class=\"footnote\" text:reference-format=\"text\">1</text:note-ref> <text:date style:data-style-name=\"D\" text:fixed=\"true\">2000-02-29</text:date> <text:title>Title</text:title>" + note + "</text:p>", BodyStyles + date + Data("time", "T", Clock, ""),
            Styles("<style:header><text:p>header <text:bookmark-ref text:ref-name=\"target weird🧮\">1</text:bookmark-ref> <text:date style:data-style-name=\"D\">2024</text:date> <text:user-defined text:name=\"Client\">cached</text:user-defined></text:p></style:header>", Data("date", "D", "<number:year number:style=\"long\"/>", ""), "")),
            "<dc:title>Title</dc:title><meta:user-defined meta:name=\"Client\">" + new string('x', 2048) + "</meta:user-defined>");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FieldTargetsAndStoryBuffersRefundEveryRefusalOrCancellation(bool cancel)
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
    public async Task FieldSourceAndOutputBuffersStayOwnedUntilHeldIoFinishes()
    {
        using var input = Source(); using var backing = new MemoryStream(); using var output = new FieldGateStream(backing);
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = Convert(input, output, budget, new DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyFieldsShareAllowanceAndProduceIdenticalBytes()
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

    private sealed class FieldGateStream(Stream inner) : AsyncOnlyStream(inner, false)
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

    [Theory]
    [InlineData("page-number")]
    [InlineData("date")]
    public async Task LargeFieldCachesStreamWithoutRetainingTheirText(string kind)
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 1, 100000 })
        {
            var text = string.Concat(Enumerable.Repeat("a世界🧮", count));
            using var input = Package("<text:p><text:" + kind + ">" + text + "</text:" + kind + "></text:p>", "", "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None); peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
            using var zip = new System.IO.Compression.ZipArchive(output, System.IO.Compression.ZipArchiveMode.Read, true);
            Assert.Equal(text, string.Concat(Read(zip, "word/document.xml").Descendants(W + "t").Select(t => t.Value)));
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }
}

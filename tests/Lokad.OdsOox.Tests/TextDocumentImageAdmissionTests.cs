using System.Buffers.Binary;
using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentImageTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentImageAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MediaGraphicStylesMetadataAndDeferredFramesRefundEveryFailure(bool cancel)
    {
        var frame = Frame("svg:width=\"30pt\" svg:height=\"18pt\"");
        var body = "<draw:frame text:anchor-type=\"page\" text:anchor-page-number=\"1\" svg:width=\"30pt\" svg:height=\"18pt\"><draw:image xlink:href=\"Pictures/image.png\"/><svg:desc>" + new string('x', 9000) + "</svg:desc></draw:frame><text:p>first</text:p>"
            + TextDocumentTableEdgeTests.Table("<table:table-row table:number-rows-repeated=\"2\"><table:table-cell><text:p>before " + frame + " after</text:p></table:table-cell></table:table-row>");
        using var original = ImagePackage(body, InlineStyle, "", Png, "image/png");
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
            budget.RefuseAt = int.MaxValue; budget.BeforeAdmission = null;
            input.Position = 0; output.SetLength(0);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), output.ToArray());
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task LargePayloadsAndRepeatedDrawingsUseBoundedLiveStorage()
    {
        var peaks = new List<long>();
        var large = LargePng();
        foreach (var (payload, count) in new[] { (Png, 1), (large, 1), (Png, 1000) })
        {
            using var input = ImagePackage("<text:p>" + string.Concat(Enumerable.Repeat(Frame("svg:width=\"30pt\" svg:height=\"18pt\""), count)) + "</text:p>", InlineStyle, "", payload, "image/png");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak);
            Assert.Equal(0, budget.Current);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            var entry = zip.GetEntry("word/media/image0.png") ?? throw new InvalidDataException();
            using var stream = entry.Open();
            using var actual = new MemoryStream(); stream.CopyTo(actual);
            Assert.Equal(payload, actual.ToArray());
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
        Assert.InRange(peaks[2] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task AsyncOnlyOverlappingAndUnboundedImageConversionsHaveIdenticalBytes()
    {
        using var original = ImagePackage("<text:p>" + Frame("svg:width=\"30pt\" svg:height=\"18pt\"") + "</text:p>", InlineStyle, "", Jpeg, "image/jpeg");
        var source = original.ToArray();
        var expected = await ConvertBytes(original);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 2).Select(_ => new ParsingGateStream(new MemoryStream(source), 0)).ToArray();
        var tasks = inputs.Select(async input =>
        {
            using var owned = input;
            using var backing = new MemoryStream();
            using var output = new AsyncOnlyStream(backing, false);
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            Assert.False(input.Disposed); Assert.False(output.Disposed);
            Assert.Equal(expected, backing.ToArray());
        }).ToArray();
        await Task.WhenAll(inputs.Select(input => input.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.All(tasks, task => Assert.False(task.IsCompleted));
        foreach (var input in inputs) { input.Release.SetResult(); }
        await Task.WhenAll(tasks);
        Assert.Equal(0, budget.Current);
        using var unbounded = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        using var replay = new MemoryStream(source);
        using var output = new MemoryStream();
        await TextDocumentConverter.ConvertAsync(replay, output, new(UnsupportedContentHandling.Strict), unbounded, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(expected, output.ToArray()); Assert.Equal(0, unbounded.LiveBytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationRetainsMediaOrFrameMetadataUntilOutstandingIoFinishes(bool metadata)
    {
        var random = new Random(351);
        var title = new string(Enumerable.Range(0, 100000).Select(_ => (char)random.Next(33, 127)).ToArray());
        var description = new XElement(XName.Get("desc", "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0"), title).ToString(SaveOptions.DisableFormatting);
        var frame = Frame("svg:width=\"30pt\" svg:height=\"18pt\"").Replace("</draw:frame>", description + "</draw:frame>", StringComparison.Ordinal);
        using var input = ImagePackage("<text:p>" + frame + "</text:p>", InlineStyle, "", Png, "image/png");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var backing = new MemoryStream();
        using var output = new ImageGateStream(backing, budget, metadata);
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

    private sealed class ImageGateStream(Stream inner, TrackingBudget budget, bool metadata) : AsyncOnlyStream(inner, false)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool gated;
        private bool document;
        private long beforeDocument;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            if (buffer.Span.IndexOf("word/document.xml"u8) >= 0) { document = true; beforeDocument = budget.Current; }
            if (!gated && (metadata ? document && budget.Current >= beforeDocument + 384 * 1024 : buffer.Span.IndexOf("word/media/"u8) >= 0))
            { gated = true; Entered.SetResult(); await Release.Task; }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }

    private static byte[] LargePng()
    {
        var original = Png;
        var data = new byte[4 * 1024 * 1024];
        new Random(107).NextBytes(data);
        using var stream = new MemoryStream();
        stream.Write(original.AsSpan(0, original.Length - 12));
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, (uint)data.Length); stream.Write(number);
        ReadOnlySpan<byte> type = "npAD"u8;
        stream.Write(type); stream.Write(data);
        var crc = uint.MaxValue;
        foreach (var value in type) { crc = Byte(crc, value); }
        foreach (var value in data) { crc = Byte(crc, value); }
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc); stream.Write(number);
        stream.Write(original.AsSpan(original.Length - 12));
        return stream.ToArray();
        static uint Byte(uint crc, byte value)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) { crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320U); }
            return crc;
        }
    }
}

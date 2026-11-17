using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ImageStreamingTests
{
    [Theory]
    [InlineData(false, "png")] [InlineData(true, "png")]
    [InlineData(false, "jpeg")] [InlineData(true, "jpeg")]
    [InlineData(false, "svg")] [InlineData(true, "svg")]
    [InlineData(false, "utf16-svg")] [InlineData(true, "utf16-svg")]
    [InlineData(false, "large-png")] [InlineData(true, "large-png")]
    [InlineData(false, "large-jpeg")] [InlineData(true, "large-jpeg")]
    [InlineData(false, "large-svg")] [InlineData(true, "large-svg")]
    [InlineData(false, "attribute-svg")] [InlineData(true, "attribute-svg")]
    public async Task FragmentedReadsPreserveExactPackagesAndOriginalEncodedImages(bool document, string format)
    {
        var payload = Payload(format); using var source = Source(document, payload, format);
        var original = source.ToArray(); using var baseline = new MemoryStream(original, false); var (expected, _) = await Convert(document, baseline);
        using var fragmented = new FragmentedInputStream(new MemoryStream(original, false), format.StartsWith("large-", StringComparison.Ordinal) ? 4093 : 3);
        var (actual, _) = await Convert(document, fragmented);
        Assert.False(fragmented.Disposed);
        AssertPayloadsEqual(expected, actual);
        await SvgImageTests.WithFile(document, actual, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var part = Assert.Single(zip.Entries, e => e.FullName.StartsWith(document ? "word/media/" : "xl/media/", StringComparison.Ordinal));
            using var input = part.Open(); using var copy = new MemoryStream(); input.CopyTo(copy); Assert.Equal(payload, copy.ToArray());
        });
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ParserLookaheadTracksBytesRatherThanInputReadRequests(bool document)
    {
        using var source = document ? TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", "")
            : SpreadsheetStyleTests.Package("", "", SpreadsheetImageTests.Table("<table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p>keep</text:p></table:table-cell></table:table-row>"));
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var content = TextDocumentConversionTests.Read(zip, "content.xml"); content.Root?.AddFirst(new XComment(new string('x', 17000)));
            zip.GetEntry("content.xml")?.Delete(); using var output = zip.CreateEntry("content.xml", CompressionLevel.NoCompression).Open(); content.Save(output);
        }
        var original = source.ToArray(); using var baseline = new MemoryStream(original, false); var (expected, normalPeak) = await Convert(document, baseline);
        using var fragmented = new FragmentedInputStream(new MemoryStream(original, false), 3); var (actual, fragmentedPeak) = await Convert(document, fragmented);
        Assert.Equal(expected, actual); Assert.InRange(fragmentedPeak - normalPeak, -65536, 65536);
    }

    [Theory]
    [InlineData(false, "xml")] [InlineData(true, "xml")]
    [InlineData(false, "jpeg")] [InlineData(true, "jpeg")]
    [InlineData(false, "svg")] [InlineData(true, "svg")]
    public async Task PendingPartialReadsRetainAdmissionUntilTheirBorrowerCompletes(bool document, string kind)
    {
        using var prepared = Source(document, Payload(kind == "xml" ? "jpeg" : kind), kind == "xml" ? "jpeg" : kind);
        var bytes = prepared.ToArray(); using var input = new PartialReadGate(new MemoryStream(bytes, false), ZipPartReadStream.FindPayload(bytes, kind == "xml" ? "content.xml" : "Pictures/image.png"));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = Run(document, input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
            cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current);
        }
        finally { input.Release.TrySetResult(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); Assert.False(input.Disposed);
        using var replay = new MemoryStream(bytes, false); using var recovered = new MemoryStream();
        await Run(document, replay, recovered, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
        using var baseline = new MemoryStream(bytes, false); var (expected, _) = await Convert(document, baseline); Assert.Equal(expected, recovered.ToArray());
    }

    private sealed class PartialReadGate(Stream inner, long payload) : AsyncOnlyStream(inner, true)
    {
        private bool armed, gated;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override long Position { get => base.Position; set { base.Position = value; armed = value == payload; } }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
        {
            if (armed && Position > payload && !gated) { gated = true; Entered.SetResult(); await Release.Task; }
            return await base.ReadAsync(buffer[..(armed ? Math.Min(3, buffer.Length) : buffer.Length)], CancellationToken.None);
        }
    }

    internal static byte[] Payload(string format) => format switch
    {
        "png" => TextDocumentImageTests.Png,
        "jpeg" => TextDocumentImageTests.Jpeg,
        "svg" => Encoding.UTF8.GetBytes(SvgImageTests.Svg),
        "utf16-svg" => Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("<?xml version=\"1.0\" encoding=\"utf-16\"?>" + SvgImageTests.Svg)).ToArray(),
        "large-png" => TextDocumentImageAdmissionTests.LargePng(),
        "large-jpeg" => LargeJpeg(),
        "large-svg" => Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\">" + string.Concat(Enumerable.Repeat("<rect width=\"1\" height=\"1\"/>", 6000)) + "</svg>"),
        "attribute-svg" => Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" aria-label=\"" + new string('a', 17000) + "\"/>"),
        _ => throw new ArgumentException("Unknown test image format.", nameof(format))
    };

    internal static MemoryStream Source(bool document, byte[] payload, string format)
    {
        const string size = "svg:width=\"48pt\" svg:height=\"24pt\"";
        var media = "image/" + (format.EndsWith("svg", StringComparison.Ordinal) ? "svg+xml" : format.EndsWith("png", StringComparison.Ordinal) ? "png" : "jpeg");
        return document
            ? TextDocumentImageTests.ImagePackage("<text:p>keep " + TextDocumentImageTests.Frame(size) + "</text:p>", TextDocumentImageTests.InlineStyle, "", payload, media)
            : SpreadsheetImageTests.Source(SpreadsheetImageTests.Table(SpreadsheetImageTests.Cell("<text:p>keep</text:p>" + SpreadsheetImageTests.Frame(size), "", "")), "", payload, media);
    }

    private static byte[] LargeJpeg()
    {
        var original = TextDocumentImageTests.Jpeg; var payload = new byte[64000]; new Random(712).NextBytes(payload);
        var result = new byte[original.Length + payload.Length + 4]; original.AsSpan(0, 2).CopyTo(result);
        result[2] = 0xff; result[3] = 0xef; BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(4), (ushort)(payload.Length + 2));
        payload.CopyTo(result, 6); original.AsSpan(2).CopyTo(result.AsSpan(payload.Length + 6)); return result;
    }

    private static async Task<(byte[] Bytes, long Peak)> Convert(bool document, Stream source)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Run(document, source, output, budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
        return (output.ToArray(), budget.Peak);
    }

    private static Task Run(bool document, Stream source, Stream target, IMemoryBudget budget, IConversionDiagnosticSink sink, CancellationToken token)
        => document ? TextDocumentConversionTests.Convert(source, target, budget, sink, token) : SpreadsheetConversionTests.Convert(source, target, budget, sink, token);

    private static void AssertPayloadsEqual(byte[] expected, byte[] actual)
    {
        using var before = new ZipArchive(new MemoryStream(expected, false)); using var after = new ZipArchive(new MemoryStream(actual, false));
        Assert.Equal(before.Entries.Select(e => e.FullName), after.Entries.Select(e => e.FullName));
        foreach (var (a, b) in before.Entries.Zip(after.Entries))
        {
            using var input = a.Open(); using var output = b.Open(); using var x = new MemoryStream(); using var y = new MemoryStream(); input.CopyTo(x); output.CopyTo(y); Assert.Equal(x.ToArray(), y.ToArray());
        }
    }
}

using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class InputStagingTests
{
    public static IEnumerable<object[]> Shapes()
    {
        foreach (var document in new[] { false, true })
        {
            foreach (var length in new[] { 65535, 65536, 65537, 9 * 65536 + 31 })
            { yield return [document, length, int.MaxValue]; }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OptionsRequireExplicitBufferingAndValidateBothPolicies(bool document)
    {
        if (document)
        {
            Assert.Equal(NonSeekableInputHandling.Reject, new TextDocumentConversionOptions(UnsupportedContentHandling.Strict).NonSeekableInput);
            Assert.Equal(NonSeekableInputHandling.Buffer, new TextDocumentConversionOptions(UnsupportedContentHandling.AllowLossy, NonSeekableInputHandling.Buffer).NonSeekableInput);
            Assert.Equal("nonSeekableInput", Assert.Throws<ArgumentOutOfRangeException>(() => new TextDocumentConversionOptions(UnsupportedContentHandling.Strict, (NonSeekableInputHandling)2)).ParamName);
            Assert.Equal("unsupportedContent", Assert.Throws<ArgumentOutOfRangeException>(() => new TextDocumentConversionOptions((UnsupportedContentHandling)2, (NonSeekableInputHandling)2)).ParamName);
        }
        else
        {
            Assert.Equal(NonSeekableInputHandling.Reject, new SpreadsheetConversionOptions(UnsupportedContentHandling.Strict).NonSeekableInput);
            Assert.Equal(NonSeekableInputHandling.Buffer, new SpreadsheetConversionOptions(UnsupportedContentHandling.AllowLossy, NonSeekableInputHandling.Buffer).NonSeekableInput);
            Assert.Equal("nonSeekableInput", Assert.Throws<ArgumentOutOfRangeException>(() => new SpreadsheetConversionOptions(UnsupportedContentHandling.Strict, (NonSeekableInputHandling)2)).ParamName);
            Assert.Equal("unsupportedContent", Assert.Throws<ArgumentOutOfRangeException>(() => new SpreadsheetConversionOptions((UnsupportedContentHandling)2, (NonSeekableInputHandling)2)).ParamName);
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task SegmentBoundariesAndIndexGrowthPreserveExactConvertedBytes(bool document, int length, int readSize)
    {
        var source = StoredPackage(document, length); var baseline = await Run(document, source, false, false, int.MaxValue, UnsupportedContentHandling.Strict);
        var buffered = await Run(document, source, true, false, readSize, UnsupportedContentHandling.Strict);
        Assert.Null(buffered.Failure); Assert.Equal(baseline.Output, buffered.Output); Assert.Empty(buffered.Diagnostics); Assert.Equal(source.Length, buffered.ReadBytes);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 7)]
    [InlineData(true, 7)]
    public async Task ShortReadsFillSegmentsWithoutLosingBytesOrQueryingInputPositions(bool document, int readSize)
    {
        var source = StoredPackage(document, 65537); var baseline = await Run(document, source, false, false, int.MaxValue, UnsupportedContentHandling.Strict);
        var buffered = await Run(document, source, true, true, readSize, UnsupportedContentHandling.Strict);
        Assert.Null(buffered.Failure); Assert.Equal(baseline.Output, buffered.Output); Assert.Equal(source.Length, buffered.ReadBytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnablingBufferingLeavesSeekableReadsAndAdmissionsUnchanged(bool document)
    {
        var source = StoredPackage(document, 65537); using var budgetA = new TrackingBudget(32 * 1024 * 1024); using var budgetB = new TrackingBudget(32 * 1024 * 1024);
        using var a = new ObservedInput(new MemoryStream(source, false), true, int.MaxValue); using var b = new ObservedInput(new MemoryStream(source, false), true, int.MaxValue); using var outputA = new MemoryStream(); using var outputB = new MemoryStream();
        await Convert(document, a, outputA, budgetA, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None, NonSeekableInputHandling.Reject, UnsupportedContentHandling.Strict);
        await Convert(document, b, outputB, budgetB, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None, NonSeekableInputHandling.Buffer, UnsupportedContentHandling.Strict);
        Assert.Equal(outputA.ToArray(), outputB.ToArray()); Assert.Equal(a.ReadBytes, b.ReadBytes); Assert.Equal(budgetA.Requests, budgetB.Requests); Assert.Equal(budgetA.Peak, budgetB.Peak);
        Assert.Equal(0, budgetA.Current); Assert.Equal(0, budgetB.Current);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task OriginalProducerSuccessOrStrictFailureKeepsTheSameContentDiagnostics(bool document, bool lossy)
    {
        var source = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures/producer", document ? "writer-default.odt" : "calc-default.ods"));
        var policy = lossy ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict;
        var baseline = await Run(document, source, false, false, int.MaxValue, policy); var buffered = await Run(document, source, true, false, int.MaxValue, policy);
        Assert.Equal(baseline.Failure, buffered.Failure); Assert.Equal(baseline.Diagnostics, buffered.Diagnostics); Assert.Equal(baseline.Output, buffered.Output);
        if (lossy) { Assert.Null(buffered.Failure); Assert.NotEmpty(buffered.Diagnostics); } else { Assert.Equal(ConversionFailure.UnsupportedContent, buffered.Failure); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidAndWrongFamilyPackagesKeepTheirOriginalFailures(bool document)
    {
        foreach (var source in new[] { Array.Empty<byte>(), new byte[] { 1, 2, 3 }, StoredPackage(!document, 4096) })
        {
            var baseline = await Run(document, source, false, false, int.MaxValue, UnsupportedContentHandling.Strict); var buffered = await Run(document, source, true, false, int.MaxValue, UnsupportedContentHandling.Strict);
            Assert.NotNull(baseline.Failure); Assert.Equal(baseline.Failure, buffered.Failure); Assert.Equal(baseline.Diagnostics, buffered.Diagnostics); Assert.Empty(buffered.Output);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidOutputAndPreCancellationRejectBeforeReadingOrAdmission(bool document)
    {
        var source = StoredPackage(document, 4096); using var input = new ObservedInput(new MemoryStream(source), false, int.MaxValue); using var output = new MemoryStream(); output.WriteByte(1);
        using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ArgumentException>(() => Convert(document, input, output, budget, sink, CancellationToken.None, NonSeekableInputHandling.Buffer, UnsupportedContentHandling.Strict)); Assert.Equal("output", error.ParamName);
        output.SetLength(0); output.Position = 0; using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Convert(document, input, output, budget, sink, cancellation.Token, NonSeekableInputHandling.Buffer, UnsupportedContentHandling.Strict));
        Assert.Equal(0, input.ReadBytes); Assert.Equal(0, budget.Admissions); Assert.Empty(sink.Diagnostics); Assert.False(input.Disposed);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public async Task InitialRefusalReadsNothingAndRefundsTheBorrowedRoot(bool document, int refusal)
    {
        using var input = new ObservedInput(new MemoryStream(StoredPackage(document, 4096)), false, int.MaxValue); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024) { RefuseAt = refusal };
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None, NonSeekableInputHandling.Buffer, UnsupportedContentHandling.Strict));
        Assert.Equal(ConversionFailure.ResourceLimit, error.Failure); Assert.Equal(ConversionDiagnosticCode.MemoryRefused, error.Diagnostic.Code); Assert.Equal(0, input.ReadBytes); Assert.Equal(0, output.Length); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed); Assert.False(input.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefusalAndCancellationAtEveryAdmissionPermitSameRootReplay(bool document)
    {
        var source = StoredPackage(document, 5 * 65536 + 31, splitPadding: true);
        await ConversionAdmissionAssertions.SweepAsync(source, async (input, output, budget, sink, token) =>
        {
            using var forward = new AsyncOnlyStream(input, false);
            await Convert(document, forward, output, budget, sink, token, NonSeekableInputHandling.Buffer, UnsupportedContentHandling.Strict);
            Assert.False(forward.Disposed);
        }, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CallerReadFailuresPropagateWithoutDiagnosticsAndPermitRootReuse(bool document)
    {
        var source = StoredPackage(document, 5 * 65536 + 31); using var budget = new TrackingBudget(32 * 1024 * 1024); var failure = new IOException("borrowed read failure");
        using var input = new ObservedInput(new MemoryStream(source), false, int.MaxValue) { FailAt = 2, Failure = failure }; using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<IOException>(() => Convert(document, input, output, budget, sink, CancellationToken.None, NonSeekableInputHandling.Buffer, UnsupportedContentHandling.Strict));
        Assert.Same(failure, error); Assert.Empty(sink.Diagnostics); Assert.True(input.ReadBytes > 0); Assert.Equal(0, output.Length); Assert.Equal(0, budget.Current); Assert.False(input.Disposed);
        using var next = new ObservedInput(new MemoryStream(source), false, int.MaxValue); await Convert(document, next, output, budget, sink, CancellationToken.None, NonSeekableInputHandling.Buffer, UnsupportedContentHandling.Strict); Assert.True(output.Length > 0); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingInputIOKeepsItsBufferAdmittedUntilTheBorrowerCompletes(bool document)
    {
        using var input = new ReadGate(new MemoryStream(StoredPackage(document, 65537)), int.MaxValue, 0); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = Convert(document, input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token, NonSeekableInputHandling.Buffer, UnsupportedContentHandling.Strict);
        try { await input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024); cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); }
        finally { input.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { } }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); Assert.Equal(0, output.Length); Assert.False(input.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StagedSourceCapacityRemainsAdmittedThroughOutputFinalization(bool document)
    {
        var source = StoredPackage(document, 5 * 65536 + 31); var heldBytes = new List<long>();
        foreach (var buffer in new[] { false, true })
        {
            using var input = new ObservedInput(new MemoryStream(source), !buffer, int.MaxValue); using var backing = new MemoryStream(); using var output = new FinalizationGateStream(backing); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
            var operation = Convert(document, input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token, buffer ? NonSeekableInputHandling.Buffer : NonSeekableInputHandling.Reject, UnsupportedContentHandling.Strict);
            try { await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); heldBytes.Add(budget.Current); cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(heldBytes[^1], budget.Current); }
            finally { output.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { } }
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); Assert.False(input.Disposed);
        }
        Assert.InRange(heldBytes[1] - heldBytes[0], source.Length, source.Length + 128 * 1024);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentBufferedConversionsShareOnlyTheBorrowedRoot(bool document)
    {
        const int stagedBytes = 65536;
        var source = StoredPackage(document, 5 * stagedBytes + 31);
        using var budget = new TrackingBudget(64 * 1024 * 1024);
        var inputs = Enumerable.Range(0, 4)
            .Select(_ => new ReadGate(new MemoryStream(source, false), stagedBytes / 2, stagedBytes)).ToArray();
        var conversions = inputs.Select(async input =>
        {
            using var owned = input;
            using var output = new MemoryStream();
            await Convert(document, input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(),
                CancellationToken.None, NonSeekableInputHandling.Buffer, UnsupportedContentHandling.Strict);
            Assert.False(input.Disposed);
            Assert.Equal(source.Length, input.ReadBytes);
            return output.ToArray();
        }).ToArray();
        byte[][] results;
        try
        {
            await Task.WhenAll(inputs.Select(input => input.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.All(conversions, conversion => Assert.False(conversion.IsCompleted));
            Assert.All(inputs, input => Assert.Equal(stagedBytes, input.ReadBytes));
            Assert.True(budget.Current >= inputs.LongLength * stagedBytes);
        }
        finally
        {
            foreach (var input in inputs) { input.Release.TrySetResult(); }
            results = await Task.WhenAll(conversions);
        }
        Assert.All(results, bytes => Assert.Equal(results[0], bytes));
        Assert.Equal(0, budget.Current);
        Assert.False(budget.Disposed);
    }

    private static async Task<Outcome> Run(bool document, byte[] source, bool buffer, bool forwardOutput, int readSize, UnsupportedContentHandling policy)
    {
        using var input = new ObservedInput(new MemoryStream(source, false), !buffer, readSize); using var backing = new MemoryStream(); using var forward = new AsyncOnlyStream(backing, false); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink(); ConversionFailure? failure = null;
        try { await Convert(document, input, forwardOutput ? forward : backing, budget, sink, CancellationToken.None, buffer ? NonSeekableInputHandling.Buffer : NonSeekableInputHandling.Reject, policy); }
        catch (ConversionException error) { failure = error.Failure; }
        Assert.Equal(0, budget.Current); Assert.False(budget.Disposed); Assert.False(input.Disposed); Assert.False(forward.Disposed); Assert.True(backing.CanWrite);
        return new(backing.ToArray(), sink.Diagnostics.ToArray(), failure, input.ReadBytes);
    }
    private sealed record Outcome(byte[] Output, ConversionDiagnostic[] Diagnostics, ConversionFailure? Failure, long ReadBytes);
    private static Task Convert(bool document, Stream input, Stream output, IMemoryBudget budget, IConversionDiagnosticSink sink, CancellationToken token, NonSeekableInputHandling buffering, UnsupportedContentHandling policy)
        => document ? TextDocumentConverter.ConvertAsync(input, output, new(policy, buffering), budget, sink, token) : SpreadsheetConverter.ConvertAsync(input, output, new(policy, buffering), budget, sink, token);

    private static byte[] StoredPackage(bool document, int size) => StoredPackage(document, size, splitPadding: false);

    private static byte[] StoredPackage(bool document, int size, bool splitPadding)
    {
        using var original = document ? TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "")
            : SpreadsheetConversionTests.Package("<table:table table:name=\"Data\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p>keep 世界</text:p></table:table-cell></table:table-row></table:table>");
        using var zip = new ZipArchive(original, ZipArchiveMode.Read); var parts = zip.Entries.Select(entry => { using var input = entry.Open(); using var bytes = new MemoryStream(); input.CopyTo(bytes); return (entry.FullName, Bytes: bytes.ToArray()); }).ToArray();
        var initial = Build(0); Assert.True(initial.Length < size); var result = Build(size - initial.Length); Assert.Equal(size, result.Length); return result;
        byte[] Build(int padding)
        {
            // Keep the content's final short XML read and the full staged ZIP length.
            // Moving whole windows avoids repeating the same large growth sweep in both content passes.
            const int xmlReadWindow = 4096;
            var manifestPadding = splitPadding ? Math.Max(0, padding / xmlReadWindow - 8) * xmlReadWindow : 0;
            using var output = new MemoryStream();
            using (var package = new ZipArchive(output, ZipArchiveMode.Create, true))
            {
                foreach (var part in parts)
                {
                    var entry = package.CreateEntry(part.FullName, CompressionLevel.NoCompression); entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero); using var stream = entry.Open(); stream.Write(part.Bytes);
                    var gap = part.FullName switch
                    {
                        "content.xml" => padding - manifestPadding,
                        "META-INF/manifest.xml" => manifestPadding,
                        _ => 0
                    };
                    if (gap != 0) { stream.Write(System.Text.Encoding.ASCII.GetBytes(new string(' ', gap))); }
                }
            }
            return output.ToArray();
        }
    }
    private class ObservedInput(Stream inner, bool seekable, int readSize) : AsyncOnlyStream(inner, seekable)
    {
        private int reads;
        public long ReadBytes { get; private set; }
        public int FailAt { get; init; } = int.MaxValue;
        public IOException Failure { get; init; } = new("read failure");
        public override long Position
        {
            get => CanSeek ? base.Position : throw new NotSupportedException();
            set { if (!CanSeek) { throw new NotSupportedException(); } base.Position = value; }
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
        {
            if (++reads == FailAt) { throw Failure; }
            var count = await base.ReadAsync(buffer[..Math.Min(buffer.Length, readSize)], token); ReadBytes += count; return count;
        }
    }
    private sealed class ReadGate(Stream inner, int readSize, long holdAfterBytes) : ObservedInput(inner, false, readSize)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
        {
            if (ReadBytes >= holdAfterBytes && Entered.TrySetResult())
            {
                await Release.Task;
                return await base.ReadAsync(buffer, CancellationToken.None);
            }
            return await base.ReadAsync(buffer, token);
        }
    }
}

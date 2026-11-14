using System.Diagnostics.CodeAnalysis;

namespace Lokad.OdsOox.Tests;

public sealed class ConversionArgumentTests
{
    public static IEnumerable<object[]> NullArguments => BothFamilies(0, 1, 2, 3, 4);
    public static IEnumerable<object[]> Capabilities => BothFamilies("read", "write", "identity");
    public static IEnumerable<object[]> Positions => BothFamilies("cancellation", "nonseekable", "input", "output", "length");
    public static IEnumerable<object[]> GetterFailures => BothFamilies("input.CanRead", "output.CanWrite", "input.CanSeek",
        "input.Position", "output.CanSeek", "output.Position", "output.Length");

    [Theory]
    [MemberData(nameof(NullArguments))]
    public async Task NullArgumentsAreCheckedInOrderBeforeCapabilitiesAndCancellation(bool document, int firstNull)
    {
        using var input = new ProbeStream();
        using var output = new ProbeStream();
        using var budget = new ProbeBudget();
        using var sink = new ProbeSink();
        object options = document ? new TextDocumentConversionOptions(UnsupportedContentHandling.Strict)
            : new SpreadsheetConversionOptions(UnsupportedContentHandling.Strict);
        object?[] arguments = [input, output, options, budget, sink, new CancellationToken(true)];
        for (var index = firstNull; index < 5; index++) { arguments[index] = null; }
        var converter = document ? typeof(TextDocumentConverter) : typeof(SpreadsheetConverter);
        var method = converter.GetMethod("ConvertAsync") ?? throw new InvalidOperationException("Missing conversion API.");
        var error = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await Assert.IsAssignableFrom<Task>(method.Invoke(null, arguments)));
        string[] names = ["input", "output", "options", "memoryBudget", "diagnostics"];
        Assert.Equal(names[firstNull], error.ParamName);
        Assert.Empty(input.Accesses);
        Assert.Empty(output.Accesses);
        AssertNoWork(input, output, budget, sink);
    }

    [Theory]
    [MemberData(nameof(Capabilities))]
    public async Task CapabilitiesAndIdentityAreCheckedBeforeCancellation(bool document, string condition)
    {
        using var input = new ProbeStream { Readable = condition != "read", Writable = condition != "write" };
        using var output = new ProbeStream { Writable = false };
        using var budget = new ProbeBudget();
        using var sink = new ProbeSink();
        var destination = condition == "read" ? output : input;
        var error = await Assert.ThrowsAsync<ArgumentException>(() => Convert(document, input, destination, budget, sink, new(true)));
        Assert.Equal(condition == "read" ? "input" : "output", error.ParamName);
        Assert.Equal(condition == "read" ? ["CanRead"] : new[] { "CanRead", "CanWrite" }, input.Accesses);
        Assert.Empty(output.Accesses);
        AssertNoWork(input, output, budget, sink);
    }

    [Theory]
    [MemberData(nameof(Positions))]
    public async Task CancellationSeekabilityAndPositionsRejectBeforeScopeCreation(bool document, string condition)
    {
        using var input = new ProbeStream();
        using var output = new ProbeStream { Offset = 1, Size = 1 };
        using var budget = new ProbeBudget();
        using var sink = new ProbeSink();
        if (condition is "cancellation" or "nonseekable")
        {
            input.Seekable = false;
            input.ThrowOn = condition == "cancellation" ? "CanSeek" : "Position";
            if (condition == "cancellation")
            {
                var token = new CancellationToken(true);
                var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Convert(document, input, output, budget, sink, token));
                Assert.Equal(token, error.CancellationToken);
            }
            else
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, input, output, budget, sink, CancellationToken.None));
                Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
                Assert.Equal(ConversionDiagnosticCode.UnsupportedInput, error.Diagnostic.Code);
                Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
                Assert.Equal(ConversionDiagnosticSeverity.Error, error.Diagnostic.Severity);
                Assert.Equal("", error.Diagnostic.Part);
                Assert.Null(error.Diagnostic.Sheet);
                Assert.Null(error.Diagnostic.Cell);
                sink.Diagnostics.Clear();
            }
            Assert.Equal(condition == "cancellation" ? ["CanRead"] : new[] { "CanRead", "CanSeek" }, input.Accesses);
            Assert.Equal(["CanWrite"], output.Accesses);
        }
        else
        {
            input.Offset = condition == "input" ? 1 : 0;
            output.Offset = condition == "length" ? 0 : 1;
            if (condition == "output") { output.ThrowOn = "Length"; }
            var error = await Assert.ThrowsAsync<ArgumentException>(() => Convert(document, input, output, budget, sink, CancellationToken.None));
            Assert.Equal(condition == "input" ? "input" : "output", error.ParamName);
        }
        AssertNoWork(input, output, budget, sink);
    }

    [Theory]
    [MemberData(nameof(GetterFailures))]
    public async Task StreamPropertyFailuresPropagateWithoutDiagnosticsOrWork(bool document, string property)
    {
        using var input = new ProbeStream();
        using var output = new ProbeStream();
        using var budget = new ProbeBudget();
        using var sink = new ProbeSink();
        var stream = property.StartsWith("input.", StringComparison.Ordinal) ? input : output;
        stream.ThrowOn = property[(property.IndexOf('.') + 1)..];
        var error = await Assert.ThrowsAsync<IOException>(() => Convert(document, input, output, budget, sink, CancellationToken.None));
        Assert.Same(stream.GetterFailure, error);
        AssertNoWork(input, output, budget, sink);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ValidPositionsReachScopeCreationWithoutReadingOrQueryingForwardOutputPositions(bool document, bool forwardOutput)
    {
        using var input = new ProbeStream();
        using var output = new ProbeStream { Seekable = !forwardOutput, ThrowOn = forwardOutput ? "Position" : "" };
        using var budget = new ProbeBudget();
        using var sink = new ProbeSink();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Convert(document, input, output, budget, sink, CancellationToken.None));
        Assert.Same(budget.ScopeFailure, error);
        Assert.Equal(forwardOutput ? ["CanWrite", "CanSeek"] : new[] { "CanWrite", "CanSeek", "Position", "Length" }, output.Accesses);
        AssertNoWork(input, output, budget, sink, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARejectingDiagnosticSinkKeepsItsOriginalException(bool document)
    {
        using var input = new ProbeStream { Seekable = false };
        using var output = new ProbeStream();
        using var budget = new ProbeBudget();
        using var sink = new ProbeSink { Failure = new InvalidOperationException("sink failure") };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Convert(document, input, output, budget, sink, CancellationToken.None));
        Assert.Same(sink.Failure, error);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedInput, Assert.Single(sink.Diagnostics).Code);
        sink.Diagnostics.Clear();
        AssertNoWork(input, output, budget, sink);
    }

    private static Task Convert(bool document, Stream input, Stream output, IMemoryBudget budget, IConversionDiagnosticSink sink, CancellationToken token)
        => document ? TextDocumentConversionTests.Convert(input, output, budget, sink, token)
            : SpreadsheetConversionTests.Convert(input, output, budget, sink, token);

    private static IEnumerable<object[]> BothFamilies(params object[] cases)
    {
        foreach (var document in new[] { false, true })
        {
            foreach (var condition in cases) { yield return [document, condition]; }
        }
    }

    private static void AssertNoWork(ProbeStream input, ProbeStream output, ProbeBudget budget, ProbeSink sink)
        => AssertNoWork(input, output, budget, sink, 0);

    private static void AssertNoWork(ProbeStream input, ProbeStream output, ProbeBudget budget, ProbeSink sink, int scopes)
    {
        Assert.Equal(0, input.IoCalls + output.IoCalls);
        Assert.Equal(scopes, budget.ScopeCreations);
        Assert.Equal(0, budget.Reservations);
        Assert.Empty(sink.Diagnostics);
        Assert.False(input.Disposed || output.Disposed || budget.Disposed || sink.Disposed);
    }

    private sealed class ProbeStream : Stream
    {
        public bool Readable { get; set; } = true;
        public bool Writable { get; set; } = true;
        public bool Seekable { get; set; } = true;
        public long Offset { get; set; }
        public long Size { get; set; }
        public string ThrowOn { get; set; } = "";
        public IOException GetterFailure { get; } = new("stream property failure");
        public List<string> Accesses { get; } = [];
        public int IoCalls { get; private set; }
        public bool Disposed { get; private set; }
        public override bool CanRead => Get(nameof(CanRead), Readable);
        public override bool CanWrite => Get(nameof(CanWrite), Writable);
        public override bool CanSeek => Get(nameof(CanSeek), Seekable);
        public override long Length => Get(nameof(Length), Size);
        public override long Position { get => Get(nameof(Position), Offset); set => throw UnexpectedIo(); }
        public override void Flush() => throw UnexpectedIo();
        public override Task FlushAsync(CancellationToken token) => throw UnexpectedIo();
        public override long Seek(long offset, SeekOrigin origin) => throw UnexpectedIo();
        public override void SetLength(long value) => throw UnexpectedIo();
        public override int Read(byte[] buffer, int offset, int count) => throw UnexpectedIo();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token) => throw UnexpectedIo();
        public override void Write(byte[] buffer, int offset, int count) => throw UnexpectedIo();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token) => throw UnexpectedIo();
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }

        private T Get<T>(string property, T value)
        {
            Accesses.Add(property);
            if (ThrowOn == property) { throw GetterFailure; }
            return value;
        }

        private InvalidOperationException UnexpectedIo() { IoCalls++; return new("Unexpected stream I/O before argument rejection."); }
    }

    private sealed class ProbeBudget : IMemoryBudget, IDisposable
    {
        public InvalidOperationException ScopeFailure { get; } = new("Conversion scope reached.");
        public int ScopeCreations { get; private set; }
        public int Reservations { get; private set; }
        public bool Disposed { get; private set; }
        public IMemoryScope CreateScope() { ScopeCreations++; throw ScopeFailure; }
        public bool TryReserve(long bytes, [NotNullWhen(true)] out IMemoryReservation? reservation)
        { Reservations++; throw new InvalidOperationException("Unexpected reservation before argument rejection."); }
        public void Dispose() => Disposed = true;
    }

    private sealed class ProbeSink : IConversionDiagnosticSink, IDisposable
    {
        public Exception? Failure { get; set; }
        public List<ConversionDiagnostic> Diagnostics { get; } = [];
        public bool Disposed { get; private set; }
        public void Report(ConversionDiagnostic diagnostic)
        {
            Diagnostics.Add(diagnostic);
            if (Failure is { } failure) { throw failure; }
        }
        public void Dispose() => Disposed = true;
    }
}

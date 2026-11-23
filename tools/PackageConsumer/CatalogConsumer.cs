using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Lokad.OdsOox.Examples;

namespace Lokad.OdsOox.PackageVerification;

internal static class CatalogConsumer
{
    public static async Task RunAsync(string outputDirectory)
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "fixtures.json");
        var fixtures = FixtureCatalog.Read(catalogPath);
        if (Directory.Exists(outputDirectory)) { throw new IOException("Use a fresh consumer output directory."); }
        Directory.CreateDirectory(outputDirectory);
        var exercised = new List<ExercisedFixture>();
        using var memory = new ExampleMemoryScope();
        foreach (var fixture in fixtures)
        {
            var inputPath = Path.Combine(AppContext.BaseDirectory, "fixtures", fixture.InputName);
            var outputPath = Path.Combine(outputDirectory, fixture.OutputName);
            await using (var input = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous))
            await using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            {
                if (fixture.ExpectedLoss is { } loss)
                {
                    await VerifyStrictRefusalAsync(fixture.Family, input, memory, loss);
                    input.Position = 0;
                }
                await ConvertFixtureAsync(fixture, input, output, memory, NonSeekableInputHandling.Reject);
                if (!input.CanRead || !output.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed)
                { throw new InvalidOperationException("The installed converter did not honor borrowed ownership or root reuse."); }
            }
            await using var bufferedFile = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
            using var forward = new ForwardInput(bufferedFile);
            using var bufferedOutput = new MemoryStream();
            await ConvertFixtureAsync(fixture, forward, bufferedOutput, memory, NonSeekableInputHandling.Buffer);
            if (!forward.CanRead || !bufferedFile.CanRead || !bufferedOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed)
            { throw new InvalidOperationException("Buffered conversion did not honor borrowed ownership or root reuse."); }
            var bufferedHash = Convert.ToHexString(SHA256.HashData(bufferedOutput.GetBuffer().AsSpan(0, checked((int)bufferedOutput.Length))));
            var outputHash = FixtureCatalog.Hash(outputPath); var outputBytes = new FileInfo(outputPath).Length;
            if (bufferedHash != outputHash || bufferedOutput.Length != outputBytes)
            { throw new InvalidDataException("Buffered input changed the converted package bytes."); }
            exercised.Add(new(fixture.Name, fixture.Family, FixtureCatalog.Hash(inputPath), outputHash, outputBytes, true,
                bufferedHash, bufferedOutput.Length, true) { VerifiedLoss = fixture.ExpectedLoss });
            Console.WriteLine($"{fixture.InputName} -> {fixture.OutputName}");
        }
        var library = typeof(SpreadsheetConverter).Assembly;
        var framework = typeof(CatalogConsumer).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName
            ?? throw new InvalidOperationException("The consumer framework is missing.");
        var version = library.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? throw new InvalidOperationException("The installed library version is missing.");
        FixtureCatalog.WriteJson(Path.Combine(outputDirectory, "receipt.json"), new ConsumerRun(FixtureCatalog.Hash(catalogPath), framework,
            library.Location, FixtureCatalog.Hash(library.Location), version, exercised.ToArray()));
    }

    public static Task ConvertAsync(string family, Stream input, Stream output, IMemoryBudget memory, NonSeekableInputHandling nonSeekableInput)
        => ConvertAsync(family, input, output, memory, nonSeekableInput, UnsupportedContentHandling.Strict, new RejectDiagnostics());

    private static Task ConvertAsync(string family, Stream input, Stream output, IMemoryBudget memory, NonSeekableInputHandling nonSeekableInput,
        UnsupportedContentHandling handling, IConversionDiagnosticSink sink)
        => family switch
        {
            "ods" => SpreadsheetConverter.ConvertAsync(input, output, new(handling, nonSeekableInput), memory, sink, CancellationToken.None),
            "odt" => TextDocumentConverter.ConvertAsync(input, output, new(handling, nonSeekableInput), memory, sink, CancellationToken.None),
            _ => throw new ArgumentException("Unknown conversion family.", nameof(family))
        };

    private static async Task ConvertFixtureAsync(PackageFixture fixture, Stream input, Stream output, IMemoryBudget memory,
        NonSeekableInputHandling nonSeekableInput)
    {
        if (fixture.ExpectedLoss is not { } loss)
        {
            await ConvertAsync(fixture.Family, input, output, memory, nonSeekableInput);
            return;
        }
        var sink = new ExpectedLossSink(loss, ConversionDiagnosticSeverity.Warning);
        await ConvertAsync(fixture.Family, input, output, memory, nonSeekableInput, UnsupportedContentHandling.AllowLossy, sink);
        sink.VerifyReported();
    }

    private static async Task VerifyStrictRefusalAsync(string family, Stream input, ExampleMemoryScope memory, ExpectedFixtureLoss loss)
    {
        using var output = new MemoryStream();
        var sink = new ExpectedLossSink(loss, ConversionDiagnosticSeverity.Error);
        try
        {
            await ConvertAsync(family, input, output, memory, NonSeekableInputHandling.Reject, UnsupportedContentHandling.Strict, sink);
            throw new InvalidDataException("Strict conversion accepted an expected loss.");
        }
        catch (ConversionException error) when (error.Failure == ConversionFailure.UnsupportedContent && error.Diagnostic == sink.Expected)
        { sink.VerifyReported(); }
        if (!input.CanRead || !output.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed)
        { throw new InvalidOperationException("Strict refusal did not honor borrowed ownership or cleanup."); }
    }

    private sealed class ExpectedLossSink(ExpectedFixtureLoss loss, ConversionDiagnosticSeverity severity) : IConversionDiagnosticSink
    {
        public ConversionDiagnostic Expected { get; } = new(ConversionDiagnosticCode.UnsupportedContent, severity, loss.Message, loss.Part, null, null);
        private bool reported;

        public void Report(ConversionDiagnostic diagnostic)
        {
            if (diagnostic != Expected || reported) { throw new InvalidDataException("Unexpected fixture diagnostic: " + diagnostic.Message); }
            reported = true;
        }

        public void VerifyReported()
        {
            if (!reported) { throw new InvalidDataException("The expected fixture diagnostic is missing."); }
        }
    }

    private sealed class ForwardInput(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token) => inner.ReadAsync(buffer, token);
        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("Synchronous input read.");
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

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
                await ConvertAsync(fixture.Family, input, output, memory, NonSeekableInputHandling.Reject);
                if (!input.CanRead || !output.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed)
                { throw new InvalidOperationException("The installed converter did not honor borrowed ownership or root reuse."); }
            }
            await using var bufferedFile = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
            using var forward = new ForwardInput(bufferedFile);
            using var bufferedOutput = new MemoryStream();
            await ConvertAsync(fixture.Family, forward, bufferedOutput, memory, NonSeekableInputHandling.Buffer);
            if (!forward.CanRead || !bufferedFile.CanRead || !bufferedOutput.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed)
            { throw new InvalidOperationException("Buffered conversion did not honor borrowed ownership or root reuse."); }
            var bufferedHash = Convert.ToHexString(SHA256.HashData(bufferedOutput.GetBuffer().AsSpan(0, checked((int)bufferedOutput.Length))));
            var outputHash = FixtureCatalog.Hash(outputPath); var outputBytes = new FileInfo(outputPath).Length;
            if (bufferedHash != outputHash || bufferedOutput.Length != outputBytes)
            { throw new InvalidDataException("Buffered input changed the converted package bytes."); }
            exercised.Add(new(fixture.Name, fixture.Family, FixtureCatalog.Hash(inputPath), outputHash, outputBytes, true,
                bufferedHash, bufferedOutput.Length, true));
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
        => family switch
        {
            "ods" => SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict, nonSeekableInput), memory, new RejectDiagnostics(), CancellationToken.None),
            "odt" => TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict, nonSeekableInput), memory, new RejectDiagnostics(), CancellationToken.None),
            _ => throw new ArgumentException("Unknown conversion family.", nameof(family))
        };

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

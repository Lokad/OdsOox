using Lokad.OdsOox.Examples;

namespace Lokad.OdsOox.Benchmarks;

internal sealed record ConversionResult(long OutputBytes, long AdmittedPeakBytes);

internal static class ConversionRunner
{
    public const long CapBytes = 64 * 1024 * 1024;
    public static readonly string[] AdmissionModes = ["Unbounded", "Cap64MiB"];
    private sealed class Diagnostics : IConversionDiagnosticSink
    {
        public static Diagnostics Instance { get; } = new();
        public void Report(ConversionDiagnostic diagnostic) => throw new InvalidDataException(diagnostic.Message);
    }

    public static async Task<ConversionResult> ConvertAsync(string root, Workload workload, string mode, string outputPath)
    {
        using var memory = mode switch
        {
            "Unbounded" => new ExampleMemoryScope(),
            "Cap64MiB" => new ExampleMemoryScope(CapBytes),
            _ => throw new ArgumentException("Unknown admission mode.", nameof(mode))
        };
        await using var input = new FileStream(Path.Combine(root, workload.Source), FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (Path.GetExtension(workload.Source) == ".ods")
        {
            await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), memory, Diagnostics.Instance, CancellationToken.None);
        }
        else
        {
            await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), memory, Diagnostics.Instance, CancellationToken.None);
        }
        if (memory.LiveBytes != 0 || memory.IsDisposed || !input.CanRead || !output.CanWrite)
        { throw new InvalidDataException("Conversion ownership/completion changed."); }
        return new(output.Length, memory.PeakBytes);
    }
}

using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Lokad.OdsOox.Examples;

namespace Lokad.OdsOox.FixtureTool;

// Development observations keep conversion, schema and original-content outcomes separate.
public sealed record ProducerObservation(string Source, string Policy, string InputSha256, string Output,
    bool ConversionSucceeded, string? Failure, ConversionDiagnostic[] Diagnostics, long OutputBytes,
    long EstimatedPeakBytes, bool BorrowedStreamsLeftOpen, bool MemoryRefunded, string? OutputSha256,
    IReadOnlyList<string>? TargetValidationErrors, IReadOnlyList<string>? ContentDifferences)
{
    public bool Qualified => ConversionSucceeded && TargetValidationErrors?.Count == 0 && ContentDifferences?.Count == 0;
}

public static class ProducerCorpus
{
    public static string RuntimeVersion => typeof(SpreadsheetConverter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? throw new InvalidOperationException("The runtime assembly has no build identity.");

    public static async Task<IReadOnlyList<ProducerObservation>> StudyAsync(string manifestPath, string outputDirectory)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
        var cases = manifest.RootElement.GetProperty("cases");
        if (cases.ValueKind != JsonValueKind.Array || cases.GetArrayLength() == 0) { throw new InvalidDataException("A producer study requires input cases."); }
        if (Directory.Exists(outputDirectory)) { throw new IOException("Use a new producer-study directory."); }
        Directory.CreateDirectory(outputDirectory);
        var directory = Path.GetDirectoryName(Path.GetFullPath(manifestPath)) ?? throw new InvalidDataException("A corpus directory is required.");
        var observations = new List<ProducerObservation>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in cases.EnumerateArray())
        {
            var name = entry.GetProperty("source").GetString() ?? throw new InvalidDataException("A producer input name is required.");
            if (name != Path.GetFileName(name) || Path.GetExtension(name) is not (".ods" or ".odt")) { throw new InvalidDataException("A producer input must be an ODS/ODT file in the corpus directory."); }
            if (!names.Add(name)) { throw new InvalidDataException("A producer input is duplicated: " + name); }
            var source = Path.Combine(directory, name);
            var expectedHash = entry.GetProperty("sha256").GetString();
            if (!string.Equals(Sha(source), expectedHash, StringComparison.OrdinalIgnoreCase)) { throw new InvalidDataException("The original producer package hash differs: " + name); }
            var intent = entry.GetProperty("intent").GetString() ?? throw new InvalidDataException("A source intent is required.");
            foreach (var handling in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                var extension = Path.GetExtension(name) == ".ods" ? ".xlsx" : ".docx";
                var target = Path.Combine(outputDirectory, Path.GetFileNameWithoutExtension(name) + "." + handling + extension);
                observations.Add(await ObserveAsync(source, Path.Combine(directory, "expectations.json"), intent, target, handling));
            }
        }
        return observations;
    }

    public static async Task<ProducerObservation> ObserveAsync(string source, string expectations, string intent, string target, UnsupportedContentHandling handling)
    {
        var inputHash = Sha(source);
        var sink = new Diagnostics();
        var succeeded = false;
        string? failure = null;
        bool leftOpen;
        bool refunded;
        long length;
        long peak;
        await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous))
        await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, FileOptions.Asynchronous))
        using (var budget = new ExampleMemoryScope())
        {
            try
            {
                if (Path.GetExtension(source) == ".ods")
                {
                    await SpreadsheetConverter.ConvertAsync(input, output, new(handling), budget, sink, CancellationToken.None);
                }
                else if (Path.GetExtension(source) == ".odt")
                {
                    await TextDocumentConverter.ConvertAsync(input, output, new(handling), budget, sink, CancellationToken.None);
                }
                else { throw new ArgumentException("Expected an ODS or ODT source.", nameof(source)); }
                succeeded = true;
            }
            catch (ConversionException error) { failure = error.Failure.ToString(); }
            leftOpen = input.CanRead && output.CanWrite;
            refunded = budget.LiveBytes == 0;
            peak = budget.PeakBytes;
            length = output.Length;
        }
        if (!leftOpen || !refunded) { throw new InvalidOperationException("The producer conversion violated borrowed ownership."); }
        if (inputHash != Sha(source)) { throw new InvalidOperationException("The original producer package changed during conversion."); }
        return new(Path.GetFileName(source), handling.ToString(), inputHash, Path.GetFileName(target), succeeded, failure,
            sink.Values.ToArray(), length, peak, leftOpen, refunded, succeeded ? Sha(target) : null,
            succeeded ? TargetValidation.Validate(target) : null,
            succeeded ? ContentExpectations.Check(target, expectations, intent) : null);
    }

    private static string Sha(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private sealed class Diagnostics : IConversionDiagnosticSink
    {
        public List<ConversionDiagnostic> Values { get; } = [];
        public void Report(ConversionDiagnostic diagnostic) => Values.Add(diagnostic);
    }
}

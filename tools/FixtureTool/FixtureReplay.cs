using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lokad.OdsOox.FixtureTool;

internal static class FixtureReplay
{
    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static async Task<int> RunAsync(string manifest, string outputDirectory, TextWriter output, TextWriter errors,
        JsonSerializerOptions json)
    {
        IReadOnlyList<Job> jobs;
        try
        {
            outputDirectory = Path.GetFullPath(outputDirectory);
            jobs = ReadJobs(manifest, outputDirectory);
            Directory.CreateDirectory(outputDirectory);
        }
        catch (Exception error) when (error is JsonException or IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            await errors.WriteLineAsync(error.Message);
            return 2;
        }

        var observations = new List<Observation>(jobs.Count);
        var matched = true;
        foreach (var job in jobs)
        {
            await using var source = FixtureConversion.OpenSource(job.Input);
            var sourceHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(source));
            source.Position = 0;
            var diagnostics = new Diagnostics();
            var conversion = await FixtureConversion.RunAsync(source, job.Target, job.Family, job.Policy, diagnostics);
            var validation = conversion.Failure is null ? TargetValidation.Validate(job.Target) : null;
            var observed = new Observation(job.Source, Path.GetFileName(job.Target),
                job.Policy == UnsupportedContentHandling.Strict ? "strict" : "lossy", sourceHash,
                conversion.Failure is null ? Sha256(job.Target) : null, conversion.ExitCode, conversion.Failure?.ToString(),
                job.ExpectedFailure?.ToString(), diagnostics.Values, validation is null ? null : validation.Count == 0 ? 0 : 1,
                validation, conversion.OutputBytes, conversion.EstimatedPeakBytes);
            observations.Add(observed);
            matched &= conversion.Failure == job.ExpectedFailure && (validation is null || validation.Count == 0);
        }

        await output.WriteLineAsync(JsonSerializer.Serialize(new
        {
            ProducerCorpus.RuntimeVersion, Framework = AppContext.TargetFrameworkName, FixtureConversion.MemoryMode, Cases = observations
        }, json));
        return matched ? 0 : 1;
    }

    private static IReadOnlyList<Job> ReadJobs(string manifest, string outputDirectory)
    {
        if (Path.Exists(outputDirectory)) { throw new IOException("Use a new replay output directory."); }
        var manifestDirectory = Path.GetDirectoryName(Path.GetFullPath(manifest))
            ?? throw new IOException("The replay manifest must be a file.");
        using var stream = File.OpenRead(manifest);
        var cases = JsonSerializer.Deserialize<Case?[]>(stream, ManifestJson);
        if (cases is null || cases.Length == 0) { throw new JsonException("The replay manifest must contain at least one case."); }

        var outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var jobs = new List<Job>(cases.Length);
        foreach (var entry in cases)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Source) || string.IsNullOrWhiteSpace(entry.Output))
            { throw new JsonException("Each replay case requires a source and an output file name."); }
            var input = Path.GetFullPath(entry.Source, manifestDirectory);
            var (family, extension) = Path.GetExtension(input) switch
            {
                ".ods" => (FixtureFamily.Spreadsheet, ".xlsx"),
                ".odt" => (FixtureFamily.TextDocument, ".docx"),
                _ => throw new JsonException("A replay source must have an .ods or .odt extension."),
            };
            if (!File.Exists(input)) { throw new IOException($"The replay source does not exist: {entry.Source}"); }
            if (!entry.Output.EndsWith(extension, StringComparison.Ordinal) || !IsPortableFileName(entry.Output))
            { throw new JsonException($"A replay output must be a file name ending in {extension}: {entry.Output}"); }
            if (!outputs.Add(entry.Output)) { throw new JsonException($"Duplicate replay output: {entry.Output}"); }
            var policy = entry.Policy switch
            {
                "strict" => UnsupportedContentHandling.Strict,
                "lossy" => UnsupportedContentHandling.AllowLossy,
                _ => throw new JsonException($"Invalid replay policy: {entry.Policy}"),
            };
            ConversionFailure? expectedFailure = null;
            if (entry.ExpectedFailure is { } name)
            {
                if (!Enum.TryParse<ConversionFailure>(name, out var value) || Enum.GetName(value) != name)
                { throw new JsonException($"Invalid expected conversion failure: {name}"); }
                expectedFailure = value;
            }
            jobs.Add(new(entry.Source, input, Path.Combine(outputDirectory, entry.Output), family, policy, expectedFailure));
        }
        return jobs;
    }

    private static bool IsPortableFileName(string name)
    {
        if (name.Length > 255 || !char.IsAsciiLetterOrDigit(name[0])
            || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')))
        { return false; }
        // DOS device names can alias a device even with an otherwise valid extension.
        var firstComponent = name[..name.IndexOf('.')].ToUpperInvariant();
        return firstComponent is not ("CON" or "PRN" or "AUX" or "NUL")
            && !(firstComponent.Length == 4 && char.IsAsciiDigit(firstComponent[3])
                && firstComponent[..3] is "COM" or "LPT");
    }

    private static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private sealed record Case(string Source, string Output, string Policy, string? ExpectedFailure);
    private sealed record Job(string Source, string Input, string Target, FixtureFamily Family,
        UnsupportedContentHandling Policy, ConversionFailure? ExpectedFailure);
    private sealed record Observation(string Source, string Output, string Policy, string SourceSha256, string? TargetSha256, int ConversionExitCode,
        string? Failure, string? ExpectedFailure, IReadOnlyList<ConversionDiagnostic> Diagnostics, int? ValidationExitCode,
        IReadOnlyList<string>? ValidationErrors, long OutputBytes, long EstimatedPeakBytes);

    private sealed class Diagnostics : IConversionDiagnosticSink
    {
        public List<ConversionDiagnostic> Values { get; } = [];
        public void Report(ConversionDiagnostic diagnostic) => Values.Add(diagnostic);
    }
}

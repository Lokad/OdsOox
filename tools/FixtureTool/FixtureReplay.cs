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

    public static async Task<int> RunAsync(string manifest, string outputDirectory, string? evidenceRoot,
        TextWriter output, TextWriter errors, JsonSerializerOptions json)
    {
        IReadOnlyList<Job> jobs;
        IReadOnlyList<(Job Strict, Job Lossy)>? pairs = null;
        try
        {
            outputDirectory = Path.GetFullPath(outputDirectory);
            jobs = ReadJobs(manifest, outputDirectory);
            if (evidenceRoot is not null)
            {
                evidenceRoot = Path.GetFullPath(evidenceRoot);
                if (!Directory.Exists(evidenceRoot)) { throw new IOException("The evidence root must be an existing directory."); }
                pairs = PairJobs(jobs, evidenceRoot);
            }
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
            string? targetHash = null;
            IReadOnlyList<string>? validation = null;
            if (conversion.Failure is null)
            {
                using var target = File.OpenRead(job.Target);
                targetHash = Convert.ToHexStringLower(SHA256.HashData(target));
                var previous = observations.Count > 0 ? observations[^1] : null;
                // Adjacent policies often emit the same package. Validate its exact bytes once.
                validation = previous is { ValidationErrors: { } checkedErrors }
                    && previous.Source == job.Source && previous.SourceSha256 == sourceHash
                    && previous.OutputBytes == conversion.OutputBytes && previous.TargetSha256 == targetHash
                    ? checkedErrors : TargetValidation.Validate(job.Target);
            }
            var observed = new Observation(job.Source, Path.GetFileName(job.Target),
                job.Policy == UnsupportedContentHandling.Strict ? "strict" : "lossy", sourceHash,
                targetHash, conversion.ExitCode, conversion.Failure?.ToString(),
                job.ExpectedFailure?.ToString(), diagnostics.Values, validation is null ? null : validation.Count == 0 ? 0 : 1,
                validation, conversion.OutputBytes, conversion.EstimatedPeakBytes);
            observations.Add(observed);
            matched &= conversion.Failure == job.ExpectedFailure && (validation is null || validation.Count == 0);
        }

        await output.WriteLineAsync(JsonSerializer.Serialize(new
        {
            ProducerCorpus.RuntimeVersion, Framework = AppContext.TargetFrameworkName, FixtureConversion.MemoryMode, Cases = observations
        }, json));
        if (matched && evidenceRoot is not null && pairs is not null)
        {
            matched = await WriteProposalAsync(evidenceRoot, outputDirectory, pairs, observations, errors, json);
        }
        return matched ? 0 : 1;
    }

    private static IReadOnlyList<(Job Strict, Job Lossy)> PairJobs(IReadOnlyList<Job> jobs, string evidenceRoot)
    {
        var outputs = jobs.ToDictionary(job => Path.GetFileName(job.Target), StringComparer.Ordinal);
        var pairs = new List<(Job Strict, Job Lossy)>(jobs.Count / 2);
        foreach (var strict in jobs.Where(job => job.Policy == UnsupportedContentHandling.Strict))
        {
            var name = Path.GetFileNameWithoutExtension(strict.Target);
            var lossyName = name + "-lossy" + Path.GetExtension(strict.Target);
            if (!outputs.TryGetValue(lossyName, out var lossy) || lossy.Policy != UnsupportedContentHandling.AllowLossy
                || lossy.ExpectedFailure is not null || !string.Equals(strict.Input, lossy.Input, StringComparison.Ordinal))
            { throw new JsonException($"Replay proposal requires a matching lossy case without an expected failure for {name}."); }
            _ = EvidencePath(evidenceRoot, strict.Input);
            _ = EvidencePath(evidenceRoot, strict.Target);
            _ = EvidencePath(evidenceRoot, lossy.Target);
            pairs.Add((strict, lossy));
        }
        if (pairs.Count * 2 != jobs.Count) { throw new JsonException("Replay proposals require only matched strict and lossy cases."); }
        return pairs;
    }

    private static string EvidencePath(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative == ".."
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        { throw new JsonException($"Replay proposal files must be beneath the evidence root: {path}"); }
        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    private static async Task<bool> WriteProposalAsync(string root, string directory,
        IReadOnlyList<(Job Strict, Job Lossy)> pairs, List<Observation> observations, TextWriter errors, JsonSerializerOptions json)
    {
        var byOutput = observations.ToDictionary(observation => observation.Output, StringComparer.Ordinal);
        var workbooks = new SortedDictionary<string, object>(StringComparer.Ordinal);
        var documents = new SortedDictionary<string, object>(StringComparer.Ordinal);
        var refusals = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var (strictJob, lossyJob) in pairs)
        {
            var strict = byOutput[Path.GetFileName(strictJob.Target)];
            var lossy = byOutput[Path.GetFileName(lossyJob.Target)];
            if (strict.SourceSha256 != lossy.SourceSha256 || strict.Failure is null && strict.TargetSha256 != lossy.TargetSha256)
            {
                await errors.WriteLineAsync($"Replay policies used different source bytes or produced different successful targets for {strict.Output}.");
                return false;
            }
            var entries = strictJob.Family == FixtureFamily.Spreadsheet ? workbooks : documents;
            entries.Add(Path.GetFileNameWithoutExtension(strict.Output), new
            {
                source = EvidencePath(root, strictJob.Input),
                target = EvidencePath(root, lossyJob.Target),
                sourceSha256 = lossy.SourceSha256,
                targetSha256 = lossy.TargetSha256,
                strictResult = strict.Failure ?? "Success",
                strictDiagnostics = strict.Diagnostics,
                diagnostics = lossy.Diagnostics,
            });
            if (strict.Failure is not null)
            {
                refusals.Add(strict.Output, new
                {
                    outputBytes = strict.OutputBytes,
                    files = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        [EvidencePath(root, strictJob.Target)] = Sha256(strictJob.Target),
                    },
                });
            }
        }
        var proposalJson = new JsonSerializerOptions(json) { NewLine = "\n" };
        if (refusals.Count != 0)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "strict-output-sizes-proposal.json"),
                JsonSerializer.Serialize(refusals, proposalJson) + "\n");
        }
        await File.WriteAllTextAsync(Path.Combine(directory, "proposed-replay-entry.json"),
            JsonSerializer.Serialize(new { workbooks, documents }, proposalJson) + "\n");
        return true;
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

using System.Diagnostics;
using System.Text.Json;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Benchmarks;

internal static class NativeMeasurements
{
    public static void Plan(string directory, string verification, string reference, string output)
    {
        if (File.Exists(output)) { throw new IOException("Use a fresh timing-plan report."); }
        var manifest = Workloads.Load(directory); var native = Qualification.Load(directory, verification);
        using var document = JsonDocument.Parse(File.ReadAllBytes(reference)); var root = document.RootElement;
        if (root.GetProperty("inputManifestSha256").GetString() != native.ManifestSha256)
        { throw new InvalidDataException("Reference inputs differ from the current native inputs."); }
        var referenceRoot = Path.GetDirectoryName(reference) ?? throw new InvalidDataException();
        var oldNativePath = Path.Combine(referenceRoot, "native-verification.json");
        if (Workloads.Hash(oldNativePath) != root.GetProperty("nativeVerificationSha256").GetString())
        { throw new InvalidDataException("Reference qualification's native identity changed."); }
        var oldNative = JsonSerializer.Deserialize<VerificationReceipt>(File.ReadAllBytes(oldNativePath)) ?? throw new InvalidDataException();
        if (oldNative.ExpectationsSha256 != native.ExpectationsSha256) { throw new InvalidDataException("Document oracle changed."); }
        var selection = new List<string>(); var findings = new List<object>();
        foreach (var item in manifest.Cases)
        {
            var runs = root.GetProperty("runs").EnumerateArray().Where(r => r.GetProperty("scenario").GetString() == item.Name).ToArray();
            if (runs.Length < 2 || runs.Select(r => r.GetProperty("repeat").GetInt32()).Distinct().Count() != runs.Length)
            { throw new InvalidDataException("Reference repeat evidence is incomplete or duplicated."); }
            var eligible = true;
            foreach (var run in runs)
            {
                var target = Path.GetFullPath(Path.Combine(referenceRoot, run.GetProperty("target").GetString() ?? ""));
                if (!target.StartsWith(referenceRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || run.GetProperty("inputSha256").GetString() != item.Sha256 || run.GetProperty("outputSha256").GetString() != Workloads.Hash(target))
                { throw new InvalidDataException("Reference output/source identity changed."); }
                var differences = new List<string>();
                try { WorkloadVerification.CheckComparable(target, item); }
                catch (InvalidDataException error) { differences.Add(error.Message); }
                var schema = TargetValidation.Validate(target);
                var accepted = differences.Count == 0 && schema.Count == 0; eligible &= accepted;
                findings.Add(new { scenario = item.Name, repeat = run.GetProperty("repeat").GetInt32(), accepted, differences, schema });
            }
            if (eligible) { selection.Add(item.Name); }
        }
        if (selection.Count == 0) { throw new InvalidDataException("No reference outputs meet the declared benchmark intent."); }
        File.WriteAllText(output, JsonSerializer.Serialize(new
        {
            scenarios = selection, findings, native, referenceReceiptSha256 = Workloads.Hash(reference),
            classification = "eligible for declared content/SDK scope only; not universal, visual or package equivalence"
        }, Workloads.Json));
    }

    public static async Task OnceAsync(string input, string output, string admission, string report)
    {
        if (File.Exists(output) || File.Exists(report)) { throw new IOException("Use fresh measurement files."); }
        var extension = Path.GetExtension(input);
        if (extension is not (".ods" or ".odt") || Path.GetExtension(output) != (extension == ".ods" ? ".xlsx" : ".docx"))
        { throw new ArgumentException("Expected matching OpenDocument and OOXML file extensions."); }
        var workload = new Workload(Path.GetFileNameWithoutExtension(input), "", 0, 0, 0, Path.GetFileName(input), "");
        var before = GC.GetTotalAllocatedBytes(true); var started = Stopwatch.GetTimestamp();
        var result = await ConversionRunner.ConvertAsync(Path.GetDirectoryName(input) ?? throw new ArgumentException("Input has no directory."), workload, admission, output);
        var elapsed = Stopwatch.GetElapsedTime(started); var allocated = GC.GetTotalAllocatedBytes(true) - before;
        File.WriteAllText(report, JsonSerializer.Serialize(new
        {
            framework = Qualification.Framework, sdk = Qualification.BuildSdk, librarySha256 = Qualification.LibraryHash,
            admission, elapsedMilliseconds = elapsed.TotalMilliseconds, allocatedBytesAcrossProcess = allocated,
            result.AdmittedPeakBytes, result.OutputBytes,
            scope = "conversion interval only; parent separately measures CLI startup through process exit, including this small report"
        }, Workloads.Json));
    }

    public static async Task SeriesAsync(string directory, string verification, string selection, int repeats, string output)
    {
        if (repeats < 3) { throw new ArgumentOutOfRangeException(nameof(repeats), "At least three observations are required."); }
        if (Directory.Exists(output)) { throw new IOException("Use a fresh resident-series directory."); }
        var manifest = Workloads.Load(directory); var qualified = Qualification.Load(directory, verification);
        var names = JsonSerializer.Deserialize<string[]>(File.ReadAllBytes(selection)) ?? throw new InvalidDataException("Missing scenario selection.");
        if (names.Length == 0 || names.Distinct(StringComparer.Ordinal).Count() != names.Length || names.Any(n => !manifest.Cases.Any(c => c.Name == n)))
        { throw new InvalidDataException("Scenario selection is empty, unknown or duplicated."); }
        Directory.CreateDirectory(output); var observations = new List<object>(); var retention = new List<object>();
        foreach (var name in names)
        {
            var item = manifest.Cases.Single(c => c.Name == name);
            foreach (var admission in ConversionRunner.AdmissionModes)
            {
                for (var iteration = 0; iteration <= repeats; iteration++)
                {
                    var path = Path.Combine(output, name + "-" + admission + "-" + iteration + (Path.GetExtension(item.Source) == ".ods" ? ".xlsx" : ".docx"));
                    var before = GC.GetTotalAllocatedBytes(true); var started = Stopwatch.GetTimestamp();
                    var result = await ConversionRunner.ConvertAsync(directory, item, admission, path);
                    var elapsed = Stopwatch.GetElapsedTime(started); var allocated = GC.GetTotalAllocatedBytes(true) - before;
                    var hash = Workloads.Hash(path);
                    if (iteration == 0) { WorkloadVerification.Check(path, item); WorkloadVerification.CheckComparable(path, item); }
                    if (!qualified.Cases.Any(c => c.Name == name && c.Admission == admission && c.SourceSha256 == item.Sha256 && c.OutputSha256 == hash && c.OutputBytes == result.OutputBytes))
                    { throw new InvalidDataException("Resident-series output differs from qualified output."); }
                    observations.Add(new
                    {
                        scenario = name, admission, iteration, warmup = iteration == 0, target = Path.GetFileName(path), outputSha256 = hash,
                        elapsedMilliseconds = elapsed.TotalMilliseconds, allocatedBytesAcrossProcess = allocated,
                        result.AdmittedPeakBytes, result.OutputBytes
                    });
                }
            }
        }
        // Retention probes are a separate pass so forced full GCs cannot improve the timed
        // samples' GC state. Totals include the process/harness; no isolated heap is inferred.
        foreach (var name in names)
        {
            var item = manifest.Cases.Single(c => c.Name == name);
            foreach (var admission in ConversionRunner.AdmissionModes)
            {
                var path = Path.Combine(output, name + "-" + admission + "-retention" + (Path.GetExtension(item.Source) == ".ods" ? ".xlsx" : ".docx"));
                var before = GC.GetTotalMemory(true);
                var result = await ConversionRunner.ConvertAsync(directory, item, admission, path);
                var after = GC.GetTotalMemory(true); var hash = Workloads.Hash(path);
                if (!qualified.Cases.Any(c => c.Name == name && c.Admission == admission && c.OutputSha256 == hash && c.OutputBytes == result.OutputBytes))
                { throw new InvalidDataException("Retention-probe output differs from qualified output."); }
                retention.Add(new { scenario = name, admission, target = Path.GetFileName(path), outputSha256 = hash, result.OutputBytes,
                    retainedManagedBeforeBytes = before, retainedManagedAfterBytes = after, retainedManagedDeltaBytes = after - before });
            }
        }
        File.WriteAllText(Path.Combine(output, "series.json"), JsonSerializer.Serialize(new
        {
            classification = "exploratory resident-process observations; no stable speed comparison",
            qualified.Framework, qualified.BuildSdk, qualified.LibrarySha256, qualified.ToolSha256, qualified.ManifestSha256,
            repeats, warmupsPerScenarioAndAdmission = 1, observations, retentionProbes = retention,
            scope = "complete public conversion with file open/create, ZIP finalization/flush and awaited stream/scope disposal; startup, full GCs, hashing and intent checks excluded",
            memory = "process-wide managed allocation during timed conversion; simultaneous library admission estimate; separate untimed retention pass with whole-process managed heap after forced GC before/after conversion. These are different metrics, not isolated converter RAM.",
            io = "warm OS caches permitted; no forced disk-durability barrier"
        }, Workloads.Json));
    }
}

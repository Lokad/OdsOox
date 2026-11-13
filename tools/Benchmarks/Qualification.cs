using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Linq;
using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Benchmarks;

internal sealed record VerifiedWorkload(string Name, string Admission, string SourceSha256, string OutputSha256, long OutputBytes, long AdmittedPeakBytes);
internal sealed record VerificationReceipt(string Framework, string BuildSdk, string LibrarySha256, string ToolSha256, string ExpectationsSha256, string ManifestSha256,
    IReadOnlyList<VerifiedWorkload> Cases, IReadOnlyList<string> NegativeControls);

internal static class Qualification
{
    public static string Framework => RuntimeInformation.FrameworkDescription;
    public static string BuildSdk => typeof(Qualification).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "BuildSdkVersion").Value ?? "unknown";
    public static string LibraryHash => Workloads.Hash(typeof(SpreadsheetConverter).Assembly.Location);
    private static string ToolHash => Workloads.Hash(typeof(Qualification).Assembly.Location);
    private static string ExpectationsHash => Workloads.Hash(Path.Combine(Workloads.Fixtures, "document-expectations.json"));

    public static async Task VerifyAsync(string directory, string outputDirectory)
    {
        if (Directory.Exists(outputDirectory)) { throw new IOException("Use a fresh verification directory."); }
        var manifest = Workloads.Load(directory); Directory.CreateDirectory(outputDirectory);
        var results = new List<VerifiedWorkload>();
        foreach (var item in manifest.Cases)
        {
            string? firstHash = null;
            foreach (var mode in ConversionRunner.AdmissionModes)
            {
                var target = Target(outputDirectory, item, mode);
                var result = await ConversionRunner.ConvertAsync(directory, item, mode, target);
                WorkloadVerification.Check(target, item);
                WorkloadVerification.CheckComparable(target, item);
                var hash = Workloads.Hash(target);
                if (firstHash is null)
                {
                    var errors = TargetValidation.Validate(target);
                    if (errors.Count != 0) { throw new InvalidDataException(string.Join("; ", errors)); }
                    firstHash = hash;
                }
                else if (hash != firstHash) { throw new InvalidDataException("Admission modes changed conversion output."); }
                results.Add(new(item.Name, mode, item.Sha256, hash, result.OutputBytes, result.AdmittedPeakBytes));
                Console.WriteLine(item.Name + " " + mode + ": all content/schema checks passed; " + result.OutputBytes + " bytes.");
            }
        }
        var controls = new List<string>();
        foreach (var name in new[] { "typed-large", "rich-small", "paragraphs-large" })
        {
            var item = manifest.Cases.Single(c => c.Name == name); var source = Target(outputDirectory, item, "Unbounded");
            var changed = Path.Combine(outputDirectory, "changed-" + Path.GetFileName(source)); File.Copy(source, changed);
            using (var zip = ZipFile.Open(changed, ZipArchiveMode.Update))
            {
                var document = name == "paragraphs-large"; var part = document ? "word/document.xml" : "xl/worksheets/sheet1.xml";
                XDocument xml; using (var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open()) { xml = XDocument.Load(stream); }
                if (document)
                { XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"; xml.Descendants(w + "p").Last().Descendants(w + "t").First().Value = "changed"; }
                else
                {
                    XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                    if (name == "typed-large") { xml.Descendants(s + "c").Last().Descendants(s + "t").First().Value = "changed"; }
                    else { xml.Descendants(s + "c").First().SetAttributeValue("s", "0"); }
                }
                zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output);
            }
            var schemaErrors = TargetValidation.Validate(changed);
            if (schemaErrors.Count != 0) { throw new InvalidDataException("A negative control changed schema validity: " + string.Join("; ", schemaErrors)); }
            var detected = false;
            try { WorkloadVerification.Check(changed, item); }
            catch (InvalidDataException) { detected = true; }
            if (!detected) { throw new InvalidDataException("The semantic checker accepted changed benchmark content."); }
            controls.Add(name + ": schema-valid late value/paragraph or style-binding mutation rejected");
        }
        var receipt = new VerificationReceipt(Framework, BuildSdk, LibraryHash, ToolHash, ExpectationsHash, Workloads.Hash(Path.Combine(directory, "workloads.json")), results, controls);
        File.WriteAllText(Path.Combine(outputDirectory, "verified.json"), JsonSerializer.Serialize(receipt, Workloads.Json));
    }

    public static VerificationReceipt Load(string directory, string path)
    {
        var value = LoadProfile(directory, path);
        if (value.LibrarySha256 != LibraryHash || value.ToolSha256 != ToolHash)
        { throw new InvalidDataException("Benchmark verification does not match this library/tool binary."); }
        return value;
    }

    // BenchmarkDotNet rebuilds references under its own artifact paths. Validate the selected
    // job's fresh content/bytes in setup rather than claiming those binaries have parent hashes.
    public static VerificationReceipt LoadProfile(string directory, string path)
    {
        var value = JsonSerializer.Deserialize<VerificationReceipt>(File.ReadAllBytes(path)) ?? throw new InvalidDataException("No benchmark verification receipt.");
        if (value.Framework != Framework || value.ExpectationsSha256 != ExpectationsHash || value.ManifestSha256 != Workloads.Hash(Path.Combine(directory, "workloads.json"))
            || value.NegativeControls.Count != 3) { throw new InvalidDataException("Benchmark verification does not match this runtime, library or source manifest."); }
        return value;
    }

    public static void WriteJobIdentity(VerificationReceipt parent) => Console.WriteLine(JsonSerializer.Serialize(new
    {
        jobLibrarySha256 = LibraryHash, jobToolSha256 = ToolHash,
        parent.LibrarySha256, parent.ToolSha256, framework = Framework, buildSdk = BuildSdk,
        rule = "fresh job output passes independent intent and equals the parent SDK-validated output bytes"
    }));

    public static async Task ProbeAsync(string directory, string verification, string scenario, string mode, string outputDirectory)
    {
        if (Directory.Exists(outputDirectory)) { throw new IOException("Use a fresh process-probe directory."); }
        var manifest = Workloads.Load(directory); var qualified = Load(directory, verification); Directory.CreateDirectory(outputDirectory);
        var item = manifest.Cases.Single(c => c.Name == scenario);
        var target = Target(outputDirectory, item, mode);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var before = GC.GetTotalAllocatedBytes(true); var started = Stopwatch.GetTimestamp();
        var result = await ConversionRunner.ConvertAsync(directory, item, mode, target);
        var elapsed = Stopwatch.GetElapsedTime(started); var allocated = GC.GetTotalAllocatedBytes(true) - before;
        using var process = Process.GetCurrentProcess(); process.Refresh();
        var workingSet = process.PeakWorkingSet64;
        var hash = Workloads.Hash(target);
        if (!qualified.Cases.Any(c => c.Name == scenario && c.Admission == mode && c.SourceSha256 == item.Sha256 && c.OutputSha256 == hash && c.OutputBytes == result.OutputBytes))
        { throw new InvalidDataException("Measured output differs from qualified output."); }
        var report = new
        {
            classification = "exploratory single fresh-process observation; not a stable performance comparison",
            framework = Framework, buildSdk = BuildSdk, sdkIsPrerelease = BuildSdk.Contains('-', StringComparison.Ordinal),
            librarySha256 = LibraryHash, workload = item, admission = mode,
            elapsedMilliseconds = elapsed.TotalMilliseconds, allocatedBytesAcrossProcess = allocated,
            result.AdmittedPeakBytes, peakProcessWorkingSetBytes = workingSet, result.OutputBytes, outputSha256 = hash,
            scope = "file open/create, host adapter, complete conversion/ZIP finalization/flush and stream disposal; source generation and validation excluded",
            memory = "Admitted peak is the library live estimate; working-set peak includes process startup, harness and preflight. Neither is cumulative allocation or isolated converter heap.",
            io = "asynchronous file streams, warm OS cache permitted, no forced disk-durability barrier",
            machine = new { os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(), processors = Environment.ProcessorCount }
        };
        File.WriteAllText(Path.Combine(outputDirectory, "probe.json"), JsonSerializer.Serialize(report, Workloads.Json));
    }
    private static string Target(string directory, Workload item, string mode) => Path.Combine(directory, item.Name + "-" + mode + (Path.GetExtension(item.Source) == ".ods" ? ".xlsx" : ".docx"));
}

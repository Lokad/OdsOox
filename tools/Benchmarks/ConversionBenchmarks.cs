using BenchmarkDotNet.Attributes;

namespace Lokad.OdsOox.Benchmarks;

/// <summary>Complete public-API file conversions, including ZIP finalization and caller stream disposal.</summary>
[MemoryDiagnoser]
public class ConversionBenchmarks
{
    /// <summary>Gets the generated workload names selected by the benchmark command.</summary>
    public IEnumerable<string> Scenarios => Workloads.Load(DataRoot).Cases
        .Where(c => Selection == "all" || c.Name == Selection).Select(c => c.Name);
    /// <summary>Gets or sets the input workload.</summary>
    [ParamsSource(nameof(Scenarios))]
    public string Scenario { get; set; } = "typed-small";
    /// <summary>Gets or sets the host admission policy; both modes retain library estimate tracking.</summary>
    [Params("Unbounded", "Cap64MiB")]
    public string Admission { get; set; } = "Unbounded";
    private Workload workload = new("", "", 0, 0, 0, "", "");
    private string output = "";
    private static string DataRoot => Required("ODSOOX_BENCH_DATA");
    private static string Selection => Required("ODSOOX_BENCH_SCENARIO");

    /// <summary>Checks fresh output against the exact source/library/runtime preflight receipt outside timing.</summary>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        workload = Workloads.Load(DataRoot).Cases.Single(c => c.Name == Scenario);
        var receipt = Qualification.LoadProfile(DataRoot, Required("ODSOOX_BENCH_VERIFIED"));
        output = Path.Combine(Path.GetTempPath(), "Lokad.OdsOox-benchmark-" + Guid.NewGuid().ToString("N") + (Path.GetExtension(workload.Source) == ".ods" ? ".xlsx" : ".docx"));
        var result = await ConversionRunner.ConvertAsync(DataRoot, workload, Admission, output);
        WorkloadVerification.Check(output, workload);
        var hash = Workloads.Hash(output);
        if (!receipt.Cases.Any(c => c.Name == Scenario && c.Admission == Admission && c.SourceSha256 == workload.Sha256 && c.OutputSha256 == hash && c.OutputBytes == result.OutputBytes))
        { throw new InvalidDataException("Benchmark output differs from the qualified conversion."); }
        Qualification.WriteJobIdentity(receipt);
    }

    /// <summary>Converts the fixed input into a freshly truncated file and awaits all cleanup.</summary>
    [Benchmark]
    public async Task<long> ConvertAsync() => (await ConversionRunner.ConvertAsync(DataRoot, workload, Admission, output)).OutputBytes;

    /// <summary>Deletes only this benchmark instance's generated output file.</summary>
    [GlobalCleanup]
    public void Cleanup() { if (output.Length != 0) { File.Delete(output); } }
    private static string Required(string name) => Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException("Use the benchmark command; missing " + name);
}

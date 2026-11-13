using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Exporters.Json;
using BenchmarkDotNet.Running;
using Lokad.OdsOox.Benchmarks;

switch (args)
{
    case ["prepare", var directory]:
        Workloads.Prepare(Path.GetFullPath(directory));
        return 0;
    case ["verify", var directory, var output]:
        await Qualification.VerifyAsync(Path.GetFullPath(directory), Path.GetFullPath(output));
        return 0;
    case ["probe", var directory, var verification, var scenario, var mode, var output]:
        await Qualification.ProbeAsync(Path.GetFullPath(directory), Path.GetFullPath(verification), scenario, mode, Path.GetFullPath(output));
        return 0;
    case ["benchmark", var directory, var verification, var selection, .. var benchmarkArgs]:
        var root = Path.GetFullPath(directory);
        var manifest = Workloads.Load(root);
        if (selection != "all" && !manifest.Cases.Any(c => c.Name == selection)) { throw new ArgumentException("Unknown benchmark scenario."); }
        Qualification.Load(root, Path.GetFullPath(verification));
        Environment.SetEnvironmentVariable("ODSOOX_BENCH_DATA", root);
        Environment.SetEnvironmentVariable("ODSOOX_BENCH_VERIFIED", Path.GetFullPath(verification));
        Environment.SetEnvironmentVariable("ODSOOX_BENCH_SCENARIO", selection);
        var summaries = BenchmarkSwitcher.FromTypes([typeof(ConversionBenchmarks)]).Run(benchmarkArgs, DefaultConfig.Instance.AddExporter(JsonExporter.Full)).ToArray();
        return summaries.Length != 0 && summaries.All(s => !s.HasCriticalValidationErrors && s.Reports.All(r => r.Success)) ? 0 : 1;
    default:
        Console.Error.WriteLine("prepare <new-data-dir> | verify <data-dir> <new-output-dir> | probe <data-dir> <verified.json> <scenario> <Unbounded|Cap64MiB> <new-output-dir> | benchmark <data-dir> <verified.json> <scenario|all> <BenchmarkDotNet args>");
        return 2;
}

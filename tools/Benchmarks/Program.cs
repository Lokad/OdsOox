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
    case ["compare-output", var directory, var scenario, var target, var output]:
        return ComparisonQualification.Check(Path.GetFullPath(directory), scenario, Path.GetFullPath(target), Path.GetFullPath(output)) ? 0 : 1;
    case ["comparison-controls", var directory, var verification, var output]:
        ComparisonControls.Verify(Path.GetFullPath(directory), Path.GetFullPath(verification), Path.GetFullPath(output));
        return 0;
    case ["measure-once", var input, var output, var admission, var report]:
        await NativeMeasurements.OnceAsync(Path.GetFullPath(input), Path.GetFullPath(output), admission, Path.GetFullPath(report));
        return 0;
    case ["measurement-plan", var directory, var verification, var reference, var output]:
        NativeMeasurements.Plan(Path.GetFullPath(directory), Path.GetFullPath(verification), Path.GetFullPath(reference), Path.GetFullPath(output));
        return 0;
    case ["check-profile", var directory, var verification]:
        Qualification.Load(Path.GetFullPath(directory), Path.GetFullPath(verification));
        return 0;
    case ["measure-series", var directory, var verification, var selection, var repeats, var output]:
        await NativeMeasurements.SeriesAsync(Path.GetFullPath(directory), Path.GetFullPath(verification), Path.GetFullPath(selection), int.Parse(repeats, System.Globalization.CultureInfo.InvariantCulture), Path.GetFullPath(output));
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
        Console.Error.WriteLine("prepare <new-data-dir> | verify <data-dir> <new-output-dir> | compare-output <data-dir> <scenario> <xlsx|docx> <new-report.json> | comparison-controls <data-dir> <verified.json> <new-output-dir> | check-profile <data-dir> <verified.json> | measurement-plan <data-dir> <verified.json> <reference-receipt.json> <new-plan.json> | measure-once <ods|odt> <new-xlsx|docx> <admission> <new-report.json> | measure-series <data-dir> <verified.json> <selection.json> <repeats> <new-output-dir> | probe <data-dir> <verified.json> <scenario> <Unbounded|Cap64MiB> <new-output-dir> | benchmark <data-dir> <verified.json> <scenario|all> <BenchmarkDotNet args>");
        return 2;
}

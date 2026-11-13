using System.Text.Json;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Benchmarks;

internal static class ComparisonQualification
{
    public static bool Check(string directory, string scenario, string target, string output)
    {
        if (File.Exists(output)) { throw new IOException("Use a fresh comparison report path."); }
        var workload = Workloads.Load(directory).Cases.Single(c => c.Name == scenario);
        var differences = new List<string>();
        try { WorkloadVerification.CheckComparable(target, workload); }
        catch (InvalidDataException error) { differences.Add(error.Message); }
        var schema = TargetValidation.Validate(target);
        var report = new
        {
            scenario, workload.Sha256, outputSha256 = Workloads.Hash(target), outputBytes = new FileInfo(target).Length,
            validatorLibrarySha256 = Qualification.LibraryHash, tool = Workloads.Hash(typeof(ComparisonQualification).Assembly.Location),
            framework = Qualification.Framework, sdk = Qualification.BuildSdk,
            benchmarkIntentMet = differences.Count == 0, schemaAndOpcValid = schema.Count == 0,
            differences, schema,
            mixedScriptScope = "The paragraph generator authors Latin fo:font-weight only (ODF 1.3 20.193); Asian weight is a separate unspecified property (20.294). CJK characters remain exact, while unspecified script font defaults are not a formatting equivalence claim.",
            scope = "All generated values/types/units, formulas/caches, characters, rich-run bindings and table cells/grid; composed document uses its independent fixture oracle. Not a universal or visual equivalence claim. Raw package bytes are unchanged.",
            result = differences.Count == 0 && schema.Count == 0 ? "eligible for this declared content scope" : "excluded from an equivalent-output performance comparison"
        };
        File.WriteAllText(output, JsonSerializer.Serialize(report, Workloads.Json));
        return differences.Count == 0 && schema.Count == 0;
    }
}

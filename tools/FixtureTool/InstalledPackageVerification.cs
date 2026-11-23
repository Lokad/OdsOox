using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Lokad.OdsOox.PackageVerification;

namespace Lokad.OdsOox.FixtureTool;

public sealed record PreparedFixture(string Name, string Family, string InputSha256);
public sealed record PreparedFixtureSet(string CatalogSha256, IReadOnlyDictionary<string, string> Sources, PreparedFixture[] Fixtures);
public sealed record QualifiedConsumer(string CatalogSha256, string Framework, string PackageSha256, string RuntimeVersion,
    string RuntimeAssemblySha256, ExercisedFixture[] Fixtures, int IntentChecks);

public static class InstalledPackageVerification
{
    public static PreparedFixtureSet Prepare(string catalogPath, string repository, string consumerRoot)
    {
        var fixtures = FixtureCatalog.Read(catalogPath);
        foreach (var group in fixtures.GroupBy(f => f.Expectations, StringComparer.Ordinal))
        {
            using var expectations = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(repository, group.Key)));
            foreach (var fixture in group)
            {
                var family = expectations.RootElement.GetProperty(fixture.Family == "ods" ? "spreadsheets" : "documents");
                foreach (var intent in fixture.Intents)
                {
                    if (!family.TryGetProperty(intent, out _)) { throw new InvalidDataException("Missing intent: " + fixture.Name + "/" + intent); }
                }
            }
        }
        var inputs = Path.Combine(consumerRoot, "fixtures");
        if (Directory.Exists(inputs)) { throw new IOException("Use a fresh prepared-fixture directory."); }
        Directory.CreateDirectory(inputs);
        File.Copy(catalogPath, Path.Combine(consumerRoot, "fixtures.json"));
        var prepared = new List<PreparedFixture>();
        foreach (var fixture in fixtures)
        {
            var source = Path.Combine(repository, fixture.Source);
            var input = Path.Combine(inputs, fixture.InputName);
            if (source.EndsWith(".xml", StringComparison.Ordinal)) { FixturePackaging.Create(source, input); }
            else { File.Copy(source, input); }
            prepared.Add(new(fixture.Name, fixture.Family, FixtureCatalog.Hash(input)));
        }
        var sources = SourcePaths(fixtures, repository).ToDictionary(p => p, p => FixtureCatalog.Hash(Path.Combine(repository, p)), StringComparer.Ordinal);
        var result = new PreparedFixtureSet(FixtureCatalog.Hash(catalogPath), sources, prepared.ToArray());
        FixtureCatalog.WriteJson(Path.Combine(consumerRoot, "prepared.json"), result);
        return result;
    }

    public static IReadOnlyList<string> Verify(string catalogPath, string repository, string consumerRoot,
        string outputDirectory, string framework, string packagePath)
    {
        if (framework is not ("net10.0" or "net11.0")) { throw new ArgumentException("Unknown target framework.", nameof(framework)); }
        var fixtures = FixtureCatalog.Read(catalogPath);
        var prepared = FixtureCatalog.ReadJson<PreparedFixtureSet>(Path.Combine(consumerRoot, "prepared.json"));
        var run = FixtureCatalog.ReadJson<ConsumerRun>(Path.Combine(outputDirectory, "receipt.json"));
        var errors = new List<string>();
        var hash = FixtureCatalog.Hash(catalogPath);
        Require(hash == prepared.CatalogSha256 && hash == run.CatalogSha256, "Catalog identity differs.");
        Require(hash == FixtureCatalog.Hash(Path.Combine(consumerRoot, "fixtures.json")), "Prepared catalog copy differs.");
        var installedRoot = Path.Combine(consumerRoot, "bin", "Release", framework);
        Require(hash == FixtureCatalog.Hash(Path.Combine(installedRoot, "fixtures.json")), "Installed catalog copy differs.");
        Require(run.Framework == ".NETCoreApp,Version=v" + framework[3..], "The executed framework differs.");
        Require(SameSet(fixtures.Select(f => f.Name), prepared.Fixtures.Select(f => f.Name)), "Prepared and catalog fixture sets differ.");
        Require(SameSet(fixtures.Select(f => f.Name), run.Fixtures.Select(f => f.Name)), "Exercised and catalog fixture sets differ.");
        Require(SameSet(SourcePaths(fixtures, repository), prepared.Sources.Keys), "Source and expectation sets differ.");
        foreach (var source in prepared.Sources)
        { Require(FixtureCatalog.Hash(Path.Combine(repository, source.Key)) == source.Value, "A source identity changed: " + source.Key); }
        var installedInputs = Path.Combine(installedRoot, "fixtures");
        Require(SameSet(fixtures.Select(f => f.InputName), Files(installedInputs, ".ods", ".odt")), "Copied and catalog input sets differ.");
        Require(SameSet(fixtures.Select(f => f.OutputName), Files(outputDirectory, ".xlsx", ".docx")), "Output and catalog fixture sets differ.");
        using (var package = ZipFile.OpenRead(packagePath))
        {
            var asset = package.GetEntry("lib/" + framework + "/Lokad.OdsOox.dll") ?? throw new InvalidDataException("Missing packaged runtime asset.");
            using var bytes = asset.Open();
            var expected = Convert.ToHexString(SHA256.HashData(bytes));
            var installedAssembly = Path.Combine(installedRoot, "Lokad.OdsOox.dll");
            Require(Path.GetFullPath(run.RuntimeAssembly) == Path.GetFullPath(installedAssembly), "The consumer loaded an unexpected runtime path.");
            Require(run.RuntimeAssemblySha256 == expected && FixtureCatalog.Hash(installedAssembly) == expected, "The executed runtime differs from the exact package asset.");
            Require(run.RuntimeVersion == System.Diagnostics.FileVersionInfo.GetVersionInfo(installedAssembly).ProductVersion, "The executed runtime version differs.");
        }
        // Set mismatches must fail before indexing records; duplicates cannot be hidden by a dictionary.
        if (errors.Count != 0) { return errors; }
        var preparedByName = prepared.Fixtures.ToDictionary(f => f.Name, StringComparer.Ordinal);
        var exercisedByName = run.Fixtures.ToDictionary(f => f.Name, StringComparer.Ordinal);
        foreach (var fixture in fixtures)
        {
            var original = preparedByName[fixture.Name];
            var exercised = exercisedByName[fixture.Name];
            Require(original.Family == fixture.Family && exercised.Family == fixture.Family, fixture.Name + ": family differs.");
            Require(exercised.VerifiedLoss == fixture.ExpectedLoss, fixture.Name + ": verified diagnostic differs.");
            var input = Path.Combine(installedInputs, fixture.InputName);
            Require(FixtureCatalog.Hash(input) == original.InputSha256 && exercised.InputSha256 == original.InputSha256, fixture.Name + ": copied or exercised input identity differs.");
            var output = Path.Combine(outputDirectory, fixture.OutputName);
            var outputMatches = FixtureCatalog.Hash(output) == exercised.OutputSha256 && new FileInfo(output).Length == exercised.OutputBytes;
            Require(outputMatches, fixture.Name + ": output identity differs.");
            if (!outputMatches) { continue; }
            Require(exercised.BorrowedOwnershipVerified, fixture.Name + ": borrowed ownership was not verified.");
            Require(exercised.BufferedOwnershipVerified, fixture.Name + ": buffered ownership was not verified.");
            Require(exercised.BufferedOutputSha256 == exercised.OutputSha256 && exercised.BufferedOutputBytes == exercised.OutputBytes,
                fixture.Name + ": buffered output identity differs.");
            var structural = TargetValidation.Validate(output);
            foreach (var error in structural) { errors.Add(fixture.Name + ": " + error); }
            if (structural.Count != 0) { continue; }
            foreach (var intent in fixture.Intents)
            {
                foreach (var error in ContentExpectations.CheckNative(output, Path.Combine(repository, fixture.Expectations), intent))
                { errors.Add(fixture.Name + "/" + intent + ": " + error); }
            }
        }
        if (errors.Count == 0)
        {
            FixtureCatalog.WriteJson(Path.Combine(outputDirectory, "qualified.json"), new QualifiedConsumer(hash, framework,
                FixtureCatalog.Hash(packagePath), run.RuntimeVersion, run.RuntimeAssemblySha256, run.Fixtures, fixtures.Sum(f => f.Intents.Length)));
        }
        return errors;

        void Require(bool condition, string error) { if (!condition) { errors.Add(error); } }
    }

    private static bool SameSet(IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var left = expected.Order(StringComparer.Ordinal).ToArray();
        var right = actual.Order(StringComparer.Ordinal).ToArray();
        return left.SequenceEqual(right, StringComparer.Ordinal);
    }

    private static IEnumerable<string> Files(string directory, string first, string second)
        => Directory.GetFiles(directory).Where(p => Path.GetExtension(p).Equals(first, StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(p).Equals(second, StringComparison.OrdinalIgnoreCase)).Select(p => Path.GetFileName(p));

    private static IEnumerable<string> SourcePaths(PackageFixture[] fixtures, string repository)
    {
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var fixture in fixtures)
        {
            paths.Add(fixture.Source);
            paths.Add(fixture.Expectations);
            var parts = Path.ChangeExtension(Path.Combine(repository, fixture.Source), "parts");
            if (!fixture.Source.EndsWith(".xml", StringComparison.Ordinal) || !Directory.Exists(parts)) { continue; }
            foreach (var path in Directory.GetFiles(parts, "*", SearchOption.AllDirectories))
            { paths.Add(Path.GetRelativePath(repository, path).Replace('\\', '/')); }
        }
        return paths;
    }
}

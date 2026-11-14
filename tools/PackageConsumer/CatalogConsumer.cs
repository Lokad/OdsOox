using System.Reflection;
using System.Runtime.Versioning;
using Lokad.OdsOox.Examples;

namespace Lokad.OdsOox.PackageVerification;

internal static class CatalogConsumer
{
    public static async Task RunAsync(string outputDirectory)
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "fixtures.json");
        var fixtures = FixtureCatalog.Read(catalogPath);
        if (Directory.Exists(outputDirectory)) { throw new IOException("Use a fresh consumer output directory."); }
        Directory.CreateDirectory(outputDirectory);
        var exercised = new List<ExercisedFixture>();
        using var memory = new ExampleMemoryScope();
        foreach (var fixture in fixtures)
        {
            var inputPath = Path.Combine(AppContext.BaseDirectory, "fixtures", fixture.InputName);
            var outputPath = Path.Combine(outputDirectory, fixture.OutputName);
            await using (var input = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous))
            await using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            {
                await ConvertAsync(fixture.Family, input, output, memory);
                if (!input.CanRead || !output.CanWrite || memory.LiveBytes != 0 || memory.IsDisposed)
                { throw new InvalidOperationException("The installed converter did not honor borrowed ownership or root reuse."); }
            }
            exercised.Add(new(fixture.Name, fixture.Family, FixtureCatalog.Hash(inputPath), FixtureCatalog.Hash(outputPath), new FileInfo(outputPath).Length, true));
            Console.WriteLine($"{fixture.InputName} -> {fixture.OutputName}");
        }
        var library = typeof(SpreadsheetConverter).Assembly;
        var framework = typeof(CatalogConsumer).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName
            ?? throw new InvalidOperationException("The consumer framework is missing.");
        var version = library.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? throw new InvalidOperationException("The installed library version is missing.");
        FixtureCatalog.WriteJson(Path.Combine(outputDirectory, "receipt.json"), new ConsumerRun(FixtureCatalog.Hash(catalogPath), framework,
            library.Location, FixtureCatalog.Hash(library.Location), version, exercised.ToArray()));
    }

    public static Task ConvertAsync(string family, Stream input, Stream output, IMemoryBudget memory)
        => family switch
        {
            "ods" => SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None),
            "odt" => TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), memory, new RejectDiagnostics(), CancellationToken.None),
            _ => throw new ArgumentException("Unknown conversion family.", nameof(family))
        };
}

using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PackageSymbolsTests
{
    [Fact]
    public void MatchingPortableSymbolsPass() => Assert.Empty(Check("matching"));

    [Theory]
    [InlineData("missing", "Expected one assembly and one portable PDB")]
    [InlineData("duplicate", "Expected one assembly and one portable PDB")]
    [InlineData("unrelated", "identifier differs")]
    [InlineData("altered", "checksum differs")]
    [InlineData("invalid", "portable PDB is invalid")]
    public void UnusableSymbolsFailOnlyTheAffectedFramework(string variant, string reason)
    {
        var error = Assert.Single(Check(variant));
        Assert.Contains(reason, error);
        Assert.Contains("net11.0", error);
    }

    private static IReadOnlyList<string> Check(string variant)
    {
        var assemblyPath = typeof(SpreadsheetConverter).Assembly.Location;
        var assembly = File.ReadAllBytes(assemblyPath);
        var originalPdb = File.ReadAllBytes(Path.ChangeExtension(assemblyPath, ".pdb"));
        using var packageBytes = new MemoryStream();
        using var symbolBytes = new MemoryStream();
        using var package = new ZipArchive(packageBytes, ZipArchiveMode.Update, true);
        using var symbols = new ZipArchive(symbolBytes, ZipArchiveMode.Update, true);
        Add(package, "lib/net10.0/Lokad.OdsOox.dll", assembly);
        Add(package, "lib/net11.0/Lokad.OdsOox.dll", assembly);
        Add(symbols, "lib/net10.0/Lokad.OdsOox.pdb", originalPdb);

        const string candidate = "lib/net11.0/Lokad.OdsOox.pdb";
        if (variant == "altered")
        {
            var alteredPdb = (byte[])originalPdb.Clone();
            alteredPdb[^1] ^= 1;
            Add(symbols, candidate, alteredPdb);
        }
        else if (variant == "unrelated")
        {
            var testPdb = Path.ChangeExtension(typeof(PackageSymbolsTests).Assembly.Location, ".pdb");
            Add(symbols, candidate, File.ReadAllBytes(testPdb));
        }
        else if (variant == "invalid") { Add(symbols, candidate, [0, 0, 0, 0]); }
        else if (variant != "missing") { Add(symbols, candidate, originalPdb); }

        if (variant == "duplicate") { Add(symbols, candidate, originalPdb); }
        return PackageSymbols.Check(package, symbols);

        static void Add(ZipArchive archive, string name, byte[] bytes)
        {
            using var stream = archive.CreateEntry(name).Open();
            stream.Write(bytes);
        }
    }
}

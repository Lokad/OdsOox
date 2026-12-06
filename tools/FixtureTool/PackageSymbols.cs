using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace Lokad.OdsOox.FixtureTool;

/// <summary>Checks that the published portable symbols match the corresponding runtime assemblies.</summary>
public static class PackageSymbols
{
    /// <summary>Checks the assemblies and symbols in the two package files.</summary>
    public static IReadOnlyList<string> Check(string packagePath, string symbolsPath)
    {
        try
        {
            using var package = ZipFile.OpenRead(packagePath);
            using var symbols = ZipFile.OpenRead(symbolsPath);
            return Check(package, symbols);
        }
        catch (InvalidDataException)
        {
            return ["The assembly or symbol package could not be read as a ZIP archive."];
        }
    }

    /// <summary>Checks open package archives while leaving their ownership with the caller.</summary>
    public static IReadOnlyList<string> Check(ZipArchive package, ZipArchive symbols)
    {
        var errors = new List<string>();
        foreach (var framework in new[] { "net10.0", "net11.0" })
        {
            var prefix = $"lib/{framework}/Lokad.OdsOox";
            var assemblies = package.Entries.Where(entry => entry.FullName == prefix + ".dll").ToArray();
            var debugFiles = symbols.Entries.Where(entry => entry.FullName == prefix + ".pdb").ToArray();
            if (assemblies.Length != 1 || debugFiles.Length != 1)
            {
                errors.Add($"Expected one assembly and one portable PDB for {framework}.");
                continue;
            }

            try
            {
                using var assembly = Read(assemblies[0]);
                using var pe = new PEReader(assembly);
                var debugDirectory = pe.ReadDebugDirectory();
                var codeViewEntries = debugDirectory.Where(entry => entry.Type == DebugDirectoryEntryType.CodeView).ToArray();
                var checksumEntries = debugDirectory.Where(entry => entry.Type == DebugDirectoryEntryType.PdbChecksum).ToArray();
                if (codeViewEntries.Length != 1 || !codeViewEntries[0].IsPortableCodeView || checksumEntries.Length != 1)
                {
                    errors.Add($"Expected one portable CodeView entry and one PDB checksum for {framework}.");
                    continue;
                }

                using var pdb = Read(debugFiles[0]);
                DebugMetadataHeader? header;
                using (var provider = MetadataReaderProvider.FromPortablePdbStream(pdb, MetadataStreamOptions.LeaveOpen))
                { header = provider.GetMetadataReader().DebugMetadataHeader; }
                var codeView = pe.ReadCodeViewDebugDirectoryData(codeViewEntries[0]);
                if (header is null || codeView.Age != 1 || !new BlobContentId(header.Id).Equals(new BlobContentId(codeView.Guid, codeViewEntries[0].Stamp)))
                {
                    errors.Add($"The portable PDB identifier differs from the assembly for {framework}.");
                    continue;
                }

                var checksum = pe.ReadPdbChecksumDebugDirectoryData(checksumEntries[0]);
                var bytes = pdb.GetBuffer().AsSpan(0, checked((int)pdb.Length));
                // The portable PDB checksum covers the full file with its identifier zeroed.
                bytes.Slice(header.IdStartOffset, header.Id.Length).Clear();
                var hash = checksum.AlgorithmName switch
                {
                    "SHA256" => SHA256.HashData(bytes),
                    "SHA384" => SHA384.HashData(bytes),
                    "SHA512" => SHA512.HashData(bytes),
                    _ => null
                };
                if (hash is null || !hash.AsSpan().SequenceEqual(checksum.Checksum.AsSpan()))
                { errors.Add($"The portable PDB checksum differs from the assembly for {framework}."); }
            }
            catch (Exception error) when (error is BadImageFormatException or InvalidDataException)
            { errors.Add($"The assembly or portable PDB is invalid for {framework}."); }
        }
        return errors;

        static MemoryStream Read(ZipArchiveEntry entry)
        {
            using var source = entry.Open();
            var buffer = new MemoryStream();
            source.CopyTo(buffer);
            buffer.Position = 0;
            return buffer;
        }
    }
}

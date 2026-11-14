using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

internal static class FeatureFixtureSource
{
    public static async Task<(byte[] Input, byte[] Output)> CreateAsync(string name)
    {
        var extension = Path.GetExtension(Path.GetFileNameWithoutExtension(name));
        if (extension is not (".ods" or ".odt")) { throw new ArgumentException("Expected a spreadsheet or text-document fixture.", nameof(name)); }
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);
        byte[] input;
        try
        {
            FixturePackaging.Create(Path.Combine(AppContext.BaseDirectory, "fixtures/features", name), path);
            input = await File.ReadAllBytesAsync(path);
        }
        finally { File.Delete(path); }
        using var source = new MemoryStream(input, false);
        if (extension == ".odt") { return (input, await TextDocumentConversionTests.ConvertBytes(source)); }
        using var result = await SpreadsheetFormulaTests.Convert(source);
        return (input, result.ToArray());
    }
}

using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

internal static class SpreadsheetFeatureFixture
{
    public static async Task<(byte[] Input, byte[] Output)> CreateAsync(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ods");
        byte[] input;
        try
        {
            FixturePackaging.Create(Path.Combine(AppContext.BaseDirectory, "fixtures/features", name), path);
            input = await File.ReadAllBytesAsync(path);
        }
        finally { File.Delete(path); }
        using var source = new MemoryStream(input, false);
        using var result = await SpreadsheetFormulaTests.Convert(source);
        return (input, result.ToArray());
    }
}

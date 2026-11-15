using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

internal static class SpreadsheetOutputAssertions
{
    internal static async Task Inspect(byte[] output, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        try { await File.WriteAllBytesAsync(path, output); Assert.Empty(TargetValidation.Validate(path)); inspect(path); }
        finally { File.Delete(path); }
    }
}

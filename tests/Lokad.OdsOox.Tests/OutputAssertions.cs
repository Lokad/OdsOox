using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

internal static class OutputAssertions
{
    internal static Task Inspect(MemoryStream output, string extension, Action<string> inspect)
    {
        // Use the entire logical stream, including the origin of a bounded buffer.
        ReadOnlyMemory<byte> bytes = output.TryGetBuffer(out var buffer) ? buffer.AsMemory() : output.ToArray();
        return Inspect(bytes, extension, inspect);
    }

    internal static async Task Inspect(ReadOnlyMemory<byte> output, string extension, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);
        try
        {
            await File.WriteAllBytesAsync(path, output);
            Assert.Empty(TargetValidation.Validate(path));
            inspect(path);
        }
        finally { File.Delete(path); }
    }
}

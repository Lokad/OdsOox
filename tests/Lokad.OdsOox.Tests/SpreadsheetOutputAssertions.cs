namespace Lokad.OdsOox.Tests;

internal static class SpreadsheetOutputAssertions
{
    internal static Task Inspect(ReadOnlyMemory<byte> output, Action<string> inspect)
        => OutputAssertions.Inspect(output, ".xlsx", inspect);

    internal static Task Inspect(MemoryStream output, Action<string> inspect)
        => OutputAssertions.Inspect(output, ".xlsx", inspect);
}

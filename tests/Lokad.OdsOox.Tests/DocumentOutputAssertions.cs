namespace Lokad.OdsOox.Tests;

internal static class DocumentOutputAssertions
{
    public static Task Inspect(ReadOnlyMemory<byte> bytes, Action<string> inspect)
        => OutputAssertions.Inspect(bytes, ".docx", inspect);

    public static Task Inspect(MemoryStream output, Action<string> inspect)
        => OutputAssertions.Inspect(output, ".docx", inspect);
}

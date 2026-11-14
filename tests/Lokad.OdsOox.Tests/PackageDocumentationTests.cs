using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PackageDocumentationTests
{
    [Fact]
    public void RelativeLinksEscapesDuplicateHeadingsAndExternalLinksResolve()
    {
        Assert.Empty(Check("[guide](docs/guide.md#use-the-api-1) [file](docs/a%20b.txt) [license](LICENSE.txt) [web](https://example.invalid/missing)",
            "# Use the API\n# Use the API\n[home](../README.md)\n"));
    }

    [Theory]
    [InlineData("[guide](docs/absent.md)", "missing file")]
    [InlineData("[guide](docs/Guide.md)", "missing file")]
    [InlineData("[guide](docs/guide.md#absent)", "missing heading")]
    [InlineData("[guide](docs/guide.md#example-only)", "missing heading")]
    public void MissingAssetsAndAnchorsFail(string readme, string reason)
    {
        var error = Assert.Single(Check(readme, "# Guide\n```csharp\n# Example only\n```\n"));
        Assert.Contains(reason, error);
    }

    private static IReadOnlyList<string> Check(string readme, string guide)
    {
        using var stream = new MemoryStream();
        using var archive = new ZipArchive(stream, ZipArchiveMode.Update, true);
        foreach (var (name, content) in new[] { ("README.md", readme), ("docs/guide.md", guide), ("LICENSE.txt", "MIT"), ("docs/a b.txt", "asset") })
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(content);
        }
        return PackageDocumentation.Check(archive);
    }
}

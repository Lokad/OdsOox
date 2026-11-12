using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class AuthoredFixtureTests
{
    [Theory]
    [InlineData("empty.ods")]
    [InlineData("typed.ods")]
    [InlineData("whitespace.ods")]
    [InlineData("formula.ods")]
    [InlineData("date-style.ods")]
    [InlineData("merge.ods")]
    [InlineData("paragraphs.odt")]
    [InlineData("list-table.odt")]
    public void FrozenInputContainsExactAuthoredMarkup(string name)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures");
        using var zip = ZipFile.OpenRead(Path.Combine(root, "input", name));
        Assert.Equal("mimetype", zip.Entries[0].FullName);
        var entry = Assert.Single(zip.Entries, e => e.FullName == "content.xml");
        using var stream = entry.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        Assert.Equal(File.ReadAllBytes(Path.Combine(root, "authored", name + ".xml")), bytes.ToArray());
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-fixture-" + Guid.NewGuid().ToString("N") + Path.GetExtension(name));
        try
        {
            FixturePackaging.Create(Path.Combine(root, "authored", name + ".xml"), path);
            Assert.True(PackageComparison.Compare(Path.Combine(root, "input", name), path).PayloadEqual);
        }
        finally { File.Delete(path); }
    }
}

namespace Lokad.OdsOox.Tests;

public sealed class OutputAssertionsTests
{
    [Theory]
    [InlineData("automatic-text-color.odt.xml", ".docx", true)]
    [InlineData("comments.ods.xml", ".xlsx", false)]
    public async Task InspectsTheWholeStreamSliceWithoutChangingItsPosition(string fixture, string extension, bool exposable)
    {
        var (_, bytes) = await FeatureFixtureSource.CreateAsync(fixture);
        const int offset = 7;
        var storage = new byte[bytes.Length + offset + 11];
        bytes.CopyTo(storage, offset);
        using var output = new MemoryStream(storage, offset, bytes.Length, writable: false, publiclyVisible: exposable);
        output.Position = 2;
        string? inspectedPath = null;

        void Inspect(string path)
        {
            inspectedPath = path;
            Assert.Equal(extension, Path.GetExtension(path));
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }

        if (extension == ".docx") { await DocumentOutputAssertions.Inspect(output, Inspect); }
        else { await SpreadsheetOutputAssertions.Inspect(output, Inspect); }

        Assert.NotNull(inspectedPath);
        Assert.False(File.Exists(inspectedPath));
        Assert.Equal(2, output.Position);
    }
}

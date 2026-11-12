using System.IO.Compression;
using System.Text;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PackageComparisonTests
{
    [Theory]
    [InlineData("xl/worksheets/sheet1.xml", "<v>42</v>", "<v>43</v>")]
    [InlineData("xl/worksheets/sheet1.xml", "<f>SUM(A1:A2)</f>", "<f>SUM(A1:A3)</f>")]
    [InlineData("xl/styles.xml", "yyyy-mm-dd", "0.00")]
    [InlineData("xl/sharedStrings.xml", " a  b ", "a b")]
    [InlineData("xl/_rels/workbook.xml.rels", "sheet1.xml", "sheet2.xml")]
    [InlineData("xl/media/image1.png", "original payload", "changed payload")]
    [InlineData("docProps/core.xml", "authored title", "erased title")]
    public void SubstantiveDifferencesFailEveryPayloadGate(string part, string left, string right)
    {
        InTemporaryDirectory(directory =>
        {
            var a = Create(directory, "a.zip", part, left, 2000);
            var b = Create(directory, "b.zip", part, right, 2000);
            var result = PackageComparison.Compare(a, b);
            Assert.False(result.RawEqual);
            Assert.False(result.PayloadEqual);
            Assert.False(result.NormalizedEqual);
            Assert.Equal(part, Assert.Single(result.Differences).Name);
        });
    }

    [Fact]
    public void ZipEnvelopeDifferenceIsSeparateFromPayloadEquality()
    {
        InTemporaryDirectory(directory =>
        {
            var a = Create(directory, "a.zip", "part.xml", "content", 2000);
            var b = Create(directory, "b.zip", "part.xml", "content", 2001);
            var result = PackageComparison.Compare(a, b);
            Assert.False(result.RawEqual);
            Assert.True(result.PayloadEqual);
            Assert.True(result.NormalizedEqual);
            Assert.NotEqual(result.LeftEnvelope[0].Timestamp, result.RightEnvelope[0].Timestamp);
            Assert.True(PackageComparison.Compare(a, a).RawEqual);
        });
    }

    private static string Create(string directory, string name, string part, string content, int year)
    {
        var path = Path.Combine(directory, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = zip.CreateEntry(part);
        entry.LastWriteTime = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var stream = entry.Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
        return path;
    }

    private static void InTemporaryDirectory(Action<string> test)
    {
        var directory = Path.Combine(Path.GetTempPath(), "OdsOox-compare-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { test(directory); }
        finally { Directory.Delete(directory, true); }
    }
}

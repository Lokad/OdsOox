using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentTableTests
{
    private static string Fixtures => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public async Task FrozenListTableMeetsSourceIntentWithoutAnExtraBodyParagraph()
    {
        using var input = File.OpenRead(Path.Combine(Fixtures, "input", "list-table.odt"));
        await Qualify(input, "list-table", _ => { });
    }

    [Fact]
    public async Task MergesRepeatsNestedListsAndCellFormattingPreserveIndependentIntent()
    {
        var source = Path.Combine(Path.GetTempPath(), "OdsOox-tables-" + Guid.NewGuid().ToString("N") + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(Fixtures, "features", "tables.odt.xml"), source);
            using var input = File.OpenRead(source);
            await Qualify(input, "tables", zip =>
            {
                var document = Read(zip, "word/document.xml");
                var tables = document.Descendants(W + "tbl").ToArray();
                Assert.Equal(3, tables.Length);
                var main = tables[0];
                var rows = main.Elements(W + "tr").ToArray();
                Assert.Equal("on", Val(rows[0].Element(W + "trPr"), "tblHeader"));
                Assert.Equal("360", Val(rows[0].Element(W + "trPr"), "trHeight"));
                var heads = rows[0].Elements(W + "tc").ToArray();
                Assert.Equal("0", Val(heads[0].Descendants(W + "rPr").Last(), "b"));
                Assert.Equal("1", Val(heads[1].Descendants(W + "rPr").Last(), "b"));
                Assert.Equal("DDEEFF", (string?)heads[0].Element(W + "tcPr")?.Element(W + "shd")?.Attribute(W + "fill"));
                Assert.Equal("60", (string?)heads[0].Element(W + "tcPr")?.Element(W + "tcMar")?.Element(W + "left")?.Attribute(W + "w"));
                var merged = rows[1].Elements(W + "tc").First();
                Assert.Equal("28", Val(merged.Descendants(W + "rPr").Last(), "sz"));
                Assert.Equal("1", Val(merged.Descendants(W + "rPr").Last(), "i"));
                Assert.Equal("FFF2CC", (string?)merged.Element(W + "tcPr")?.Element(W + "shd")?.Attribute(W + "fill"));
                var styles = Read(zip, "word/styles.xml");
                var ids = tables.Select(t => Val(t.Element(W + "tblPr"), "tblStyle")).ToArray();
                Assert.Equal(3, ids.Distinct().Count());
                Assert.All(ids, id => Assert.Contains(styles.Descendants(W + "style"), s => (string?)s.Attribute(W + "type") == "table" && (string?)s.Attribute(W + "styleId") == id));
            });
        }
        finally { File.Delete(source); }
    }

    internal static async Task Qualify(Stream input, string fixture, Action<ZipArchive> inspect)
    {
        var bytes = await ConvertBytes(input);
        var target = Path.Combine(Path.GetTempPath(), "OdsOox-table-" + Guid.NewGuid().ToString("N") + ".docx");
        try
        {
            await File.WriteAllBytesAsync(target, bytes);
            var errors = TargetValidation.Validate(target);
            Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
            Assert.Empty(ContentExpectations.Check(target, Path.Combine(Fixtures, "expectations.json"), fixture));
            using var zip = new ZipArchive(new MemoryStream(bytes));
            inspect(zip);
        }
        finally { File.Delete(target); }
    }

    private static string? Val(XElement? element, string name) => (string?)element?.Element(W + name)?.Attribute(W + "val");
}

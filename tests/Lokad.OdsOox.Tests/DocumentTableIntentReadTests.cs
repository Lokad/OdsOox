using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentTableIntentReadTests
{
    private const string RelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const string MainDocument = """
        <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
          <w:body><w:p><w:r><w:t> </w:t></w:r><w:r><w:t>Value</w:t></w:r></w:p></w:body>
        </w:document>
        """;
    private const string Intent = """
        {
          "documents": {
            "sample": {
              "paragraphs": ["Value"],
              "collapsedBorders": [{"caption": "Absent"}],
              "tableCellFormatting": []
            }
          }
        }
        """;

    [Fact]
    public void SharedMainPartKeepsTableAndCommonTextWhitespaceRules()
    {
        var related = $"""<Relationship Id="main" Type="{RelationshipType}" Target="word/live.xml"/>""";
        var diagnostics = Check(related);
        Assert.Equal(
            [
                "A collapsed table is missing or ambiguous: Absent",
                "Table-format fixture table count differs.",
                "Paragraph text/order/whitespace differs."
            ],
            diagnostics);
    }

    [Fact]
    public void SharedMainRelationshipReportsEachTableAndCommonFailure()
    {
        var diagnostics = Check("");
        const string missing = "A document part relationship is missing or duplicated: officeDocument.";
        Assert.Equal([missing, missing, missing], diagnostics);
    }

    private static IReadOnlyList<string> Check(string related)
    {
        var path = Path.Combine(Path.GetTempPath(), $"odsoox-table-intent-read-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        try
        {
            var package = Path.Combine(path, "sample.docx");
            using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
            {
                Write(zip, "_rels/.rels",
                    $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{related}</Relationships>""");
                Write(zip, "word/document.xml", MainDocument.Replace("Value", "Decoy", StringComparison.Ordinal));
                Write(zip, "word/live.xml", MainDocument);
            }
            var expectations = Path.Combine(path, "expectations.json");
            File.WriteAllText(expectations, Intent);
            return ContentExpectations.Check(package, expectations, "sample");
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static void Write(ZipArchive zip, string part, string text)
    {
        using var output = new StreamWriter(zip.CreateEntry(part).Open());
        output.Write(text);
    }
}

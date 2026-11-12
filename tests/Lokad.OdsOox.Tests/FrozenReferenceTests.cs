using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class FrozenReferenceTests
{
    private static string Root => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public void CorpusIdentityAndCoverageMatchFrozenEvidence()
    {
        using var corpus = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, "corpus.json")));
        var fixtures = corpus.RootElement.GetProperty("fixtures").EnumerateArray().ToArray();
        Assert.Equal(8, fixtures.Length);
        foreach (var fixture in fixtures)
        {
            foreach (var key in new[] { "input", "source", "reference" })
            {
                var bytes = File.ReadAllBytes(Path.Combine(Root, fixture.GetProperty(key).GetString() ?? ""));
                Assert.Equal(fixture.GetProperty(key + "Sha256").GetString(), Convert.ToHexString(SHA256.HashData(bytes)));
            }
        }
        Assert.Equal(7, fixtures.Count(f => f.GetProperty("schemaAndOpcValid").GetBoolean()));
        Assert.Equal(6, fixtures.Count(f => f.GetProperty("semanticExpectationsMet").GetBoolean()));
        Assert.Equal(16, corpus.RootElement.GetProperty("payloadRepeatEquality").GetInt32());
        Assert.Equal(0, corpus.RootElement.GetProperty("rawRepeatEquality").GetInt32());
        Assert.Equal(PackageComparison.NormalizerVersion, corpus.RootElement.GetProperty("normalizer").GetString());
        Assert.Equal(JsonValueKind.Array, corpus.RootElement.GetProperty("representationExceptions").ValueKind);
        Assert.Equal(0, corpus.RootElement.GetProperty("representationExceptions").GetArrayLength());
        using var study = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, "reference", "study.json")));
        Assert.Equal(study.RootElement.GetProperty("fontsSha256").GetString(),
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Root, "reference", "fonts.json")))));
    }

    [Theory]
    [InlineData("empty.xlsx")]
    [InlineData("typed.xlsx")]
    [InlineData("whitespace.xlsx")]
    [InlineData("formula.xlsx")]
    [InlineData("date-style.xlsx")]
    [InlineData("merge.xlsx")]
    [InlineData("paragraphs.docx")]
    [InlineData("list-table.docx")]
    public void ReferenceSchemaFindingsStayExplicit(string name)
    {
        var errors = TargetValidation.Validate(Path.Combine(Root, "reference", name));
        if (name == "list-table.docx")
        {
            Assert.Equal(19, errors.Count);
            Assert.All(errors, error => Assert.Contains("invalid value 'start'", error, StringComparison.Ordinal));
            var recorded = JsonSerializer.Deserialize<string[]>(File.ReadAllBytes(Path.Combine(Root, "reference", "list-table.validation.json")));
            Assert.Equal(recorded, errors);
        }
        else
        {
            Assert.Empty(errors);
        }
    }

    [Theory]
    [InlineData("empty.xlsx")]
    [InlineData("typed.xlsx")]
    [InlineData("whitespace.xlsx")]
    [InlineData("formula.xlsx")]
    [InlineData("date-style.xlsx")]
    [InlineData("merge.xlsx")]
    [InlineData("paragraphs.docx")]
    [InlineData("list-table.docx")]
    public void ReferenceSemanticFindingsDoNotRedefineSourceIntent(string name)
    {
        var errors = ContentExpectations.Check(Path.Combine(Root, "reference", name),
            Path.Combine(Root, "expectations.json"), Path.GetFileNameWithoutExtension(name));
        string[] knownDifferences = name switch
        {
            "typed.xlsx" => ["C1: boolean differs.", "F1: boolean differs."],
            "list-table.docx" => ["Paragraph text/order/whitespace differs."],
            _ => []
        };
        Assert.Equal(knownDifferences, errors);
    }

    [Theory]
    [InlineData("typed", "xl/worksheets/sheet1.xml", "B1: numeric/cached value differs.")]
    [InlineData("formula", "xl/worksheets/sheet1.xml", "C1: formula differs.")]
    [InlineData("date-style", "xl/styles.xml", "A1: date number format differs.")]
    [InlineData("whitespace", "xl/sharedStrings.xml", "A1: text/whitespace differs.")]
    [InlineData("merge", "xl/worksheets/sheet1.xml", "Merged ranges differ.")]
    public void SchemaValidContentMutationsFailIndependentSemantics(string fixture, string part, string finding)
    {
        InMutatedReference(fixture + ".xlsx", part, document =>
        {
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            switch (fixture)
            {
                case "typed":
                    document.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "B1").Element(s + "v")?.SetValue("99");
                    break;
                case "formula":
                    document.Descendants(s + "f").Single().Value = "SUM(A1:A1)";
                    break;
                case "date-style":
                    foreach (var format in document.Descendants(s + "numFmt"))
                    {
                        format.SetAttributeValue("formatCode", "0.00");
                    }
                    break;
                case "whitespace":
                    foreach (var text in document.Descendants(s + "t"))
                    {
                        text.Value = text.Value.Replace(" a  b ", "a b", StringComparison.Ordinal);
                    }
                    break;
                case "merge":
                    document.Descendants(s + "mergeCell").Single().SetAttributeValue("ref", "A1:C1");
                    break;
            }
        }, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Contains(finding, ContentExpectations.Check(path, Path.Combine(Root, "expectations.json"), fixture));
            Assert.False(PackageComparison.Compare(Path.Combine(Root, "reference", fixture + ".xlsx"), path).NormalizedEqual);
        });
    }

    [Fact]
    public void BrokenTargetFailsOpcValidation()
    {
        InMutatedReference("typed.xlsx", "xl/_rels/workbook.xml.rels", document =>
        {
            document.Descendants().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/worksheet", StringComparison.Ordinal) == true)
                .SetAttributeValue("Target", "worksheets/missing.xml");
        }, path => Assert.Contains(TargetValidation.Validate(path), e => e.StartsWith("Missing internal target:", StringComparison.Ordinal)));
    }

    private static void InMutatedReference(string name, string part, Action<XDocument> mutate, Action<string> check)
    {
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-mutation-" + Guid.NewGuid().ToString("N") + Path.GetExtension(name));
        File.Copy(Path.Combine(Root, "reference", name), path);
        try
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry(part) ?? throw new InvalidDataException("Missing control part.");
                XDocument document;
                using (var stream = entry.Open()) { document = XDocument.Load(stream, LoadOptions.PreserveWhitespace); }
                mutate(document);
                entry.Delete();
                using var output = zip.CreateEntry(part).Open();
                document.Save(output, SaveOptions.DisableFormatting);
            }
            check(path);
        }
        finally { File.Delete(path); }
    }
}

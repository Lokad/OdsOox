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

    [Theory]
    [InlineData("row-height", "0pt", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidContent)]
    [InlineData("row-height", "0.02pt", ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit)]
    [InlineData("row-height", "1584.05pt", ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit)]
    [InlineData("min-row-height", "1584.05pt", ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit)]
    public async Task UnrepresentableTableRowHeightsFailUnderBothPolicies(string attribute, string value,
        ConversionFailure failure, ConversionDiagnosticCode diagnostic)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var source = RowSizedTable(attribute, value, "");
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, policy, sink));
            Assert.Equal(failure, error.Failure);
            Assert.Equal(diagnostic, Assert.Single(sink.Diagnostics).Code);
        }
    }

    [Theory]
    [InlineData("row-height", "0.05pt", "", "1", "exact")]
    [InlineData("row-height", "1584pt", "", "31680", "exact")]
    [InlineData("min-row-height", "0pt", "", "0", "atLeast")]
    [InlineData("row-height", "1584.05pt", " style:use-optimal-row-height=\"1\"", null, null)]
    public async Task EffectiveRowHeightUsesWordBoundsAndDiscardsUnusedOptimalCache(string attribute, string value,
        string optimal, string? twips, string? rule)
    {
        using var source = RowSizedTable(attribute, value, optimal);
        var bytes = await ConvertBytes(source);
        using var package = new ZipArchive(new MemoryStream(bytes));
        var height = Read(package, "word/document.xml").Descendants(W + "trHeight").SingleOrDefault();
        Assert.Equal(twips, (string?)height?.Attribute(W + "val"));
        Assert.Equal(rule, (string?)height?.Attribute(W + "hRule"));
    }

    private static MemoryStream RowSizedTable(string attribute, string value, string optimal)
        => Package("<table:table><table:table-column/><table:table-row table:style-name=\"Sized\"><table:table-cell><text:p>Text</text:p></table:table-cell></table:table-row></table:table>",
            $"<style:style style:name=\"Sized\" style:family=\"table-row\"><style:table-row-properties style:{attribute}=\"{value}\"{optimal}/></style:style>", "");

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

public sealed class TableRowHeightFixture() : SemanticFeatureFixture("table-row-heights.odt.xml",
    "features/table-row-heights-expectations.json", ["content", "row-heights"]);

public sealed class TableRowHeightIntentTests(TableRowHeightFixture fixture) : IClassFixture<TableRowHeightFixture>
{
    [Theory]
    [InlineData(true, "row-heights", "content")]
    [InlineData(false, "content", "row-heights")]
    public Task RowSizingAndAuthoredTextHaveIndependentChecks(bool changeHeight, string affected, string unaffected)
        => fixture.WithCopyAsync((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string main = "word/document.xml";
                var document = Read(zip, main);
                if (changeHeight)
                { document.Descendants(W + "trHeight").First().SetAttributeValue(W + "hRule", "atLeast"); }
                else { document.Descendants(W + "t").First().Value = "Replaced row content"; }
                NativeDocumentMutation.RedirectRelatedPart(zip, "", main, "word/selected.xml", "officeDocument", document);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.CheckNative(path, expectations, affected));
            Assert.Empty(ContentExpectations.CheckNative(path, expectations, unaffected));
        });
}

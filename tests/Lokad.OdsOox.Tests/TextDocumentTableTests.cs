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

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public async Task VerticalWritingRemainsEditableOnlyForDirectFixedBodyCells(
        bool direct, bool fixedRow, bool absoluteGrid, bool native)
    {
        const string properties = """
            <style:table-cell-properties style:vertical-align="top" fo:padding-left="14pt"
                fo:padding-right="8pt" fo:padding-top="5pt" fo:padding-bottom="11pt"
                fo:border="0.5pt solid #1265a0" style:writing-mode="tb-rl"/>
            """;
        var cell = direct ? """<style:style style:name="V" style:family="table-cell">""" + properties + "</style:style>"
            : """<style:style style:name="V" style:family="table-cell" style:parent-style-name="Parent"/>""";
        var named = direct ? "" : """<office:styles><style:style style:name="Parent" style:family="table-cell">"""
            + properties + "</style:style></office:styles>";
        var tableWidth = absoluteGrid ? "style:width=\"300pt\"" : "style:rel-width=\"80%\"";
        var rowHeight = fixedRow ? "style:row-height=\"79pt\"" : "style:min-row-height=\"79pt\"";
        using var source = Package("""
            <text:p>Lead</text:p>
            <table:table table:style-name="T">
                <table:table-column table:style-name="C" table:number-columns-repeated="2"/>
                <table:table-row table:style-name="R">
                    <table:table-cell table:style-name="V"><text:p>日本語AB<text:line-break/>文書</text:p></table:table-cell>
                    <table:table-cell><text:p>Neighbor</text:p></table:table-cell>
                </table:table-row>
            </table:table>
            <text:p>Tail</text:p>
            """, $"""
            <style:style style:name="T" style:family="table"><style:table-properties {tableWidth}
                table:align="left" table:border-model="collapsing"/></style:style>
            <style:style style:name="C" style:family="table-column"><style:table-column-properties style:column-width="150pt"/></style:style>
            <style:style style:name="R" style:family="table-row"><style:table-row-properties {rowHeight}/></style:style>
            {cell}
            """, named);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, lossy);
        var warning = Assert.Single(lossy.Diagnostics);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, warning.Code);
        Assert.Equal(direct ? "content.xml" : "styles.xml", warning.Part);
        Assert.Equal(warning.Message, Assert.Single(strict.Diagnostics).Message);
        using var output = new ZipArchive(new MemoryStream(bytes));
        var document = Read(output, "word/document.xml");
        var cells = document.Descendants(W + "tc").ToArray();
        Assert.Equal(2, cells.Length);
        Assert.Equal(native ? "tbRlV" : null, Val(cells[0].Element(W + "tcPr"), "textDirection"));
        Assert.Null(Val(cells[1].Element(W + "tcPr"), "textDirection"));
        Assert.Equal("280", (string?)cells[0].Descendants(W + "left").Last().Attribute(W + "w"));
        Assert.Equal("1265A0", (string?)cells[0].Descendants(W + "tcBorders").Single().Element(W + "top")?.Attribute(W + "color"));
        Assert.Equal("1580", Val(document.Descendants(W + "trPr").Single(), "trHeight"));
        Assert.Single(cells[0].Descendants(W + "br"));
        Assert.Equal(new[] { "Lead", "日本語AB", "文書", "Neighbor", "Tail" }, document.Descendants(W + "t").Select(t => t.Value));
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

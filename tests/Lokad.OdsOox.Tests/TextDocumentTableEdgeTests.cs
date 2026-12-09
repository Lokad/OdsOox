using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TableMutationFixture() : SemanticFeatureFixture("tables.odt.xml", "expectations.json", ["tables"]);

public sealed class TextDocumentTableEdgeTests(TableMutationFixture fixture) : IClassFixture<TableMutationFixture>
{
    internal const string Column = "<table:table-column/>";
    internal const string Cell = "<table:table-cell><text:p>x</text:p></table:table-cell>";
    internal static string Table(string rows) => "<table:table>" + Column + rows + "</table:table>";

    [Theory]
    [InlineData("<table:covered-table-cell/>")]
    [InlineData("<table:table-cell table:number-columns-spanned=\"2\"/>")]
    [InlineData("<table:table-cell table:number-rows-spanned=\"2\"/>")]
    [InlineData("<table:table-cell table:number-columns-repeated=\"0\"/>")]
    [InlineData("<table:table-cell table:number-columns-repeated=\"-1\"/>")]
    [InlineData("<table:table-cell table:number-columns-repeated=\"2\"/>")]
    public async Task InvalidCoverageAndCountsFailWithoutLeaking(string cells)
    {
        using var source = Package(Table("<table:table-row>" + cells + "</table:table-row>"), "", "");
        await Reject(source, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("<table:table-column table:number-columns-repeated=\"64\"/>", "<table:table-row/>", ConversionFailure.UnsupportedInput)]
    [InlineData("", "<table:table-row/>", ConversionFailure.InvalidInput)]
    [InlineData(Column, "<table:table-row table:number-rows-repeated=\"4294967296\"/>", ConversionFailure.UnsupportedInput)]
    [InlineData(Column, "<table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-rows-spanned=\"2\"/></table:table-row>", ConversionFailure.InvalidInput)]
    [InlineData(Column, "<table:table-row><table:table-cell table:number-rows-spanned=\"2\"/></table:table-row><table:table-row/>", ConversionFailure.InvalidInput)]
    [InlineData(Column, "<table:table-row><table:table-cell table:number-rows-spanned=\"2\"/></table:table-row><table:table-row><table:table-cell/></table:table-row>", ConversionFailure.InvalidInput)]
    public async Task TableBoundsAndVerticalTopologyAreExplicit(string columns, string rows, ConversionFailure failure)
    {
        using var source = Package("<table:table>" + columns + rows + "</table:table>", "", "");
        await Reject(source, failure);
    }

    [Theory]
    [InlineData("<table:covered-table-cell><text:p>lost</text:p></table:covered-table-cell>")]
    [InlineData("<table:covered-table-cell table:style-name=\"S\"/>")]
    public async Task CoveredCellContentOrStylingRequiresExplicitLossPermission(string covered)
    {
        using var source = Package("<table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row><table:table-cell table:number-columns-spanned=\"2\"><text:p>kept</text:p></table:table-cell>" + covered + "</table:table-row></table:table>", "", "");
        await Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Lossy(source, sink);
        Assert.NotEmpty(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal("kept", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
    }

    [Fact]
    public async Task NoncontiguousHeaderGroupsRequireExplicitLossPermission()
    {
        using var source = Package(Table("<table:table-row>" + Cell + "</table:table-row><table:table-row-group><table:table-header-rows><table:table-row>" + Cell + "</table:table-row></table:table-header-rows></table:table-row-group>"), "", "");
        await Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Lossy(source, sink);
        Assert.Single(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Empty(Read(zip, "word/document.xml").Descendants(W + "tblHeader"));
    }

    [Fact]
    public async Task RepeatedIdentitiesWarnAndContinuationUsesTheFirstCopy()
    {
        using var source = Package(Table("<table:table-row table:number-rows-repeated=\"2\"><table:table-cell><text:list xml:id=\"a\" text:style-name=\"N\"><text:list-item><text:p>one</text:p></text:list-item></text:list></table:table-cell></table:table-row>")
            + "<text:list text:style-name=\"N\" text:continue-list=\"a\"><text:list-item><text:p>end</text:p></text:list-item></text:list>", TextDocumentListTests.Numbers, "");
        await Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Lossy(source, sink);
        Assert.Single(sink.Diagnostics);
        await WithTarget(bytes, path => Assert.Equal(new[] { "1.", "1.", "2." }, DocumentNumbering.Labels(path)));
    }

    [Fact]
    public async Task CellPropertiesCascadeBeforeExplicitParagraphFormatting()
    {
        using var source = Package(Table("<table:table-row table:default-cell-style-name=\"Row\"><table:table-cell table:style-name=\"Own\"><text:p text:style-name=\"P\">one</text:p></table:table-cell></table:table-row>"
            + "<table:table-row table:default-cell-style-name=\"Row\">" + Cell + "</table:table-row><table:table-row>" + Cell + "</table:table-row>").Replace(Column, "<table:table-column table:default-cell-style-name=\"Col\"/>", StringComparison.Ordinal), """
            <style:style style:name="Own" style:family="table-cell" style:parent-style-name="Base"><style:table-cell-properties fo:background-color="#ffffff"/><style:text-properties fo:font-size="14pt"/></style:style>
            <style:style style:name="P" style:family="paragraph"><style:text-properties fo:font-weight="normal"/></style:style>
            """, """
            <office:styles>
              <style:default-style style:family="table-cell"><style:text-properties fo:font-size="8pt" fo:color="#111111"/></style:default-style>
              <style:style style:name="Col" style:family="table-cell"><style:text-properties fo:font-size="9pt" fo:font-style="italic"/></style:style>
              <style:style style:name="Row" style:family="table-cell"><style:text-properties fo:font-size="10pt" fo:color="#222222"/></style:style>
              <style:style style:name="Base" style:family="table-cell"><style:text-properties fo:font-weight="bold"/></style:style>
            </office:styles>
            """);
        var bytes = await ConvertBytes(source);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var cells = Read(zip, "word/document.xml").Descendants(W + "tc").ToArray();
        var properties = cells[0].Descendants(W + "rPr").Last();
        Assert.Equal("28", Value(properties, "sz"));
        Assert.Equal("222222", Value(properties, "color"));
        Assert.Equal("0", Value(properties, "b"));
        Assert.Equal("1", Value(properties, "i"));
        var row = cells[1].Descendants(W + "rPr").Last();
        Assert.Equal("20", Value(row, "sz"));
        Assert.Equal("222222", Value(row, "color"));
        Assert.Equal("1", Value(row, "i"));
        var column = cells[2].Descendants(W + "rPr").Last();
        Assert.Equal("18", Value(column, "sz"));
        Assert.Equal("111111", Value(column, "color"));
        Assert.Equal("1", Value(column, "i"));
    }

    [Fact]
    public async Task RelativeColumnsResolveAgainstPhysicalTableWidth()
    {
        using var source = Package("<table:table table:style-name=\"T\"><table:table-column table:style-name=\"A\"/><table:table-column table:style-name=\"B\"/><table:table-row>" + Cell + Cell + "</table:table-row></table:table>", """
            <style:style style:name="T" style:family="table"><style:table-properties style:width="90pt"/></style:style>
            <style:style style:name="A" style:family="table-column"><style:table-column-properties style:rel-column-width="1*"/></style:style>
            <style:style style:name="B" style:family="table-column"><style:table-column-properties style:rel-column-width="2*"/></style:style>
            """, "");
        var bytes = await ConvertBytes(source);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal(new[] { "600", "1200" }, Read(zip, "word/document.xml").Descendants(W + "gridCol").Select(c => (string?)c.Attribute(W + "w")));
    }

    [Theory]
    [InlineData("A", "A")]
    [InlineData("A", "missing")]
    public async Task CyclesAndMissingNamedParentsAreInvalid(string name, string parent)
    {
        using var source = Package("<text:p/>", "", "<office:styles><style:style style:family=\"table-cell\" style:name=\"" + name + "\" style:parent-style-name=\"" + parent + "\"/></office:styles>");
        await Reject(source, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("gridSpan", "1")]
    [InlineData("vMerge", "continue")]
    [InlineData("gridCol", "801")]
    [InlineData("t", "changed")]
    public Task IndependentExpectationsRejectSchemaValidTableMutations(string element, string value)
        => fixture.WithCopyAsync((path, expected) =>
        {
            IReadOnlyList<string> diagnostics;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "word/document.xml";
                var document = Read(zip, part);
                var table = document.Descendants(W + "tbl").Single(t =>
                    (string?)t.Element(W + "tblPr")?.Element(W + "tblCaption")?.Attribute(W + "val") == "Data");
                var rows = table.Elements(W + "tr").ToArray();
                var firstMerged = rows[1].Elements(W + "tc").First().Element(W + "tcPr");
                switch (element)
                {
                    case "gridSpan":
                        Change(firstMerged?.Element(W + element), "val", "2");
                        diagnostics = ["Data row 1: grid span/column differs.", "Data row 1: grid span/column differs.",
                                       "Data row 1: row coverage differs from grid."];
                        break;
                    case "vMerge":
                        Change(firstMerged?.Element(W + element), "val", "restart");
                        diagnostics = ["Data row 1: vertical merge differs."];
                        break;
                    case "gridCol":
                        Change(table.Element(W + "tblGrid")?.Elements(W + element).First(), "w", "800");
                        diagnostics = ["Data: grid widths differ."];
                        break;
                    case "t":
                        var text = rows[0].Elements(W + "tc").First().Descendants(W + "t").Single();
                        Assert.Equal("H1", text.Value);
                        text.Value = value;
                        diagnostics = ["Paragraph text/order/whitespace differs.", "Data row 0: cell text differs."];
                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(element));
                }
                (zip.GetEntry(part) ?? throw new InvalidDataException()).Delete();
                using var entry = zip.CreateEntry(part).Open();
                document.Save(entry);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Equal(diagnostics, ContentExpectations.Check(path, expected, "tables"));

            void Change(XElement? node, string attribute, string original)
            {
                Assert.NotNull(node);
                Assert.Equal(original, (string?)node.Attribute(W + attribute));
                node.SetAttributeValue(W + attribute, value);
            }
        });

    internal static async Task Reject(Stream source, ConversionFailure failure)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, output, budget, new DiagnosticSink(), CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    private static string? Value(XElement element, string name) => (string?)element.Element(W + name)?.Attribute(W + "val");
    private static async Task<byte[]> Lossy(Stream source, DiagnosticSink sink)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        return output.ToArray();
    }
    private static async Task WithTarget(byte[] bytes, Action<string> action)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); action(path); }
        finally { File.Delete(path); }
    }
}

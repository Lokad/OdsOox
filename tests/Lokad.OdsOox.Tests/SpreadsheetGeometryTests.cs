using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetGeometryTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public async Task VerticalHorizontalAndRepeatedMergesRetainCoveredValuesAndFollowingCoordinates()
    {
        await WithOutput("""
            <table:table table:name="Merges"><table:table-row>
            <table:table-cell office:value-type="string" table:number-columns-spanned="2" table:number-rows-spanned="3"><text:p>anchor</text:p></table:table-cell>
            <table:covered-table-cell office:value-type="float" office:value="99"/>
            <table:table-cell office:value-type="boolean" office:boolean-value="true"/>
            </table:table-row><table:table-row>
            <table:covered-table-cell table:number-columns-repeated="2"/>
            <table:table-cell table:number-columns-spanned="2"/><table:covered-table-cell/>
            </table:table-row><table:table-row>
            <table:covered-table-cell table:number-columns-repeated="2"/>
            </table:table-row><table:table-row table:number-rows-repeated="2">
            <table:table-cell table:number-columns-spanned="2" office:value-type="string"><text:p>repeat</text:p></table:table-cell><table:covered-table-cell/>
            </table:table-row><table:table-row><table:table-cell office:value-type="string"><text:p>after</text:p></table:table-cell></table:table-row></table:table>
            """, zip =>
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            Assert.Equal(new[] { "A1:B3", "C2:D2", "A4:B4", "A5:B5" }, sheet.Descendants(Main + "mergeCell").Select(c => (string?)c.Attribute("ref")));
            var cells = sheet.Descendants(Main + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
            Assert.Equal("99", cells["B1"].Element(Main + "v")?.Value);
            Assert.Equal("1", cells["C1"].Element(Main + "v")?.Value);
            Assert.Equal("after", cells["A6"].Descendants(Main + "t").Single().Value);
        });
    }

    [Fact]
    public async Task AdjacentMergeIntervalsMatchAnIndependentSmallGrid()
    {
        const int height = 24;
        const int width = 8;
        var occupied = new bool[height, width];
        var expected = new List<string>();
        var rows = new StringBuilder();
        var random = new Random(1729);
        for (var row = 0; row < height; row++)
        {
            rows.Append("<table:table-row>");
            for (var column = 0; column < width; column++)
            {
                if (occupied[row, column]) { rows.Append("<table:covered-table-cell/>"); continue; }
                var spanColumns = random.Next(1, Math.Min(4, width - column) + 1);
                var spanRows = random.Next(1, Math.Min(4, height - row) + 1);
                var available = true;
                for (var r = row; r < row + spanRows; r++)
                {
                    for (var c = column; c < column + spanColumns; c++) { available &= !occupied[r, c]; }
                }
                if (!available) { spanRows = spanColumns = 1; }
                rows.Append("<table:table-cell table:number-columns-spanned=\"").Append(spanColumns)
                    .Append("\" table:number-rows-spanned=\"").Append(spanRows).Append("\"/>");
                if (spanRows == 1 && spanColumns == 1) { continue; }
                expected.Add($"{(char)('A' + column)}{row + 1}:{(char)('A' + column + spanColumns - 1)}{row + spanRows}");
                for (var r = row; r < row + spanRows; r++)
                {
                    for (var c = column; c < column + spanColumns; c++) { occupied[r, c] = true; }
                }
            }
            rows.Append("</table:table-row>");
        }
        Assert.True(expected.Count > 10);
        await WithOutput("<table:table table:name=\"Grid\">" + rows + "</table:table>", zip =>
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            Assert.Equal(expected, sheet.Descendants(Main + "mergeCell").Select(c => (string?)c.Attribute("ref")));
        });
    }

    [Fact]
    public async Task HiddenRangesAndPrintTitlesRetainBlankRowsAndQuoteSheetNames()
    {
        await WithOutput("""
            <table:table table:name="O'Brien">
            <table:table-header-columns><table:table-column table:number-columns-repeated="2" table:visibility="collapse"/></table:table-header-columns>
            <table:table-columns><table:table-column table:visibility="collapse"/><table:table-column/></table:table-columns>
            <table:table-header-rows><table:table-row table:number-rows-repeated="2" table:visibility="collapse"/></table:table-header-rows>
            <table:table-rows><table:table-row><table:table-cell office:value-type="string"><text:p>body</text:p></table:table-cell></table:table-row></table:table-rows>
            </table:table><table:table table:name="Other"><table:table-header-rows><table:table-row/></table:table-header-rows></table:table>
            """, zip =>
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var columns = Assert.Single(sheet.Descendants(Main + "col"));
            Assert.Equal("1", (string?)columns.Attribute("min"));
            Assert.Equal("3", (string?)columns.Attribute("max"));
            Assert.Equal("1", (string?)columns.Attribute("hidden"));
            var rows = sheet.Descendants(Main + "row").ToArray();
            Assert.Equal(3, rows.Length);
            Assert.Equal(new[] { "1", "1", null }, rows.Select(r => (string?)r.Attribute("hidden")));
            Assert.Equal("A3", (string?)rows[2].Element(Main + "c")?.Attribute("r"));
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var names = workbook.Descendants(Main + "definedName").ToArray();
            Assert.Equal(new[] { "0", "1" }, names.Select(n => (string?)n.Attribute("localSheetId")));
            Assert.All(names, n => Assert.Equal("_xlnm.Print_Titles", (string?)n.Attribute("name")));
            Assert.Equal("'O''Brien'!$1:$2,'O''Brien'!$A:$B", names[0].Value);
            Assert.Equal("'Other'!$1:$1", names[1].Value);
        });
    }

    [Fact]
    public async Task PrintTitleReferencesPreserveLiteralOoxmlEscapePatterns()
    {
        await WithOutput("<table:table table:name=\"_x0041_\"><table:table-header-rows><table:table-row/></table:table-header-rows></table:table>", zip =>
        {
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.Equal("_x0041_", XmlConvert.DecodeName((string?)Assert.Single(workbook.Descendants(Main + "sheet")).Attribute("name")));
            Assert.Equal("'_x0041_'!$1:$1", XmlConvert.DecodeName(Assert.Single(workbook.Descendants(Main + "definedName")).Value));
        });
    }

    [Fact]
    public async Task HugeBlankRangesAndWideBlankMergesDoNotExpandIntoCells()
    {
        await WithOutput("""
            <table:table table:name="Sparse"><table:table-row table:number-rows-repeated="1048575"><table:table-cell table:number-columns-repeated="16384"/></table:table-row>
            <table:table-row><table:table-cell table:number-columns-spanned="16384"/><table:covered-table-cell table:number-columns-repeated="16383"/></table:table-row></table:table>
            """, zip =>
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            Assert.Empty(sheet.Descendants(Main + "row"));
            Assert.Equal("A1048576:XFD1048576", (string?)Assert.Single(sheet.Descendants(Main + "mergeCell")).Attribute("ref"));
            Assert.True(zip.Entries.Sum(e => e.Length) < 5000);
        });
    }

    [Theory]
    [InlineData("<table:table-row><table:covered-table-cell/></table:table-row>")]
    [InlineData("<table:table-row><table:table-cell table:number-columns-spanned=\"2\"/></table:table-row>")]
    [InlineData("<table:table-row><table:table-cell table:number-columns-spanned=\"2\"/><table:table-cell/></table:table-row>")]
    [InlineData("<table:table-row><table:table-cell table:number-columns-spanned=\"2\" table:number-columns-repeated=\"2\"/><table:covered-table-cell/></table:table-row>")]
    [InlineData("<table:table-row><table:table-cell table:number-rows-spanned=\"2\"/></table:table-row>")]
    [InlineData("<table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-rows-spanned=\"2\"/></table:table-row>")]
    [InlineData("<table:table-row><table:table-cell table:number-rows-spanned=\"2\"/></table:table-row><table:table-row><table:table-cell/></table:table-row>")]
    [InlineData("<table:table-row><table:table-cell table:number-columns-spanned=\"2\"/><table:covered-table-cell/></table:table-row><table:table-row><table:covered-table-cell/></table:table-row>")]
    public async Task InvalidMergeTopologyFailsInBothPolicies(string rows)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetConversionTests.Package("<table:table table:name=\"Invalid\">" + rows + "</table:table>");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget,
                new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task SpanBoundsAreCheckedAtTheActualAnchor()
    {
        using var input = SpreadsheetConversionTests.Package("<table:table table:name=\"Bounds\"><table:table-row><table:table-cell table:number-columns-repeated=\"16383\"/><table:table-cell table:number-columns-spanned=\"2\"/></table:table-row></table:table>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal("XFD1", error.Diagnostic.Cell);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task NonrepresentablePrintTitlesAndFilterReasonsRemainDiagnosed()
    {
        const string tables = """
            <table:table table:name="Losses"><table:table-header-rows><table:table-row/></table:table-header-rows>
            <table:table-row table:visibility="filter"><table:table-cell office:value-type="string"><text:p>filtered</text:p></table:table-cell></table:table-row>
            <table:table-header-rows><table:table-row><table:table-cell office:value-type="string"><text:p>second title</text:p></table:table-cell></table:table-row></table:table-header-rows></table:table>
            """;
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var strict = SpreadsheetConversionTests.Package(tables);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(strict, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        using var input = SpreadsheetConversionTests.Package(tables);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
        Assert.Equal(new[] { "filtered", "second title" }, sheet.Descendants(Main + "t").Select(t => t.Value));
        Assert.Equal("1", (string?)Assert.Single(sheet.Descendants(Main + "row"), r => (string?)r.Attribute("r") == "2").Attribute("hidden"));
        var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
        Assert.Equal("'Losses'!$1:$1", Assert.Single(workbook.Descendants(Main + "definedName")).Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("true", null)]
    [InlineData("false", "1")]
    public async Task RowOutlinesRetainDetailReferencesAndKeepTheirVisibility(string displayed, string? hidden)
    {
        using var source = SpreadsheetConversionTests.Package($"""
            <table:table table:name="Details" table:print-ranges="Details.A1:Details.A4">
              <table:table-column/>
              <table:table-header-rows><table:table-row><table:table-cell office:value-type="string"><text:p>Item</text:p></table:table-cell></table:table-row></table:table-header-rows>
              <table:table-row-group table:display="{displayed}">
                <table:table-row><table:table-cell office:value-type="float" office:value="3"/></table:table-row>
                <table:table-row-group>
                  <table:table-row><table:table-cell office:value-type="float" office:value="4"/></table:table-row>
                </table:table-row-group>
              </table:table-row-group>
              <table:table-row><table:table-cell xmlns:of="urn:oasis:names:tc:opendocument:xmlns:of:1.2" table:formula="of:=SUM([.A2:.A3])" office:value-type="float" office:value="7"/></table:table-row>
            </table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic => Assert.Contains("Row outlines retain grouped cells", diagnostic.Message, StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
        var rows = sheet.Descendants(Main + "row").ToArray();
        Assert.Equal(new[] { "1", "2", "3", "4" }, rows.Select(row => (string?)row.Attribute("r")));
        Assert.Equal(new[] { null, "1", "2", null }, rows.Select(row => (string?)row.Attribute("outlineLevel")));
        Assert.Equal(new[] { null, hidden, hidden, null }, rows.Select(row => (string?)row.Attribute("hidden")));
        Assert.Equal(new[] { "3", "4", "7" }, rows.Skip(1).Select(row => row.Element(Main + "c")?.Element(Main + "v")?.Value));
        Assert.Equal("SUM(A2:A3)", rows[^1].Descendants(Main + "f").Single().Value);
        var named = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(Main + "definedName").ToArray();
        Assert.Equal(new[] { "'Details'!$1:$1", "'Details'!$A$1:$A$4" }, named.Select(n => n.Value));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task RepeatedBlankRowsKeepTheirOutlineAndExplicitHeight()
    {
        using var source = SpreadsheetStyleTests.Package("", """
            <office:automatic-styles>
              <style:style style:name="Height" style:family="table-row"><style:table-row-properties style:row-height="0.2in"/></style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Blank">
              <table:table-row-group>
                <table:table-row table:style-name="Height" table:number-rows-repeated="65"/>
              </table:table-row-group>
            </table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("Row outlines retain grouped cells", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
        var rows = sheet.Descendants(Main + "row").ToArray();
        Assert.Equal(65, rows.Length);
        Assert.All(rows, row =>
        {
            Assert.Equal("1", (string?)row.Attribute("outlineLevel"));
            Assert.Equal(14.4, (double?)row.Attribute("ht"));
            Assert.Empty(row.Elements());
        });
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ColumnOutlineRetainsItsColumnsAndFollowingPrintTitleCoordinates()
    {
        using var source = SpreadsheetConversionTests.Package("""
            <table:table table:name="Details">
              <table:table-column-group table:display="false"><table:table-column table:number-columns-repeated="2"/></table:table-column-group>
              <table:table-header-columns><table:table-column/></table:table-header-columns>
              <table:table-row><table:table-cell table:number-columns-repeated="3" office:value-type="float" office:value="1"/></table:table-row>
            </table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("Column outline controls are omitted", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
        var column = Assert.Single(sheet.Descendants(Main + "col"));
        Assert.Equal("1", (string?)column.Attribute("min"));
        Assert.Equal("2", (string?)column.Attribute("max"));
        Assert.Equal("1", (string?)column.Attribute("hidden"));
        var named = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(Main + "definedName"));
        Assert.Equal("'Details'!$C:$C", named.Value);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task GeometryGrowthRefusalAndCancellationReleaseAllStorage()
    {
        var rows = string.Concat(Enumerable.Repeat("<table:table-row><table:table-cell table:number-columns-spanned=\"2\"/><table:covered-table-cell/></table:table-row>", 20));
        var tables = "<table:table table:name=\"Growth\"><table:table-column table:visibility=\"collapse\"/>" + rows + "</table:table>";
        using var initial = SpreadsheetConversionTests.Package(tables);
        var bytes = initial.ToArray();
        await ConversionAdmissionAssertions.SweepAsync(bytes, SpreadsheetConversionTests.Convert, long.MaxValue);
    }

    private static async Task WithOutput(string tables, Action<ZipArchive> verify)
    {
        using var input = SpreadsheetConversionTests.Package(tables);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true)) { verify(zip); }
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-geometry-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            Assert.Empty(TargetValidation.Validate(path));
        }
        finally { File.Delete(path); }
    }
}

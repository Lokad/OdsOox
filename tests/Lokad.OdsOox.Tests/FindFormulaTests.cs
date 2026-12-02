using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class FindFormulaTests
{
    [Fact]
    public async Task PreservesLiveNeedleTextAndStartWithUnicodePositions()
    {
        using var input = Input("FIND([.D1];[.E1];[.F1])+2");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var spreadsheet = SpreadsheetPrintTests.S;
            var expression = Assert.IsType<XElement>(cell.Element(spreadsheet + "f")).Value;
            Assert.Contains("D1", expression, StringComparison.Ordinal);
            Assert.Contains("E1", expression, StringComparison.Ordinal);
            Assert.Contains("F1", expression, StringComparison.Ordinal);
            Assert.Contains("FIND(", expression, StringComparison.Ordinal);
            Assert.Contains("MID(", expression, StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn.SCAN(", expression, StringComparison.Ordinal);
            Assert.Contains("#VALUE!", expression, StringComparison.Ordinal);
            Assert.EndsWith("+2", expression, StringComparison.Ordinal);
            Assert.Equal("42", cell.Element(spreadsheet + "v")?.Value);
            XNamespace compatibility = "http://schemas.microsoft.com/office/spreadsheetml/2024/workbookCompatibilityVersion";
            var version = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(compatibility + "version"));
            Assert.Equal("2", (string?)version.Attribute("setVersion"));
        });
    }

    [Theory]
    [InlineData("FIND([.D1];[.E1];[.F1])", true, true)]
    [InlineData("FIND(\"b\";\"😀b\";3)", true, true)]
    [InlineData("FIND(\"b\";\"ab\";[.F1])", false, false)]
    [InlineData("FIND([.D1];[.E1])", true, false)]
    [InlineData("FIND([.D1];[.E1];1)", true, false)]
    [InlineData("FIND([.D1];[.E1];1.9)", true, false)]
    [InlineData("FIND(\"b\";\"😀b\")", true, false)]
    [InlineData("FIND(\"b\";\"ab\")", false, false)]
    [InlineData("FIND([.D1];[.E1];)", false, false)]
    [InlineData("IFERROR(FIND([.D1];[.E1]);-1)", true, false)]
    [InlineData("IFERROR(FIND([.D1];[.E1];[.F1]);-1)", true, true)]
    [InlineData("IFERROR(FIND([.D1];[.E1];[.F1]);[.G1])", false, false)]
    [InlineData("IFERROR(FIND([.D1];[.E1];[.F1]+0);-1)", false, false)]
    [InlineData("IFERROR(FIND([.D1];[.E1];[.F1]);-1)+2", false, false)]
    [InlineData("IFNA(FIND([.D1];[.E1];[.F1]);-1)", false, false)]
    [InlineData("IFERROR(FIND([.D1];[.E1]);[.F1])", false, false)]
    [InlineData("IFERROR([.F1];FIND([.D1];[.E1]))", false, false)]
    [InlineData("IFERROR(FIND([.D1];[.E1];1);-1)", false, false)]
    [InlineData("IFERROR(FIND([.D1];[.E1])+2;-1)", false, false)]
    [InlineData("IFERROR(FIND([.D1];[.E1]);-1)+2", false, false)]
    public async Task TranslatesUtf16PositionsOnlyInTheQualifiedScalarShape(string formula, bool correctsResult, bool correctsStart)
    {
        using var input = Input(formula);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var expression = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.Equal(correctsResult, expression.Contains("LEN(_xlfn.UNICHAR(128512))=2", StringComparison.Ordinal));
            Assert.Equal(correctsStart, expression.Contains("_xlfn.SCAN(", StringComparison.Ordinal));
            Assert.Equal(correctsResult, expression.Contains("SUMPRODUCT(--(IFERROR(_xlfn.UNICODE(MID(", StringComparison.Ordinal));
            Assert.Equal(correctsResult && !correctsStart, expression.Contains("_xlpm.findDefault.found", StringComparison.Ordinal));
            Assert.Equal("42", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Fact]
    public async Task PreservesAnAuthoredFindArrayAndItsValueCells()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Array">
              <table:table-row>
                <table:table-cell table:formula="of:=FIND([.B1:.B2];&quot;x1b&quot;)"
                  table:number-matrix-columns-spanned="1" table:number-matrix-rows-spanned="2"
                  office:value-type="float" office:value="2"/>
                <table:table-cell office:value-type="boolean" office:boolean-value="true"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="3"/>
                <table:table-cell office:value-type="string" office:string-value="b"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cells = SpreadsheetFormulaTests.Cells(zip);
            var spreadsheet = SpreadsheetPrintTests.S;
            var anchor = Assert.IsType<XElement>(cells.Single(cell => cell.Attribute("r")?.Value == "A1").Element(spreadsheet + "f"));
            Assert.Equal("array", anchor.Attribute("t")?.Value);
            Assert.Equal("A1:A2", anchor.Attribute("ref")?.Value);
            Assert.Contains("ISLOGICAL(", anchor.Value, StringComparison.Ordinal);
            Assert.Contains("B1:B2", anchor.Value, StringComparison.Ordinal);
            var value = cells.Single(cell => cell.Attribute("r")?.Value == "A2");
            Assert.Null(value.Element(spreadsheet + "f"));
            Assert.Equal("3", value.Element(spreadsheet + "v")?.Value);
        });
    }

    [Fact]
    public async Task KeepsLiteralBracketsInFindBindings()
    {
        using var input = Input("FIND(\"[\";[.B1]&\"[suffix]\")");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var expression = Assert.IsType<XElement>(Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.Contains("CHAR(91)", expression, StringComparison.Ordinal);
            Assert.Contains("CHAR(93)", expression, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("FIND(\"a\")")]
    [InlineData("FIND(;\"a\")")]
    [InlineData("FIND(\"a\";)")]
    [InlineData("FIND(\"a\";\"a\";1;2)")]
    public async Task RejectsMalformedFindCalls(string formula)
    {
        using var input = Input(formula);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    private static MemoryStream Input(string formula)
        => SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "42"), "");
}

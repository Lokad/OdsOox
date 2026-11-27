using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class AuthoredArrayFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private const string Literal = "office:value-type=\"float\" office:value=\"41\"";
    private const string NumericFormula = "table:formula=\"of:=ABS(-2)\"";
    private const string Matrix2By2 = NumericFormula + " table:number-matrix-columns-spanned=\"2\" table:number-matrix-rows-spanned=\"2\"";

    [Fact]
    public async Task OneCellArrayUsesArraySemanticsWithoutAffectingItsNeighbor()
    {
        const string type = "table:formula=\"of:=TYPE([.G10:.G11])\"";
        using var source = Sheet(Row(Cell(type + " table:number-matrix-columns-spanned=\"1\" table:number-matrix-rows-spanned=\"1\"") + Cell(type)));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var formulas = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").ToArray();
            Assert.Equal(2, formulas.Length);
            Assert.Equal("A1", (string?)formulas[0].Attribute("ref"));
            Assert.Equal("array", (string?)formulas[0].Attribute("t"));
            Assert.DoesNotContain("INDEX(", formulas[0].Value, StringComparison.Ordinal);
            Assert.Null(formulas[1].Attribute("t"));
            Assert.Contains("INDEX(", formulas[1].Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task RectangleKeepsOneAnchorAndEachTypedCache()
    {
        const string matrix = "table:number-matrix-columns-spanned=\"2\" table:number-matrix-rows-spanned=\"2\"";
        using var source = Sheet(Row(Cell(matrix + " table:formula=\"of:={1;TRUE|&quot;word&quot;;0}\" " + Literal)
                                    + Cell("office:value-type=\"boolean\" office:boolean-value=\"true\""))
            + Row(Cell("office:value-type=\"string\" office:string-value=\"word\"") + Cell(Literal)));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").ToArray();
            var formula = Assert.Single(cells.SelectMany(cell => cell.Elements(S + "f")));
            Assert.Equal("A1:B2", (string?)formula.Attribute("ref"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("{1,TRUE;\"word\",0}", formula.Value);
            Assert.Equal(new[] { "A1", "B1", "A2", "B2" }, cells.Select(cell => (string?)cell.Attribute("r")));
            Assert.Equal("b", (string?)cells[1].Attribute("t"));
            Assert.Equal("1", (string?)cells[1].Element(S + "v"));
            Assert.Equal("word", Assert.Single(cells[2].Descendants(S + "t")).Value);
            Assert.Equal("41", (string?)cells[3].Element(S + "v"));
        });
    }

    [Fact]
    public async Task OffsetKeepsTheAuthoredRectangleAndProjectsItsValuesOnce()
    {
        using var source = Sheet(Row(Cell("""
            table:formula="of:=OFFSET([.B1:.B2];0;0)" table:number-matrix-columns-spanned="1"
            table:number-matrix-rows-spanned="2" office:value-type="float" office:value="23"
            """) + Cell("office:value-type=\"boolean\" office:boolean-value=\"true\""))
            + Row(Cell("office:value-type=\"string\" office:string-value=\"cached\"") + Cell(Literal)));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").ToDictionary(cell => (string)cell.Attribute("r")!);
            var formula = Assert.Single(cells.Values.SelectMany(cell => cell.Elements(S + "f")));
            Assert.Equal("A1:A2", (string?)formula.Attribute("ref"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("_xlfn.LET(_xlpm.oa.values,OFFSET(B1:B2,0,0),IF(ISLOGICAL(_xlpm.oa.values),_xlpm.oa.values*1,_xlpm.oa.values))", formula.Value);
            Assert.Equal("23", cells["A1"].Element(S + "v")?.Value);
            Assert.Equal("cached", Assert.Single(cells["A2"].Descendants(S + "t")).Value);
        });
    }

    [Theory]
    [InlineData("COM.MICROSOFT.XLOOKUP(2;[.B5:.B7];[.D5:.F7])", "B5:B7", "D5:F7", 3, 1, "A1:C1", true)]
    [InlineData("COM.MICROSOFT.XLOOKUP(2;[.B5:.D5];[.B6:.D8];;0;-1)", "B5:D5", "B6:D8", 1, 3, "A1:A3", true)]
    [InlineData("IF(TRUE();COM.MICROSOFT.XLOOKUP(2;[.B5];[.C5:.E5]);0)", "B5", "C5:E5", 3, 1, "A1:C1", true)]
    [InlineData("COUNTA(COM.MICROSOFT.XLOOKUP(2;[.B5:.B7];[.D5:.F7]))", "B5:B7", "D5:F7", 1, 1, "A1", false)]
    public async Task LookupRectanglesKeepTheAuthoredSpanAndMaterializeOnlyAtOutput(string source, string search, string result,
        int columns, int rows, string span, bool materialize)
    {
        using var input = Sheet(Row(Cell($"""
            table:formula="of:={source}" table:number-matrix-columns-spanned="{columns}"
            table:number-matrix-rows-spanned="{rows}" office:value-type="float" office:value="23"
            """)));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.Single(cell.Elements(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal(span, (string?)formula.Attribute("ref"));
            Assert.Equal("23", cell.Element(S + "v")?.Value);
            Assert.Contains($",_xlfn.SEQUENCE(ROWS({search}),COLUMNS({search}),1,1),{result})", formula.Value, StringComparison.Ordinal);
            if (materialize)
            {
                Assert.StartsWith("_xlfn.LET(_xlpm.lookup.values,", formula.Value, StringComparison.Ordinal);
                Assert.EndsWith(",IF(ISLOGICAL(_xlpm.lookup.values),--_xlpm.lookup.values,_xlpm.lookup.values))",
                    formula.Value, StringComparison.Ordinal);
            }
            else { Assert.StartsWith("COUNTA(_xlfn.XLOOKUP(", formula.Value, StringComparison.Ordinal); }
        });
    }

    [Theory]
    [InlineData("IF([.D1];COM.MICROSOFT.XLOOKUP(1.5;[.B5:.D5];[.B6:.D8];;-1;-1);FALSE())", 3, 1)]
    [InlineData("COM.MICROSOFT.XMATCH(1.5;[.B5:.D5];-1;-1)", 1, 0)]
    public async Task AuthoredNearestLookupsKeepPositionsAvailableToTheOuterFormula(string source, int rows, int scopes)
    {
        using var input = Sheet(Row(Cell($"""
            table:formula="of:={source}" table:number-matrix-columns-spanned="1"
            table:number-matrix-rows-spanned="{rows}"
            """)));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(S + "f")!.Value;
            Assert.Contains("CHOOSE({1,2},", formula, StringComparison.Ordinal);
            Assert.Equal(scopes + 1, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        });
    }

    [Theory]
    [InlineData("[.B5:.B7]", "[.D5:.F8]")]
    [InlineData("[.B5]", "[.D5:.D7]")]
    public async Task ALookupArrayStillRequiresAnAlignedSearchAxis(string search, string result)
    {
        using var input = Sheet(Row(Cell($"""
            table:formula="of:=COM.MICROSOFT.XLOOKUP(2;{search};{result})"
            table:number-matrix-columns-spanned="3" table:number-matrix-rows-spanned="1"
            """)));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task AuthoredOffsetRequiresScalarGeometry()
    {
        using var source = Sheet(Row(Cell("""
            table:formula="of:=OFFSET([.B1];[.C1:.C2];0)" table:number-matrix-columns-spanned="1"
            table:number-matrix-rows-spanned="2" office:value-type="float" office:value="23"
            """)) + Row(Cell(Literal)));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task RepeatedAnchorsApplyOnlyToTheirOwnNonoverlappingRanges()
    {
        const string horizontal = NumericFormula + " table:number-matrix-columns-spanned=\"2\" table:number-matrix-rows-spanned=\"1\"";
        const string vertical = NumericFormula + " table:number-matrix-columns-spanned=\"1\" table:number-matrix-rows-spanned=\"2\"";
        using var source = Sheet("<table:table-row table:number-rows-repeated=\"2\">" + Cell(horizontal) + "</table:table-row>"
            + Row(Cell(vertical + " table:number-columns-repeated=\"2\"")));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var formulas = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f");
            Assert.Equal(new[] { "A1:B1", "A2:B2", "A3:A4", "B3:B4" }, formulas.Select(f => (string?)f.Attribute("ref")));
        });
    }

    [Theory]
    [InlineData("partial extent", ConversionFailure.InvalidInput)]
    [InlineData("missing anchor formula", ConversionFailure.InvalidInput)]
    [InlineData("nonpositive extent", ConversionFailure.InvalidInput)]
    [InlineData("repeated columns", ConversionFailure.InvalidInput)]
    [InlineData("repeated rows", ConversionFailure.InvalidInput)]
    [InlineData("overlapping arrays", ConversionFailure.InvalidInput)]
    [InlineData("independent formula", ConversionFailure.InvalidInput)]
    [InlineData("merge before array", ConversionFailure.InvalidInput)]
    [InlineData("array before merge", ConversionFailure.InvalidInput)]
    [InlineData("column overflow", ConversionFailure.UnsupportedInput)]
    [InlineData("row overflow", ConversionFailure.UnsupportedInput)]
    public async Task InvalidArrayGeometryFailsBeforeAnOverlappingFormulaCanBeWritten(string condition, ConversionFailure failure)
    {
        const string tallArray = NumericFormula + " table:number-matrix-columns-spanned=\"1\" table:number-matrix-rows-spanned=\"2\"";
        var body = condition switch
        {
            "partial extent" => Row(Cell(NumericFormula + " table:number-matrix-columns-spanned=\"1\"")),
            "missing anchor formula" => Row(Cell("table:number-matrix-columns-spanned=\"1\" table:number-matrix-rows-spanned=\"1\"")),
            "nonpositive extent" => Row(Cell(NumericFormula + " table:number-matrix-columns-spanned=\"1\" table:number-matrix-rows-spanned=\"0\"")),
            "repeated columns" => Row(Cell(Matrix2By2 + " table:number-columns-repeated=\"2\"")),
            "repeated rows" => "<table:table-row table:number-rows-repeated=\"2\">" + Cell(Matrix2By2) + "</table:table-row>",
            "overlapping arrays" => Row(Cell("") + Cell(tallArray)) + Row(Cell(Matrix2By2)),
            "independent formula" => Row(Cell(Matrix2By2)) + Row(Cell("") + Cell(NumericFormula)),
            "merge before array" => Row(Cell("") + Cell("table:number-rows-spanned=\"2\""))
                                     + Row(Cell(Matrix2By2) + "<table:covered-table-cell/>"),
            "array before merge" => Row(Cell("") + Cell(tallArray))
                                     + Row(Cell("table:number-columns-spanned=\"2\"") + "<table:covered-table-cell/>"),
            "column overflow" => Row(Cell("table:number-columns-repeated=\"16383\"") + Cell(Matrix2By2)),
            "row overflow" => "<table:table-row table:number-rows-repeated=\"1048575\"/>" + Row(Cell(Matrix2By2)),
            _ => throw new InvalidOperationException(condition)
        };
        using var source = Sheet(body);
        await SpreadsheetPrintTests.Reject(source, failure);
    }

    private static MemoryStream Sheet(string rows) => SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Data\">" + rows + "</table:table>");
    private static string Row(string cells) => "<table:table-row>" + cells + "</table:table-row>";
    private static string Cell(string attributes) => "<table:table-cell " + attributes + "/>";
}

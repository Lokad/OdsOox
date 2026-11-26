using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class MatrixInverseFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("MINVERSE([.A2:.B3])", "A2:B3", false)]
    [InlineData("INDEX(MINVERSE([.A2:.B3]*2);2;2)", "A2:B3*2", true)]
    [InlineData("MDETERM(MINVERSE([.A2:.B3]))", "A2:B3", true)]
    public async Task InverseKeepsMatrixOperandsLiveInScalarCallers(string formula, string operand, bool array)
    {
        using var input = Input(Cell("of:=" + formula, "float", "35"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
        var expression = cell.Element(S + "f");
        Assert.NotNull(expression);
        Assert.Contains("MINVERSE(1*", expression.Value, StringComparison.Ordinal);
        Assert.Contains(operand, expression.Value, StringComparison.Ordinal);
        Assert.Equal(array ? "array" : null, (string?)expression.Attribute("t"));
        Assert.Equal("35", (string?)cell.Element(S + "v"));
    }

    [Fact]
    public async Task TypeClassifiesTheInverseMatrixWithoutArrayEvaluatingASiblingRange()
    {
        using var input = Input(Cell("of:=TYPE(MINVERSE([.A2:.B3]))+[.G2:.G3]", "float", "35"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
        Assert.Null(formula.Attribute("t"));
        Assert.Contains("IF(ISERROR(INDEX(", formula.Value, StringComparison.Ordinal);
        Assert.Contains(",1,1)),16,64)", formula.Value, StringComparison.Ordinal);
        Assert.EndsWith("+G2:G3", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuthoredInverseKeepsOneFormulaForTheEntireResultRange()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=MINVERSE({TRUE;FALSE|FALSE;TRUE})"
                  table:number-matrix-columns-spanned="2" table:number-matrix-rows-spanned="2"
                  office:value-type="float" office:value="1"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("A1:B2", (string?)formula.Attribute("ref"));
            Assert.Contains("{TRUE,FALSE;FALSE,TRUE}", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("MINVERSE()", ConversionFailure.InvalidInput)]
    [InlineData("MINVERSE([.A2]~[.B2])", ConversionFailure.UnsupportedContent)]
    [InlineData("INDEX(MINVERSE([.A2:.B3]*2);2;2)+[.G2:.G3]", ConversionFailure.UnsupportedContent)]
    public async Task InverseDiagnosesUnsupportedOperandsAndArrayInteractions(string formula, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + formula, "float", "35"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

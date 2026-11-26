using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class MatrixProductFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("MMULT([.A2:.B3];[.C2:.D3])", "A2:B3", "C2:D3")]
    [InlineData("INDEX(MMULT([.A2:.B3]*2;{TRUE;FALSE|FALSE;TRUE});2;2)", "A2:B3*2", "{TRUE,FALSE;FALSE,TRUE}")]
    public async Task MatrixProductKeepsOperandsAndTheArrayCalculation(string formula, string left, string right)
    {
        using var input = Input(Cell("of:=" + formula, "float", "37"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
        var expression = cell.Element(S + "f");
        Assert.NotNull(expression);
        Assert.Equal("array", (string?)expression.Attribute("t"));
        Assert.Equal("A1", (string?)expression.Attribute("ref"));
        Assert.Contains(left, expression.Value, StringComparison.Ordinal);
        Assert.Contains(right, expression.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.SEQUENCE(", expression.Value, StringComparison.Ordinal);
        Assert.Contains("MMULT(1*", expression.Value, StringComparison.Ordinal);
        Assert.Equal("37", (string?)cell.Element(S + "v"));
    }

    [Fact]
    public async Task MatrixProductKeepsOneAnchorForAnAuthoredRectangle()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=MMULT({TRUE;FALSE|FALSE;TRUE};{1;2|3;4})"
                  table:number-matrix-columns-spanned="2" table:number-matrix-rows-spanned="2"
                  office:value-type="float" office:value="1"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("A1:B2", (string?)formula.Attribute("ref"));
        });
    }

    [Theory]
    [InlineData("MMULT(1)", ConversionFailure.InvalidInput)]
    [InlineData("MMULT([.A2]~[.B2];1)", ConversionFailure.UnsupportedContent)]
    [InlineData("INDEX(MMULT([.A2:.B3];[.C2:.D3]);2;2)+[.G2:.G3]", ConversionFailure.UnsupportedContent)]
    public async Task MatrixProductRejectsUnrepresentableOperandsAndScalarIntersections(string formula, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + formula, "float", "37"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

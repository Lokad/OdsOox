using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class SequenceFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task EditableSequenceKeepsItsRectangleAndLiveOperands()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.SEQUENCE([.D2];2;[.E2];[.F2])"
                  table:number-matrix-columns-spanned="2" table:number-matrix-rows-spanned="3"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("A1:B3", (string?)formula.Attribute("ref"));
            Assert.Equal("17", (string?)cell.Element(S + "v"));
            Assert.Contains("D2", formula.Value, StringComparison.Ordinal);
            Assert.Contains("E2", formula.Value, StringComparison.Ordinal);
            Assert.Contains("F2", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.SEQUENCE(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("STANDARDIZE(INDEX(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("SUM(COM.MICROSOFT.SEQUENCE(;2;;))", "SUM(")]
    [InlineData("TYPE(COM.MICROSOFT.SEQUENCE(1))", "TYPE(")]
    [InlineData("ROWS(COM.MICROSOFT.SEQUENCE(INDEX([.D2:.D4];1)))", "INDEX(D2:D4,1)")]
    public async Task NestedConsumersKeepArrayEvaluation(string source, string marker)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("A1", (string?)formula.Attribute("ref"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains(marker, formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.SEQUENCE(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("COM.MICROSOFT.SEQUENCE()", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.SEQUENCE(1;2;3;4;5)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.SEQUENCE([.D2:.D4])", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.SEQUENCE(SQRT([.D2:.D4]))", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.SEQUENCE(3))+[.D2:.D4]", ConversionFailure.UnsupportedContent)]
    public async Task DiagnosesMalformedCallsAndUnqualifiedArrayContexts(string formula, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + formula, "float", "17"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class FrequencyFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task KeepsFixedResultRectangleAndLiveNumericAndLogicalInputs()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=FREQUENCY([.C1:.D4];[.E1:.E2])"
                  table:number-matrix-columns-spanned="1" table:number-matrix-rows-spanned="4"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("A1:A4", (string?)formula.Attribute("ref"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("17", (string?)cell.Element(S + "v"));
            Assert.Contains("ISLOGICAL(C1:D4)", formula.Value, StringComparison.Ordinal);
            Assert.Contains("ISNUMBER(E1:E2)", formula.Value, StringComparison.Ordinal);
            Assert.Contains("FREQUENCY(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("SUM(FREQUENCY([.A2:.B4];{TRUE|2}))", "{TRUE;2}")]
    [InlineData("ROWS(FREQUENCY([.A2:.A4]+1;[.B2:.B4]))", "A2:A4+1")]
    [InlineData("INDEX(FREQUENCY([.A2:.A4];[.B2:.B4]);2;1)", "INDEX(")]
    public async Task NestedConsumersKeepFixedOneCellArrayEvaluation(string source, string marker)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("A1", (string?)formula.Attribute("ref"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains(marker, formula.Value, StringComparison.Ordinal);
            Assert.Contains("FREQUENCY(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("FREQUENCY([.A2]~[.C2];[.B2:.B3])", "_xlfn.VSTACK(IFERROR(")]
    [InlineData("ROWS(FREQUENCY([.A2:.A4];(([.B2:.C3]~[.B2])~[.B4])))", "_xlfn.TOCOL(IFERROR(")]
    public async Task ReferenceListsStayLiveWithoutNativeUnionSyntax(string source, string marker)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains(marker, formula.Value, StringComparison.Ordinal);
            Assert.Contains("FREQUENCY(", formula.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("~", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("FREQUENCY([.A2:.A4])", ConversionFailure.InvalidInput)]
    [InlineData("FREQUENCY([.A2:.A4];[.B2:.D2])", ConversionFailure.UnsupportedContent)]
    [InlineData("FREQUENCY([.A2:.A4];{1;2})", ConversionFailure.UnsupportedContent)]
    [InlineData("FREQUENCY(IF(TRUE();[.A2]~[.C2];[.B2]);[.B2:.B3])", ConversionFailure.UnsupportedContent)]
    [InlineData("FREQUENCY([.A2]~42;[.B2:.B3])", ConversionFailure.UnsupportedContent)]
    [InlineData("FREQUENCY([.A:.A]~[.A2];[.B2:.B3])", ConversionFailure.UnsupportedContent)]
    [InlineData("FREQUENCY([.$A$2:$Other.$A$4];[.B2:.B4])", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(FREQUENCY([.A2:.A4];[.B2:.B4]))+[.D2:.D4]", ConversionFailure.UnsupportedContent)]
    public async Task DiagnosesMalformedCallsAndUnqualifiedArrayContexts(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

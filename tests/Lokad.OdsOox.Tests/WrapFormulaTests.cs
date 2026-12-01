using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class WrapFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("WRAPCOLS")]
    [InlineData("WRAPROWS")]
    public async Task KeepsLiveCountAndPaddingWithinTheAuthoredRectangle(string function)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.{{function}}({1;2;3};[.F1];[.G1])"
                  table:number-matrix-columns-spanned="5" table:number-matrix-rows-spanned="6"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("A1:E6", (string?)formula.Attribute("ref"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("17", (string?)cell.Element(S + "v"));
            Assert.Contains("_xlfn." + function + "(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.EXPAND(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("F1", formula.Value, StringComparison.Ordinal);
            Assert.Contains("G1", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task EmptyPaddingIsAnExplicitZero()
    {
        var absent = await Formula("COM.MICROSOFT.WRAPROWS({1;2};3)");
        var empty = await Formula("COM.MICROSOFT.WRAPROWS({1;2};3;)");
        Assert.DoesNotContain(",0)", NativeWrap(absent), StringComparison.Ordinal);
        Assert.EndsWith(",0)", NativeWrap(empty), StringComparison.Ordinal);

        static string NativeWrap(string expression)
        {
            var start = expression.LastIndexOf("_xlfn.WRAPROWS(", StringComparison.Ordinal);
            Assert.True(start >= 0);
            return expression[start..(expression.IndexOf(')', start) + 1)];
        }
    }

    [Fact]
    public async Task ArraysOfCountsAndPaddingStayLiveInsideANestedConsumer()
    {
        using var input = Input(Cell("of:=COUNT(COM.MICROSOFT.WRAPCOLS({1;2;3;4;5};{2|3};{7;8;9}))", "float", "5"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("A1", (string?)formula.Attribute("ref"));
            Assert.Contains("_xlfn.CHOOSECOLS(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.CHOOSEROWS(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("INDEX(", formula.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn.EXPAND(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("COUNT(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task WorksheetVectorReportsOneBlankTypeWarningAndKeepsTheFormula()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.WRAPCOLS([.E1:.E4];2;[.G1])", "float", "17"), "");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            diagnostics, CancellationToken.None);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal("A1", warning.Cell);
        Assert.Contains("empty text", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
        Assert.Contains("E1:E4", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.WRAPCOLS(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("G1", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ScalarPaddingRangeUsesTheFormulaCellForIntersection()
    {
        var formula = await Formula("SUM(COM.MICROSOFT.WRAPROWS({1;2;3};2;[.A2:.C2]))");
        Assert.Contains("COLUMN()-COLUMN(INDEX(", formula, StringComparison.Ordinal);
        Assert.Contains("A2:C2", formula, StringComparison.Ordinal);
        Assert.DoesNotContain("_xlfn.CHOOSECOLS(", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.WRAPROWS({1;2})", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.WRAPCOLS(;2)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.WRAPCOLS({1;2};2;0;1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.WRAPROWS([.$D$1:$Other.$D$2];2)", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.WRAPROWS({1;2};2))+[.D1:.D2]", ConversionFailure.UnsupportedContent)]
    public async Task ChecksArityAndArrayContext(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }

    private static async Task<string> Formula(string source)
    {
        string formula = "";
        using var input = Input(Cell("of:=" + source, "float", "17"), "");
        await SpreadsheetCommentTests.Check(input,
            zip => formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f")).Value);
        return formula;
    }
}

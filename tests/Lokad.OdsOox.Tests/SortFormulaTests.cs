using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class SortFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task MatrixControlsKeepTheirOrderAndTheAuthoredResultRange()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.SORT({2;1|1;4|2;9};{1;2|2;1};[.D1:.E2])"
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
            Assert.Contains("{1,2;2,1}", formula.Value, StringComparison.Ordinal);
            Assert.Contains("D1:E2", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.TOCOL(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.XMATCH(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AConstantNumericKeyCanSortCompanionText()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.SORT({2;\"b,b\"|1;\"a;a\"};;-1)", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("_xlfn._xlws.SORT(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("{2,\"b,b\";1,\"a;a\"}", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ReferenceDataWarnsAndKeepsBlankOrderingLive()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.SORT([.D1:.E4];2;-1)", "float", "17"), "");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(2, diagnostics.Diagnostics.Count);
        Assert.All(diagnostics.Diagnostics, warning => Assert.Equal("A1", warning.Cell));
        Assert.Contains(diagnostics.Diagnostics, warning => warning.Message.Contains("empty text", StringComparison.Ordinal));
        Assert.Contains(diagnostics.Diagnostics, warning => warning.Message.Contains("text or errors", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Contains("D1:E4", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.TAKE(", formula.Value, StringComparison.Ordinal);
        Assert.Equal("17", (string?)cell.Element(S + "v"));
    }

    [Theory]
    [InlineData("COM.MICROSOFT.SORT()", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.SORT({1|2};1;1;{TRUE|FALSE})", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.SORT({\"x\"|\"y\"})", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.SORT([.$D$1:$Other.$D$2])", ConversionFailure.UnsupportedContent)]
    [InlineData("ISLOGICAL(COM.MICROSOFT.SORT({TRUE}))", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.SORT({1|2}))+[.D1:.D2]", ConversionFailure.UnsupportedContent)]
    public async Task DiagnosesMalformedCallsAndUnqualifiedOperands(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

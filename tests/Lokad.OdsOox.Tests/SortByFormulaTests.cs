using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class SortByFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task MultipleKeysKeepEditableOperandsAndTheAuthoredResultRange()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.SORTBY([.D1:.E4]+0;ISNUMBER([.F1:.F4]);;{2|0|2|1};[.G1])"
                  table:number-matrix-columns-spanned="2" table:number-matrix-rows-spanned="4"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("A1:B4", (string?)formula.Attribute("ref"));
            Assert.Equal("17", (string?)cell.Element(S + "v"));
            Assert.Contains("D1:E4+0", formula.Value, StringComparison.Ordinal);
            Assert.Contains("ISNUMBER(F1:F4)", formula.Value, StringComparison.Ordinal);
            Assert.Contains("G1", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.SORTBY(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ReferenceKeysWarnAndKeepTheLiveSort()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.SORTBY({10|20|30};[.D1:.D3];-1)", "float", "17"), "");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal("A1", warning.Cell);
        Assert.Contains("text or errors", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
        Assert.Contains("D1:D3", formula.Value, StringComparison.Ordinal);
        Assert.Contains("--ISBLANK(", formula.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.SORTBY({1|2})", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.SORTBY({1|2};{1|2};{1|-1})", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.SORTBY({1|2};{\"a\"|\"b\"})", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.SORTBY({1|2};[.$D$1:$Other.$D$2])", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.SORTBY({1|2};{1|2}))+[.D1:.D2]", ConversionFailure.UnsupportedContent)]
    public async Task DiagnosesMalformedCallsAndUnqualifiedOperands(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

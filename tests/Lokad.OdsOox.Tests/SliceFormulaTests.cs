using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class SliceFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task TakeKeepsAnEditableColumnCountAndAuthoredResultRange()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.TAKE({1;2|3;4|5;6};;[.E2])"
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
            Assert.Contains("E2", formula.Value, StringComparison.Ordinal);
            Assert.Contains("SIGN(STANDARDIZE(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.TAKE(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task DropAcceptsScalarConditionalsAndSingletonCounts()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.DROP({1;2|3;4|5;6};IF([.D1]>0;1;2);{1})", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("D1", formula.Value, StringComparison.Ordinal);
            Assert.Contains("{1}", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.DROP(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ReferenceDataKeepsTheSliceAndWarnsAboutBlankType()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.DROP([.D1:.E4];1;-1)", "float", "17"), "");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal("A1", warning.Cell);
        Assert.Contains("empty text", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Contains("D1:E4", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.DROP(", formula.Value, StringComparison.Ordinal);
        Assert.Equal("17", (string?)cell.Element(S + "v"));
    }

    [Fact]
    public async Task AbsentCountsProduceAnErrorWithoutExaminingTheReference()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.TAKE([.D1:.E4];;)", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("_xlfn.SEQUENCE(-1,1)", formula.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn.TAKE(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("COM.MICROSOFT.TAKE()", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.DROP(;1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.TAKE({1|2};{1|2})", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.DROP({1|2};SQRT([.D1:.D3]))", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.TAKE([.$D$1:$Other.$D$2];1)", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.DROP({1|2};0))+[.D1:.D2]", ConversionFailure.UnsupportedContent)]
    public async Task DiagnosesMalformedCallsAndUnqualifiedOperands(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

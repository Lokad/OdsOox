using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class ArraySelectionFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task ChooseRowsKeepsRepeatedSignedIndexesAndTheAuthoredRectangle()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.CHOOSEROWS({1;2|3;4|5;6};3;-1;1;3;2)"
                  table:number-matrix-columns-spanned="2" table:number-matrix-rows-spanned="5"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("A1:B5", (string?)formula.Attribute("ref"));
            Assert.Equal("17", (string?)cell.Element(S + "v"));
            Assert.Contains(",3,-1,1,3,2)", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ChooseColumnsFlattensASelectorMatrixByColumn()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.CHOOSECOLS({1;2|3;4};{2;1|1;-1};[.E2])", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("_xlfn.CHOOSECOLS(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.TOCOL(", formula.Value, StringComparison.Ordinal);
            Assert.Contains(",0,TRUE())", formula.Value, StringComparison.Ordinal);
            Assert.Contains("MATCH(TRUE(),ISERROR(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("E2", formula.Value, StringComparison.Ordinal);
            Assert.Contains("IFERROR(N(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task NestedTypeRetainsTheOneCellArrayContext()
    {
        using var input = Input(Cell("of:=TYPE(COM.MICROSOFT.CHOOSECOLS({7};1))", "float", "64"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("A1", (string?)formula.Attribute("ref"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains("TYPE(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.CHOOSECOLS(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task LossPermissionKeepsReferenceDataLiveWithABlankTypeDiagnostic()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.CHOOSEROWS([.C1:.D5];-1;1)", "float", "17"), "");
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
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
        Assert.Contains("C1:D5", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.CHOOSEROWS(", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConstantSelectorsCanUseTheFullArgumentCount()
    {
        var selectors = string.Concat(Enumerable.Repeat(";1", 254));
        using var input = Input(Cell("of:=COM.MICROSOFT.CHOOSEROWS({2}" + selectors + ")", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("_xlfn.CHOOSEROWS(", formula.Value, StringComparison.Ordinal);
            Assert.Contains(selectors.Replace(';', ',') + ")", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task GuaranteedSelectorFailureStillChecksLaterEagerExpressions()
    {
        var selectors = string.Concat(Enumerable.Repeat(";0", 80));
        using var input = Input(Cell("of:=COM.MICROSOFT.CHOOSECOLS({2}" + selectors + ";NA())", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("NA()", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn._xlws.SORT({1;2},0)", formula.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn.CHOOSECOLS(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("COM.MICROSOFT.CHOOSEROWS({1|2})", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.CHOOSECOLS(;1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.CHOOSEROWS([.C1:.D5];-1;1)", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.CHOOSECOLS({1;2};[.$D$1:$Other.$D$2])", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.CHOOSEROWS({1|2};1))+[.D1:.D2]", ConversionFailure.UnsupportedContent)]
    public async Task EnforcesCallArityAndWorksheetScope(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

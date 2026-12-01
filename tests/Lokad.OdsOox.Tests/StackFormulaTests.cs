using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class StackFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("HSTACK")]
    [InlineData("VSTACK")]
    public async Task StackPreservesTheAuthoredRectangle(string function)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.{{function}}({1;2|3;4};{7|8|9};TRUE())"
                  table:number-matrix-columns-spanned="5" table:number-matrix-rows-spanned="7"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("A1:E7", (string?)formula.Attribute("ref"));
            Assert.Equal("17", (string?)cell.Element(S + "v"));
            Assert.Contains("_xlfn." + function + "({1,2;3,4},{7;8;9},1)", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ConstantArgumentsCanUseTheFullArgumentCount()
    {
        var args = string.Join(';', Enumerable.Repeat("1", 255));
        using var input = Input(Cell("of:=COM.MICROSOFT.HSTACK(" + args + ")", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("_xlfn.HSTACK(" + args.Replace(';', ',') + ")", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("TYPE(COM.MICROSOFT.HSTACK(1/0;7))", false)]
    [InlineData("IFERROR(COM.MICROSOFT.HSTACK(1/0;7);99)", false)]
    [InlineData("COM.MICROSOFT.HSTACK(1/0;IFERROR(NA();7))", false)]
    [InlineData("IFERROR(NA();COM.MICROSOFT.HSTACK(1/0;7))", true)]
    [InlineData("COM.MICROSOFT.HSTACK(1/0;\"COUNT(0)\")", true)]
    public async Task EarlierScalarErrorsUseTheRemainingErrorInspectors(string source, bool eager)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal(eager, formula.Value.Contains(".a0.err", StringComparison.Ordinal));
            Assert.Contains("_xlfn.HSTACK(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AnEmptySlotKeepsTheErrorWithoutPassingItToNativeStack()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.VSTACK({1|2};;NA())", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("NA()", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn._xlws.SORT({1;2},0)", formula.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn.VSTACK(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task MissingArgumentWithoutBindingsProducesAValidScalarError()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.HSTACK({1|2};;{3|4})", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("_xlfn._xlws.SORT({1;2},0)", formula.Value);
        });
    }

    [Fact]
    public async Task WorksheetOperandsStayLiveWithOneBlankTypeDiagnostic()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.VSTACK([.E1];[.E2:.F4];[.G1])", "float", "17"), "");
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
        Assert.Contains("E1", formula.Value, StringComparison.Ordinal);
        Assert.Contains("E2:F4", formula.Value, StringComparison.Ordinal);
        Assert.Contains("G1", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.VSTACK(", formula.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(".fault", formula.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.HSTACK()", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.VSTACK([.$D$1:$Other.$D$2])", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.HSTACK({1|2}))+[.D1:.D2]", ConversionFailure.UnsupportedContent)]
    public async Task EnforcesCallArityAndWorksheetScope(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class FlattenFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("TOCOL")]
    [InlineData("TOROW")]
    public async Task KeepsTheAuthoredRectangleWithLiveOrientation(string function)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.{{function}}({1;2|3;4};;[.G1])"
                  table:number-matrix-columns-spanned="4" table:number-matrix-rows-spanned="5"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("A1:D5", (string?)formula.Attribute("ref"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("17", (string?)cell.Element(S + "v"));
            Assert.Contains("_xlfn." + function + "(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("{1,2;3,4}", formula.Value, StringComparison.Ordinal);
            Assert.Contains("G1", formula.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn._xlws.FILTER(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task DropsPhysicalBlanksInStrictMode()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.TOCOL([.B2:.C4];3)", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("B2:C4", formula.Value, StringComparison.Ordinal);
            Assert.Contains("ISBLANK(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("ISERROR(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn._xlws.FILTER(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("NA()", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task CopyingPhysicalBlanksKeepsTheLiveFormulaAndReportsTheirTypeChange()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.TOROW([.B2:.C4];2)", "float", "17"), "");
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
        Assert.Contains("_xlfn.TOROW(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("B2:C4", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ArrayFlagsSupplyPositionDependentValuesToANestedConsumer()
    {
        using var input = Input(Cell("of:=SUM(COM.MICROSOFT.TOCOL({1;2|3;4};[.F2:.G3]+0;{0;1;0}))", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("A1", (string?)formula.Attribute("ref"));
            Assert.Contains("F2:G3", formula.Value, StringComparison.Ordinal);
            Assert.Contains("SUM(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.CHOOSEROWS(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.CHOOSECOLS(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AScalarConsumerUsesWorksheetIntersectionForABareFlagRange()
    {
        using var input = Input(Cell("of:=SUM(COM.MICROSOFT.TOROW({1;2|3;4};1;[.A2:.C2]))", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("COLUMN()-COLUMN(INDEX(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("A2:C2", formula.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn.CHOOSECOLS(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("COM.MICROSOFT.TOCOL()", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.TOROW({1;2};0;0;0)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.TOCOL([.$D$1:$Other.$D$2];3)", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.TOROW([.E1:.E4])", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.TOCOL({1;2}))+[.D1:.D2]", ConversionFailure.UnsupportedContent)]
    public async Task ChecksArityAndArrayContext(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

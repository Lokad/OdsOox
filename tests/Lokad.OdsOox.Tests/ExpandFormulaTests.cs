using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class ExpandFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task ScalarDimensionsAndPaddingStayLiveInTheAuthoredRectangle()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.EXPAND({1;2|3;4};[.F1];;[.G1])"
                  table:number-matrix-columns-spanned="4" table:number-matrix-rows-spanned="6"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("A1:D6", (string?)formula.Attribute("ref"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("17", (string?)cell.Element(S + "v"));
            Assert.Contains("F1", formula.Value, StringComparison.Ordinal);
            Assert.Contains("G1", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.EXPAND(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ArrayDimensionsStayLiveInANestedConsumer()
    {
        using var input = Input(Cell("of:=SUM(COM.MICROSOFT.EXPAND({1;2|3;4};[.G1:.G3]+0;{3;4};9))", "float", "10"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("A1", (string?)formula.Attribute("ref"));
            Assert.Contains("G1:G3", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.SEQUENCE(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.CHOOSECOLS(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("SUM(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("", ",4,4)")]
    [InlineData(";", ",4,4,0)")]
    public async Task OmittedAndExplicitlyEmptyPaddingUseDifferentNativeArguments(string slot, string arguments)
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.EXPAND({1;2|3;4};4;4" + slot + ")", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("_xlfn.EXPAND(", formula.Value, StringComparison.Ordinal);
            Assert.Contains(arguments, formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ReferenceDataRequiresLossPermissionAndKeepsTheFormula()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.EXPAND([.E1:.G4];5;4)", "float", "17"), "");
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
        Assert.Contains("E1:G4", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.EXPAND(", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BareDimensionRangeUsesTheFormulaCellForScalarIntersection()
    {
        using var input = Input(Cell("of:=SUM(COM.MICROSOFT.EXPAND({1;2|3;4};[.A2:.D2];4;1))", "float", "10"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("COLUMN()-COLUMN(INDEX(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("A2:D2", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.EXPAND(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task GridEndingDimensionRangeCannotGuessTheUsedArea()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.EXPAND({1|2};[.E5:.E1048576])"
                  table:number-matrix-columns-spanned="2" table:number-matrix-rows-spanned="4"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.EXPAND({1|2})", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.EXPAND(;1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.EXPAND([.E1:.G4];5;4)", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.EXPAND({1;2};[.$D$1:$Other.$D$2])", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.EXPAND({1|2};{2|4};3;[.D1:.D3]))", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.EXPAND({1|2};2))+[.D1:.D2]", ConversionFailure.UnsupportedContent)]
    public async Task EnforcesCallArityAndWorksheetScope(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class FilterFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task ComputedDataAndEditableMaskKeepTheAuthoredResultRectangle()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.FILTER([.C1:.D4]+0;[.E1:.E4];&quot;none&quot;)"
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
            Assert.Contains("C1:D4+0", formula.Value, StringComparison.Ordinal);
            Assert.Contains("E1:E4", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn._xlws.FILTER(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ReferenceDataRetainsTheLiveFormulaAndWarnsAboutBlanks()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.FILTER([.A2:.B3];[.C2:.C3];0)", "float", "17"), "");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal("A1", warning.Cell);
        Assert.Contains("empty text", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Contains("A2:B3", formula.Value, StringComparison.Ordinal);
        Assert.Contains("ISBLANK(", formula.Value, StringComparison.Ordinal);
        Assert.Equal("17", (string?)cell.Element(S + "v"));
    }

    [Theory]
    [InlineData("COUNT")]
    [InlineData("SUM")]
    public async Task CompleteScalarReductionKeepsBlankProjectionInStrictMode(string reduction)
    {
        using var input = Input(Cell($"of:={reduction}(COM.MICROSOFT.FILTER([.$D$2:.$D$5];[.$E$2:.$E$5];99))", "float", "17"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("17", (string?)cell.Element(S + "v"));
        Assert.StartsWith(reduction + "(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn._xlws.FILTER(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("ISBLANK(", formula.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("COUNTBLANK(COM.MICROSOFT.FILTER([.$D$2:.$D$5];[.$E$2:.$E$5];99))")]
    [InlineData("SUM(COM.MICROSOFT.FILTER([.$D$2:.$D$5];[.$E$2:.$E$5];99))+0")]
    [InlineData("COUNT(COM.MICROSOFT.FILTER([.$D$2:.$D$5];[.$E$2:.$E$5];99);1)")]
    [InlineData("SUM(COM.MICROSOFT.FILTER([.$D$2:.$D$5];[.$E$2:.$E$5];[.$F$2]))")]
    [InlineData("COUNT(COM.MICROSOFT.FILTER([.$D$2:.$D$5];[.$E$2:.$E$5]))")]
    [InlineData("SUM(COM.MICROSOFT.FILTER([.$D$2:.$D$5];[.$E$3:.$E$6];99))")]
    [InlineData("COUNT(COM.MICROSOFT.FILTER([.D2:.D5];[.E2:.E5];99))")]
    [InlineData("SUM(COM.MICROSOFT.FILTER([.$D$2:.$G$2];[.$D$3:.$G$3];99))")]
    public async Task OtherConsumersStillDiagnoseTheBlankProjection(string source)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("A1", error.Diagnostic.Cell);
        Assert.Contains("FILTER can return blank cells", error.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.FILTER({1|2})", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.FILTER(;{1|2})", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.FILTER([.A2:.B3];[.C2:.C3];0)", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.FILTER([.$A$2:$Other.$A$4];[.B2:.B4])", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.FILTER([.A2]~[.A3];{1|0})", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.FILTER({1|2};{1|0}))+[.D2:.D4]", ConversionFailure.UnsupportedContent)]
    public async Task DiagnosesMalformedCallsAndUnqualifiedArrayContexts(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

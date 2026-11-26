using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class UnicodeTextPositionTests
{
    private static readonly XNamespace Compatibility = "http://schemas.microsoft.com/office/spreadsheetml/2024/workbookCompatibilityVersion";

    [Theory]
    [InlineData("len([.B1])", "LEN(B1)")]
    [InlineData("LEFT([.B1])", "LEFT(B1)")]
    [InlineData("RIGHT([.B1];[.C1])", "RIGHT(B1,C1)")]
    [InlineData("MID([.B1];[.C1];1)", "MID(B1,C1,1)")]
    [InlineData("REPLACE([.B1];[.C1];1;\"z\")", "REPLACE(B1,C1,1,\"z\")")]
    [InlineData("FIND(\"a\";\"a😀a\";1.9999999999999998)", "FIND(\"a\",\"a😀a\")")]
    public async Task TextPositionFunctionsRequestVersionTwoAndKeepTheirLiveOperands(string authored, string expected)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "42"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var version = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(Compatibility + "version"));
            Assert.Equal("2", (string?)version.Attribute("setVersion"));
            var spreadsheet = SpreadsheetPrintTests.S;
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            Assert.Equal(expected, cell.Element(spreadsheet + "f")?.Value);
            Assert.Equal("42", cell.Element(spreadsheet + "v")?.Value);
        });
    }

    [Fact]
    public async Task QuotedFunctionNamesAndDiscardedFormulasDoNotRequestVersionTwo()
    {
        var text = SpreadsheetFormulaTests.Cell("of:=\"LEN(\"", "string", "LEN(");
        var unsupported = SpreadsheetFormulaTests.Cell("of:=LEN([.B1])+UNSUPPORTED(1)", "float", "42");
        using var input = SpreadsheetFormulaTests.Input([text, unsupported], "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("UNSUPPORTED", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(Compatibility + "version"));
    }
}

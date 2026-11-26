using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class OffsetFormulaTests
{
    [Theory]
    [InlineData("SUM(OFFSET([.B2:.C3];1;0;;2))", "SUM(OFFSET(B2:C3,1,0,,2))")]
    [InlineData("ISREF(OFFSET([.B2];0;0;-2;1))", "ISREF(OFFSET(B2,0,0,0,1))")]
    [InlineData("ISREF(OFFSET(OFFSET([.B2];;1);-1;))", "ISREF(OFFSET(OFFSET(B2,0,1),-1,0))")]
    public async Task NativeOffsetKeepsTheReferenceAndOptionalDimensionSlots(string authored, string expected)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            Assert.Equal(expected, cell.Element(SpreadsheetPrintTests.S + "f")?.Value);
            Assert.Equal("17", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Fact]
    public async Task EightLiveCoordinatesKeepNestedOffsetsWithinTheFormulaLimit()
    {
        const string authored = "SUM(OFFSET(OFFSET([.B2:.C3];[.A2];[.A3];[.A4];[.A5]);[.A6];[.A7];[.A8];[.A9]))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = cell.Element(SpreadsheetPrintTests.S + "f")!.Value;
            Assert.StartsWith("SUM(OFFSET(OFFSET(B2:C3,", formula, StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.All(Enumerable.Range(2, 8), row => Assert.Contains($"A{row}", formula, StringComparison.Ordinal));
            Assert.InRange(formula.Length, 1, 8192);
        });
    }

    [Fact]
    public async Task IndependentGeneratedCoordinateScopesRequireLossPermission()
    {
        const string authored = "OFFSET([.A2];IF([.A2]>3;2;1);IF([.B2]>3;1;0))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "17"), "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("OFFSET with multiple generated formula scopes", diagnostic.Message, StringComparison.Ordinal);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(package));
        Assert.Null(cell.Element(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("17", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }
}

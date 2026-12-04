using System.IO.Compression;
using System.Security;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetTrendTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1])", "TREND(A1:A5,B1:B5,C1)", ",ISREF(C1)")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1];FALSE())", "TREND(A1:A5,B1:B5,C1,FALSE())", ",ISREF(C1)")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];2;TRUE())", "TREND(A1:A5,B1:B5,2,TRUE())", "")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.B5];[.C1])", "GROWTH(A1:A5,B1:B5,C1)", ",ISREF(C1)")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.B5];2;FALSE())", "GROWTH(A1:A5,B1:B5,2,FALSE())", "")]
    public async Task SinglePredictionRetainsNativeFitAndReferencesWithLossPermission(string source, string native, string point)
    {
        using var input = Input(source);
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, strict, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("Err:502", Assert.Single(sink.Diagnostics).Message);
        using var output = await ConvertLossy(source, "Err:502");
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal($"IF(IFERROR(AND(ISREF(A1:A5),ISREF(B1:B5){point}),FALSE()),{native},INDEX(0,2,1))", cell.Element(S + "f")?.Value);
        Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("TREND([.A1:.A5];[.B1:.B4];[.C1])", "TREND")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1:.C2])", "TREND")]
    [InlineData("TREND([.A1:.A5];[.B1:.C5];[.D1])", "TREND")]
    [InlineData("TREND([.A1:.A5];[.B1:.B5];[.C1];[.D1])", "TREND")]
    [InlineData("1+TREND([.A1:.A5];[.B1:.B5];[.C1])", "TREND")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.B4];[.C1])", "GROWTH")]
    [InlineData("GROWTH([.A1:.A5];[.B1:.B5];[.C1:.C2])", "GROWTH")]
    [InlineData("1+GROWTH([.A1:.A5];[.B1:.B5];[.C1])", "GROWTH")]
    public async Task OtherRegressionShapesRetainOnlyTheSavedValue(string source, string function)
    {
        using var output = await ConvertLossy(source, $"Unsupported formula function: {function}.");
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("LINEST", "", 2, "LINEST(A1:A5,B1:B5)")]
    [InlineData("LOGEST", ";FALSE();FALSE()", 2, "LOGEST(A1:A5,B1:B5,FALSE(),FALSE())")]
    [InlineData("LINEST", ";TRUE();TRUE()", 2, null)]
    [InlineData("LOGEST", ";[.C1]", 2, null)]
    [InlineData("LINEST", "", 1, null)]
    public async Task RegressionCoefficientsKeepBothCachedValues(string function, string flags, int width, string? native)
    {
        var source = $"{function}([.A1:.A5];[.B1:.B5]{flags})";
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Fit"><table:table-row table:number-rows-repeated="9"/><table:table-row>
              <table:table-cell table:formula="of:={SecurityElement.Escape(source)}" table:number-matrix-columns-spanned="{width}"
                table:number-matrix-rows-spanned="1" office:value-type="float" office:value="2"/>
              <table:table-cell office:value-type="float" office:value="3"/>
            </table:table-row></table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(native is null ? $"Unsupported formula function: {function}." : "Err:502", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip).ToArray();
        Assert.Equal(new[] { "2", "3" }, cells.Select(cell => cell.Element(S + "v")?.Value));
        var formula = cells[0].Element(S + "f");
        if (native is null) { Assert.Null(formula); }
        else
        {
            Assert.NotNull(formula);
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("A10:B10", (string?)formula.Attribute("ref"));
            Assert.Equal($"IF(IFERROR(AND(ISREF(A1:A5),ISREF(B1:B5)),FALSE()),{native},INDEX(0,2,1))", formula.Value);
        }
        Assert.Null(cells[1].Element(S + "f"));
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Input(string source)
        => SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Fit\"><table:table-row table:number-rows-repeated=\"9\"/><table:table-row><table:table-cell"
            + " table:formula=\"of:=" + SecurityElement.Escape(source) + "\" office:value-type=\"float\" office:value=\"999\"/>"
            + "</table:table-row></table:table>");

    private static async Task<MemoryStream> ConvertLossy(string source, string diagnostic)
    {
        using var input = Input(source);
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        return output;
    }
}

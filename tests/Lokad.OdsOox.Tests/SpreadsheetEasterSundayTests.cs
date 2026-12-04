using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetEasterSundayTests
{
    [Fact]
    public async Task CalcEasterSundayKeepsTheLiveYearAndSavedShortYearWindow()
    {
        using var source = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:null-year="1950"/>
            <table:table table:name="Calendar"><table:table-row>
              <table:table-cell office:value-type="float" office:value="30"/>
              <table:table-cell table:formula="of:=EASTERSUNDAY([.A1])" office:value-type="date" office:date-value="2030-04-21"/>
              <table:table-cell table:formula="of:=[.B1]+1" office:value-type="float" office:value="47595"/>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output);
        var cells = SpreadsheetFormulaTests.Cells(zip).ToArray();
        var formula = Assert.Single(cells[1].Elements(SpreadsheetPrintTests.S + "f"));
        Assert.Null(formula.Attribute("t"));
        Assert.Contains("_xlpm.o.n.r,A1,", formula.Value, StringComparison.Ordinal);
        Assert.Contains("+IF(_xlpm.o.n.i<50,100,0)", formula.Value, StringComparison.Ordinal);
        Assert.Contains("DATE(2000+MOD(", formula.Value, StringComparison.Ordinal);
        Assert.Equal("47594", cells[1].Element(SpreadsheetPrintTests.S + "v")?.Value);
        Assert.Equal("B1+1", cells[2].Element(SpreadsheetPrintTests.S + "f")?.Value);
        Assert.Equal("47595", cells[2].Element(SpreadsheetPrintTests.S + "v")?.Value);
    }

    [Fact]
    public async Task AYearRangeRequiresLossPermissionAndKeepsItsCache()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=EASTERSUNDAY([.A1:.A2])", "float", "45382"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostic = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.Strict), budget, diagnostic, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("explicit area arguments", Assert.Single(diagnostic.Diagnostics).Message, StringComparison.Ordinal);

        source.Position = 0;
        using var lossy = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, lossy, new(UnsupportedContentHandling.AllowLossy), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        using var zip = new ZipArchive(lossy);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Empty(cell.Elements(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("45382", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
    }
}

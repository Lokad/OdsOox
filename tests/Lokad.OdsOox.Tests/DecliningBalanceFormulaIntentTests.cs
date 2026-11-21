using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class DecliningBalanceFormulaFixture() : SemanticFeatureFixture("declining-balance-depreciation.ods.xml",
    "features/declining-balance-depreciation-expectations.json", ["content", "bindings"]);

public sealed class DecliningBalanceFormulaIntentTests(DecliningBalanceFormulaFixture fixture)
    : IClassFixture<DecliningBalanceFormulaFixture>
{
    [Theory]
    [InlineData("B1", "A5", "6", "bindings", "content")]
    [InlineData("C1", "A6", "2", "bindings", "content")]
    [InlineData("C2", "1E-300", "0", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

public sealed class DecliningBalanceFormulaConversionTests
{
    [Fact]
    public async Task FormulaBindingsDoNotGrowWithPrecedingRows()
    {
        const string row = """
            <table:table-row>
              <table:table-cell table:formula="of:=DB(10000;1000;5;2)"/>
              <table:table-cell table:formula="of:=DDB(10000;1000;5;2)"/>
            </table:table-row>
            """;
        using var input = SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Report\">"
            + string.Concat(Enumerable.Repeat(row, 10)) + "</table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var formulas = SpreadsheetPrintTests.Sheet(package).Descendants(ns + "f").Select(f => f.Value).ToArray();
        Assert.Equal(20, formulas.Length);
        Assert.NotEqual(formulas[0], formulas[1]);
        for (var index = 2; index < formulas.Length; index++)
        {
            Assert.Equal(formulas[index % 2], formulas[index]);
        }
    }
}

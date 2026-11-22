using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class ModuloFormulaFixture() : SemanticFeatureFixture("modulo-formulas.ods.xml",
    "features/modulo-formulas-expectations.json", ["content", "calculations"]);

public sealed class ModuloFormulaIntentTests(ModuloFormulaFixture fixture) : IClassFixture<ModuloFormulaFixture>
{
    [Theory]
    [InlineData("C3", "POWER(2,53)", "POWER(2,54)", "calculations")]
    [InlineData("C4", ",0,_xlpm.m.x),_xlpm.m.g,", ",_xlpm.m.x,_xlpm.m.x),_xlpm.m.g,", "calculations")]
    [InlineData("C7", "#DIV/0!", "#VALUE!", "calculations")]
    [InlineData("D9", ",A1:A4,", ",A1,", "calculations")]
    [InlineData("C1", "-99", "0", "content")]
    public Task ModuloResultsRemainIndependentOfSavedValues(string cell, string token, string replacement, string affected)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, affected);

    [Fact]
    public Task GuardedModuloCalculationsShareOneScope() => fixture.WithCopyAsync((path, _) =>
    {
        using var zip = ZipFile.OpenRead(path);
        var s = SpreadsheetPrintTests.S;
        var cell = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "F9");
        var formula = Assert.Single(cell.Elements(s + "f"));
        Assert.Equal(2, formula.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length);
    });
}

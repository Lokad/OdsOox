namespace Lokad.OdsOox.Tests;

public sealed class PeriodCountFormulaFixture() : SemanticFeatureFixture("nper-formulas.ods.xml",
    "features/nper-formulas-expectations.json", ["content", "bindings"]);

public sealed class PeriodCountFormulaIntentTests(PeriodCountFormulaFixture fixture) : IClassFixture<PeriodCountFormulaFixture>
{
    [Theory]
    [InlineData("D1", ",A2,", ",A6,", "bindings", "content")]
    [InlineData("C2", ",A5,", ",A6,", "bindings", "content")]
    [InlineData("B2", "-617.2563512360792", "0", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

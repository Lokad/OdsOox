namespace Lokad.OdsOox.Tests;

public sealed class AnnuityFormulaFixture() : SemanticFeatureFixture("annuity-formulas.ods.xml",
    "features/annuity-formulas-expectations.json", ["content", "bindings"]);

public sealed class AnnuityFormulaIntentTests(AnnuityFormulaFixture fixture) : IClassFixture<AnnuityFormulaFixture>
{
    [Theory]
    [InlineData("B1", ",A1,", ",A2,", "bindings", "content")]
    [InlineData("D1", ",A5,", ",A6,", "bindings", "content")]
    [InlineData("B5", ",A3,", ",A6,", "bindings", "content")]
    [InlineData("B2", "-10000000080", "-30", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

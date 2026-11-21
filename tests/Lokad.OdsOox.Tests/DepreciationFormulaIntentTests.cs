namespace Lokad.OdsOox.Tests;

public sealed class DepreciationFormulaFixture() : SemanticFeatureFixture("basic-depreciation-formulas.ods.xml",
    "features/basic-depreciation-formulas-expectations.json", ["content", "bindings"]);

public sealed class DepreciationFormulaIntentTests(DepreciationFormulaFixture fixture)
    : IClassFixture<DepreciationFormulaFixture>
{
    [Theory]
    [InlineData("B1", "A1", "30000", "bindings", "content")]
    [InlineData("C1", "A4", "1", "bindings", "content")]
    [InlineData("B2", "2", "0", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

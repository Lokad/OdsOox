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

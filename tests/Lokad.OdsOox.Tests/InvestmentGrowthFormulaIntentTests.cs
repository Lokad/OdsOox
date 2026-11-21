namespace Lokad.OdsOox.Tests;

public sealed class InvestmentGrowthFormulaFixture() : SemanticFeatureFixture("investment-growth-formulas.ods.xml",
    "features/investment-growth-formulas-expectations.json", ["content", "bindings"]);

public sealed class InvestmentGrowthFormulaIntentTests(InvestmentGrowthFormulaFixture fixture)
    : IClassFixture<InvestmentGrowthFormulaFixture>
{
    [Theory]
    [InlineData("B1", "A1", "6", "bindings", "content")]
    [InlineData("D1", "A4", "0.05", "bindings", "content")]
    [InlineData("B4", "3", "0", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

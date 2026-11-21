namespace Lokad.OdsOox.Tests;

public sealed class AmortizationFormulaFixture() : SemanticFeatureFixture("amortization-formulas.ods.xml",
    "features/amortization-formulas-expectations.json", ["content", "bindings"]);

public sealed class AmortizationFormulaIntentTests(AmortizationFormulaFixture fixture) : IClassFixture<AmortizationFormulaFixture>
{
    [Theory]
    [InlineData("B1", ",A6,", ",0,", "bindings", "content")]
    [InlineData("C1", ",A2,", ",2,", "bindings", "content")]
    [InlineData("D2", "-1.425530482448353E-152", "0", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

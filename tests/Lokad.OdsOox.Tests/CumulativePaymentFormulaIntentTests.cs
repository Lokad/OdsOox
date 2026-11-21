namespace Lokad.OdsOox.Tests;

public sealed class CumulativePaymentFormulaFixture() : SemanticFeatureFixture("cumulative-payment-formulas.ods.xml",
    "features/cumulative-payment-formulas-expectations.json", ["content", "bindings"]);

public sealed class CumulativePaymentFormulaIntentTests(CumulativePaymentFormulaFixture fixture)
    : IClassFixture<CumulativePaymentFormulaFixture>
{
    [Theory]
    [InlineData("B1", ",A4,", ",2,", "bindings", "content")]
    [InlineData("C1", ",A5,", ",4,", "bindings", "content")]
    [InlineData("D2", "-2.5", "0", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

namespace Lokad.OdsOox.Tests;

public sealed class RateFormulaFixture() : SemanticFeatureFixture("rate-formulas.ods.xml",
    "features/rate-formulas-expectations.json", ["content", "bindings"]);

public sealed class RateFormulaIntentTests(RateFormulaFixture fixture) : IClassFixture<RateFormulaFixture>
{
    [Theory]
    [InlineData("B1", ",A6,", ",0.1,", "bindings", "content")]
    [InlineData("D1", ",A4,", ",-362,", "bindings", "content")]
    [InlineData("B2", "7", "0", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

namespace Lokad.OdsOox.Tests;

public sealed class MirrFormulaFixture() : SemanticFeatureFixture("mirr-formulas.ods.xml",
    "features/mirr-formulas-expectations.json", ["content", "bindings"]);

public sealed class MirrFormulaIntentTests(MirrFormulaFixture fixture) : IClassFixture<MirrFormulaFixture>
{
    [Theory]
    [InlineData("B1", ",A1,", ",A4,", "bindings", "content")]
    [InlineData("B1", ",A2,", ",A4,", "bindings", "content")]
    [InlineData("B1", "0.0020648994945434245", "0", "content", "bindings")]
    public Task SavedValuesAndLiveRatesHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

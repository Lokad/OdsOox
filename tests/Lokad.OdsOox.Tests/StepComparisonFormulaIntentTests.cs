namespace Lokad.OdsOox.Tests;

public sealed class StepComparisonFormulaFixture() : SemanticFeatureFixture("step-comparison-formulas.ods.xml",
    "features/step-comparison-formulas-expectations.json", ["content", "calculations"]);

public sealed class StepComparisonFormulaIntentTests(StepComparisonFormulaFixture fixture) : IClassFixture<StepComparisonFormulaFixture>
{
    [Theory]
    [InlineData("C1", ",A1,", ",5,", "calculations")]
    [InlineData("D1", ",B1,", ",5,", "calculations")]
    [InlineData("D2", "GESTEP(", "DELTA(", "calculations")]
    [InlineData("C1", "99", "1", "content")]
    public Task SavedValuesAndLiveComparisonsHaveIndependentChecks(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);
}

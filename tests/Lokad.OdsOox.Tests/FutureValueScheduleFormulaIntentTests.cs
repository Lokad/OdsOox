namespace Lokad.OdsOox.Tests;

public sealed class FutureValueScheduleFormulaFixture() : SemanticFeatureFixture("fvschedule-formulas.ods.xml",
    "features/fvschedule-formulas-expectations.json", ["content", "bindings"]);

public sealed class FutureValueScheduleFormulaIntentTests(FutureValueScheduleFormulaFixture fixture)
    : IClassFixture<FutureValueScheduleFormulaFixture>
{
    [Theory]
    [InlineData("B5", "A5:A7", "A6:A7", "bindings", "content")]
    [InlineData("C1", "TRUNC(A2)", "TRUNC(2)", "bindings", "content")]
    [InlineData("C3", "66", "0", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

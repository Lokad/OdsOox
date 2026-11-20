namespace Lokad.OdsOox.Tests;

public sealed class CleanFormulaFixture() : SemanticFeatureFixture("clean-formulas.ods.xml",
    "features/clean-formulas-expectations.json", ["content", "calculations"]);

public sealed class CleanFormulaIntentTests(CleanFormulaFixture fixture) : IClassFixture<CleanFormulaFixture>
{
    [Theory]
    [InlineData("B1", @"\p{Cn}", "", "calculations")]
    [InlineData("C1", ",A1,", ",\"static\",", "calculations")]
    [InlineData("C2", "INDEX(A2:A3,1,1)", "INDEX(A2:A3,2,1)", "calculations")]
    [InlineData("B1", "cached", "other cache", "content")]
    public Task SavedTextAndLiveCleaningHaveIndependentChecks(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);
}

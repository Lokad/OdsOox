namespace Lokad.OdsOox.Tests;

public sealed class FormulaNumberLimitFixture() : SemanticFeatureFixture("formula-number-limits.ods.xml",
    "features/formula-number-limits-expectations.json", ["content", "calculations"]);

public sealed class FormulaNumberLimitIntentTests(FormulaNumberLimitFixture fixture) : IClassFixture<FormulaNumberLimitFixture>
{
    [Theory]
    [InlineData("B1", "POWER(2,971)", "POWER(2,970)", "calculations")]
    [InlineData("B1", "0", "1", "content")]
    public Task SavedValuesAndLargeFormulaConstantsHaveIndependentChecks(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);
}

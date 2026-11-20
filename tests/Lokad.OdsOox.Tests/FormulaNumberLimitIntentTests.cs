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

public sealed class PreciseFormulaLiteralsFixture() : SemanticFeatureFixture("precise-formula-literals.ods.xml",
    "features/precise-formula-literals-expectations.json", ["content", "calculations"]);

public sealed class PreciseFormulaLiteralIntentTests(PreciseFormulaLiteralsFixture fixture) : IClassFixture<PreciseFormulaLiteralsFixture>
{
    [Theory]
    [InlineData("B1", "POWER(2,-1)", "POWER(2,-2)", "calculations")]
    [InlineData("D2", "POWER(2,-1022)", "POWER(2,-1021)", "calculations")]
    [InlineData("B5", "IF({1,0;0,0},", "IF({0,0;0,0},", "calculations")]
    [InlineData("B1", "-99", "4503599627370495.5", "content")]
    public Task PreciseLiteralsKeepTheirLiveValuesAndSavedCaches(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);
}

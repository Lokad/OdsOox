namespace Lokad.OdsOox.Tests;

public sealed class FactorialFormulaFixture() : SemanticFeatureFixture("factorial-formulas.ods.xml",
    "features/factorial-formulas-expectations.json", ["content", "calculations"]);

public sealed class FactorialFormulaIntentTests(FactorialFormulaFixture fixture) : IClassFixture<FactorialFormulaFixture>
{
    [Theory]
    [InlineData("B1", "f", "FACT(A1)", "calculations")]
    [InlineData("B2", "f", "1", "calculations")]
    [InlineData("B4", "f", "FACTDOUBLE(A4)", "calculations")]
    [InlineData("B1", "v", "120", "content")]
    public Task SavedValuesAndLiveFactorialsHaveIndependentChecks(string cell, string field, string replacement, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, cell, field, replacement, intent));
}

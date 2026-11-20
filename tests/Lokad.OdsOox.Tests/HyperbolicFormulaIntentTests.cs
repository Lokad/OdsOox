namespace Lokad.OdsOox.Tests;

public sealed class HyperbolicFormulaFixture() : SemanticFeatureFixture("hyperbolic-formulas.ods.xml",
    "features/hyperbolic-formulas-expectations.json", ["content", "calculations"]);

public sealed class HyperbolicFormulaIntentTests(HyperbolicFormulaFixture fixture) : IClassFixture<HyperbolicFormulaFixture>
{
    [Theory]
    [InlineData("C1", "f", "COSH(A1)", "calculations")]
    [InlineData("C8", "f", "1/TANH(A8)", "calculations")]
    [InlineData("C26", "f", "1/SINH(A26)", "calculations")]
    [InlineData("C1", "v", "2", "content")]
    public Task HyperbolicCalculationsAndSavedValuesHaveIndependentChecks(string cell, string field, string replacement, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, cell, field, replacement, intent));
}

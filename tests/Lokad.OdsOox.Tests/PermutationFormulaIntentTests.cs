namespace Lokad.OdsOox.Tests;

public sealed class PermutationFormulaFixture() : SemanticFeatureFixture("permutationa-formulas.ods.xml",
    "features/permutationa-formulas-expectations.json", ["content", "calculations"]);

public sealed class PermutationFormulaIntentTests(PermutationFormulaFixture fixture) : IClassFixture<PermutationFormulaFixture>
{
    [Theory]
    [InlineData("C1", "f", "POWER(5,B1)", "calculations")]
    [InlineData("C1", "f", "POWER(A1,3)", "calculations")]
    [InlineData("C2", "f", "POWER(A2,B2)", "calculations")]
    [InlineData("C1", "v", "125", "content")]
    public Task SavedValuesAndOperandsHaveIndependentChecks(string cell, string field, string replacement, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, cell, field, replacement, intent));
}

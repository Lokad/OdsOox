namespace Lokad.OdsOox.Tests;

public sealed class ConcatFormulaFixture() : SemanticFeatureFixture("concat-formulas.ods.xml",
    "features/concat-formulas-expectations.json", ["content", "calculations"]);

public sealed class ConcatFormulaIntentTests(ConcatFormulaFixture fixture) : IClassFixture<ConcatFormulaFixture>
{
    [Theory]
    [InlineData("f", "_xlfn.CONCAT(A1:B3,\"!\")", "calculations")]
    [InlineData("v", "northβ17.5 🧮 ", "content")]
    public Task ConcatenatedTextAndSavedValuesHaveIndependentChecks(string field, string replacement, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, "D1", field, replacement, intent));
}

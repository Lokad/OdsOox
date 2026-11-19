namespace Lokad.OdsOox.Tests;

public sealed class BitwiseFormulaFixture() : SemanticFeatureFixture("bitwise-formulas.ods.xml",
    "features/bitwise-formulas-expectations.json", ["content", "calculations"]);

public sealed class BitwiseFormulaIntentTests(BitwiseFormulaFixture fixture) : IClassFixture<BitwiseFormulaFixture>
{
    [Theory]
    [InlineData("f", "_xlfn.BITOR(A1,B1)", "calculations")]
    [InlineData("v", "2", "content")]
    public Task LiveBitsAndSavedValuesHaveIndependentChecks(string field, string replacement, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, "C1", field, replacement, intent));
}

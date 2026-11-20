namespace Lokad.OdsOox.Tests;

public sealed class AngleFormulaFixture() : SemanticFeatureFixture("angle-formulas.ods.xml",
    "features/angle-formulas-expectations.json", ["content", "calculations"]);

public sealed class AngleFormulaIntentTests(AngleFormulaFixture fixture) : IClassFixture<AngleFormulaFixture>
{
    [Theory]
    [InlineData("B1", "f", "_xlfn.ACOT(1)", "calculations")]
    [InlineData("B4", "f", "A4", "calculations")]
    [InlineData("B8", "f", "A8", "calculations")]
    [InlineData("B1", "v", "0.7853981633974483", "content")]
    public Task FormulaBindingsAndSavedValuesHaveIndependentChecks(string cell, string field, string replacement, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, cell, field, replacement, intent));
}

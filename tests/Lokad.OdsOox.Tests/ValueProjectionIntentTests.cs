namespace Lokad.OdsOox.Tests;

public sealed class ValueProjectionFixture() : SemanticFeatureFixture("value-projection.ods.xml",
    "features/value-projection-expectations.json", ["content", "calculations"]);

public sealed class ValueProjectionIntentTests(ValueProjectionFixture fixture) : IClassFixture<ValueProjectionFixture>
{
    [Theory]
    [InlineData("B1", "f", "IF(ISNUMBER(A1),11,0)", "calculations")]
    [InlineData("C1", "f", "IF(ISNUMBER(A1),\"\",\"constant\")", "calculations")]
    [InlineData("B1", "v", "11", "content")]
    [InlineData("C1", "v", "", "content")]
    public Task LiveProjectionAndSavedValuesHaveIndependentChecks(string cell, string field, string replacement, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, cell, field, replacement, intent));
}

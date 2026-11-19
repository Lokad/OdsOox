namespace Lokad.OdsOox.Tests;

public sealed class ErrorTypeFixture() : SemanticFeatureFixture("error-type.ods.xml",
    "features/error-type-expectations.json", ["content", "calculations"]);

public sealed class ErrorTypeIntentTests(ErrorTypeFixture fixture) : IClassFixture<ErrorTypeFixture>
{
    [Theory]
    [InlineData("f", "IFERROR(A1,7)", "calculations")]
    [InlineData("v", "7", "content")]
    public Task LiveErrorClassificationAndSavedCacheHaveIndependentChecks(string field, string replacement, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, "B7", field, replacement, intent));
}

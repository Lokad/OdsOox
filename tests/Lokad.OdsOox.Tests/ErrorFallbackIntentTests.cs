namespace Lokad.OdsOox.Tests;

public sealed class ErrorFallbackFixture() : SemanticFeatureFixture("error-fallback.ods.xml", "features/error-fallback-expectations.json", ["content", "calculations"]);

public sealed class ErrorFallbackIntentTests(ErrorFallbackFixture fixture) : IClassFixture<ErrorFallbackFixture>
{
    [Theory]
    [InlineData("C2", "f", "IFERROR(1/A2,B2)", "calculations")]
    [InlineData("C1", "f", "_xlfn.IFNA(A1,7+0*B1)", "calculations")]
    [InlineData("C4", "f", "ISBLANK(_xlfn.IFNA(A4+0,B4))", "calculations")]
    [InlineData("C1", "v", "7", "content")]
    public Task SchemaValidEditsDistinguishFallbackBehaviorFromSavedValues(string address, string field, string replacement, string affectedIntent) =>
        fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, address, field, replacement, affectedIntent));
}

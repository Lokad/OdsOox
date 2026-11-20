namespace Lokad.OdsOox.Tests;

public sealed class CircularReciprocalFixture() : SemanticFeatureFixture("circular-reciprocals.ods.xml",
    "features/circular-reciprocals-expectations.json", ["content", "calculations"]);

public sealed class CircularReciprocalIntentTests(CircularReciprocalFixture fixture) : IClassFixture<CircularReciprocalFixture>
{
    [Theory]
    [InlineData("B1", "v", "1.830487721712452", "content")]
    [InlineData("B1", "f", "1.830487721712452", "calculations")]
    public Task StoredCacheAndLiveFormulaHaveIndependentChecks(string cell, string field, string replacement, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, cell, field, replacement, intent));
}

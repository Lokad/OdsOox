namespace Lokad.OdsOox.Tests;

public sealed class InterestRateConversionFixture() : SemanticFeatureFixture("interest-rate-conversions.ods.xml",
    "features/interest-rate-conversions-expectations.json", ["content", "bindings"]);

public sealed class InterestRateConversionIntentTests(InterestRateConversionFixture fixture)
    : IClassFixture<InterestRateConversionFixture>
{
    [Theory]
    [InlineData("C1", "A2", "12", "bindings", "content")]
    [InlineData("D1", "A1", "0.12", "bindings", "content")]
    [InlineData("B2", "1E-300", "0", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

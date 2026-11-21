namespace Lokad.OdsOox.Tests;

public sealed class ConstantPrincipalInterestFixture() : SemanticFeatureFixture("constant-principal-interest.ods.xml",
    "features/constant-principal-interest-expectations.json", ["content", "bindings"]);

public sealed class ConstantPrincipalInterestIntentTests(ConstantPrincipalInterestFixture fixture)
    : IClassFixture<ConstantPrincipalInterestFixture>
{
    [Theory]
    [InlineData("B1", "A1", "0.08", "bindings", "content")]
    [InlineData("C1", "A2", "3", "bindings", "content")]
    [InlineData("C4", "100000000", "0", "content", "bindings")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

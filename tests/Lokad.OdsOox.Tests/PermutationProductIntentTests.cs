namespace Lokad.OdsOox.Tests;

public sealed class PermutationProductFixture() : SemanticFeatureFixture("permut-array-formulas.ods.xml",
    "features/permut-array-formulas-expectations.json", ["content", "calculations"]);

public sealed class PermutationProductIntentTests(PermutationProductFixture fixture) : IClassFixture<PermutationProductFixture>
{
    [Theory]
    [InlineData("D3", "+(1-_xlpm.u)", "+(2-_xlpm.u)")]
    [InlineData("D6", "_xlpm.u>170", "_xlpm.u>169")]
    [InlineData("E1", "#VALUE!", "0")]
    [InlineData("E6", "VSTACK", "HSTACK")]
    [InlineData("F3", ",2)))", ",3)))")]
    public Task CheckFactorsLimitAndShape(string cell, string token, string replacement)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, "calculations");
}

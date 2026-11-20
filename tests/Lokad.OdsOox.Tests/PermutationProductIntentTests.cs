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
    [InlineData("G9", "INDEX(A1:C3,0,1)", "INDEX(A1:C3,0,2)")]
    [InlineData("G10", "INDEX(A1:C3,2,0)", "INDEX(A1:C3,1,0)")]
    [InlineData("G11", "INDEX(A1:B3,0,0)", "INDEX(A1:B3,0,2)")]
    public Task CheckFactorsLimitAndShape(string cell, string token, string replacement)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, "calculations");
}

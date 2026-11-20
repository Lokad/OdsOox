namespace Lokad.OdsOox.Tests;

public sealed class PermutationArrayFormulaFixture() : SemanticFeatureFixture("permutationa-array-formulas.ods.xml",
    "features/permutationa-array-formulas-expectations.json", ["content", "calculations"]);

public sealed class PermutationArrayFormulaIntentTests(PermutationArrayFormulaFixture fixture) : IClassFixture<PermutationArrayFormulaFixture>
{
    [Theory]
    [InlineData("D6", "-0.5,1)", "+0.5,1)")]
    [InlineData("E1", "#VALUE!", "0")]
    [InlineData("D4", ",A3:A4,", ",A1:A2,")]
    public Task CheckRoundingShapeAndInputs(string cell, string token, string replacement)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, "calculations");
}

namespace Lokad.OdsOox.Tests;

public sealed class PowerMatrixFormulaFixture() : SemanticFeatureFixture("power-matrix-formulas.ods.xml",
    "features/power-matrix-formulas-expectations.json", ["content", "calculations"]);

public sealed class PowerMatrixFormulaIntentTests(PowerMatrixFormulaFixture fixture) : IClassFixture<PowerMatrixFormulaFixture>
{
    [Theory]
    [InlineData("D1", ",2,1)", ",3,1)")]
    [InlineData("D3", ",2,2)", ",2,1)")]
    [InlineData("D4", "MIN(", "MAX(")]
    public Task MatrixCalculationChecksDetectTheWrongOverlap(string cell, string token, string replacement)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, "calculations");
}

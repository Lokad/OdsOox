namespace Lokad.OdsOox.Tests;

public sealed class ParityRoundingFormulaFixture() : SemanticFeatureFixture("parity-rounding-formulas.ods.xml",
    "features/parity-rounding-formulas-expectations.json", ["content", "calculations"]);

public sealed class ParityRoundingFormulaIntentTests(ParityRoundingFormulaFixture fixture) : IClassFixture<ParityRoundingFormulaFixture>
{
    [Theory]
    [InlineData("B1", "+0.5", "+0", "calculations")]
    [InlineData("B5", "INDEX(A4:A5,2,1)", "INDEX(A4:A5,1,1)", "calculations")]
    [InlineData("C8", ",A8,", ",4,", "calculations")]
    [InlineData("B1", "4", "2", "content")]
    public Task SavedValuesAndRecalculationHaveIndependentChecks(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);
}

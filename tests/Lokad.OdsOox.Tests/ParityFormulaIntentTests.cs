namespace Lokad.OdsOox.Tests;

public sealed class ParityFormulaFixture() : SemanticFeatureFixture("parity-formulas.ods.xml",
    "features/parity-formulas-expectations.json", ["content", "calculations"]);

public sealed class ParityFormulaIntentTests(ParityFormulaFixture fixture) : IClassFixture<ParityFormulaFixture>
{
    [Theory]
    [InlineData("B2", ",A2,", ",2,", "calculations")]
    [InlineData("C4", "ISODD(", "ISEVEN(", "calculations")]
    [InlineData("C5", "INDEX(A5:A6,1,1)", "INDEX(A5:A6,2,1)", "calculations")]
    [InlineData("B1", "0", "1", "content")]
    public Task SavedLogicalsAndLiveParityHaveIndependentChecks(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);
}

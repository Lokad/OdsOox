namespace Lokad.OdsOox.Tests;

public sealed class DirectedRoundingFormulaFixture() : SemanticFeatureFixture("directed-rounding-formulas.ods.xml",
    "features/directed-rounding-formulas-expectations.json", ["content", "calculations"]);

public sealed class DirectedRoundingFormulaIntentTests(DirectedRoundingFormulaFixture fixture) : IClassFixture<DirectedRoundingFormulaFixture>
{
    [Theory]
    [InlineData("D1", ",C1,", ",0,", "calculations")]
    [InlineData("D1", "SIGN(_xlpm.dr.nval)<>SIGN(_xlpm.dr.sval)", "FALSE()", "calculations")]
    [InlineData("D2", "IF(_xlpm.dr.ratio<0.1,_xlpm.dr.ratio,_xlpm.dr.aapx)", "_xlpm.dr.ratio", "calculations")]
    [InlineData("D5", "IF(_xlpm.dr.sval=0,#VALUE!", "IF(_xlpm.dr.sval=0,0", "calculations")]
    [InlineData("D1", "-99", "-12", "content")]
    public Task PreserveLiveDirectionsAndIndependentSavedValues(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);
}

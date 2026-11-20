namespace Lokad.OdsOox.Tests;

public sealed class MultipleRoundingFormulaFixture() : SemanticFeatureFixture("multiple-rounding-formulas.ods.xml",
    "features/multiple-rounding-formulas-expectations.json", ["content", "calculations"]);

public sealed class MultipleRoundingFormulaIntentTests(MultipleRoundingFormulaFixture fixture) : IClassFixture<MultipleRoundingFormulaFixture>
{
    [Theory]
    [InlineData("C1", ",A1,", ",6.05,", "calculations")]
    [InlineData("C1", ",B1,", ",0.1,", "calculations")]
    [InlineData("C7", "AND(ISERROR(_xlpm.mr.vraw),NOT(ISREF(_xlpm.mr.vraw)))", "FALSE()", "calculations")]
    [InlineData("C1", "99", "6.1", "content")]
    public Task SavedValuesAndRecalculationHaveIndependentChecks(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);

    [Theory]
    [InlineData("D2", "=0,#VALUE!", "=0,#DIV/0!")]
    [InlineData("D14", "MIN(_xlpm.qt.aapx,", "MIN(_xlpm.qt.mag,")]
    public Task QuotientPreservesZeroDivisorsAndNearIntegerApproximation(string cell, string token, string replacement)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, "calculations");
}

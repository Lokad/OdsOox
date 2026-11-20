namespace Lokad.OdsOox.Tests;

public sealed class ElementaryMathFormulaFixture() : SemanticFeatureFixture("elementary-math-formulas.ods.xml",
    "features/elementary-math-formulas-expectations.json", ["content", "calculations"]);

public sealed class ElementaryMathFormulaIntentTests(ElementaryMathFormulaFixture fixture) : IClassFixture<ElementaryMathFormulaFixture>
{
    [Theory]
    [InlineData("C1", "<0,#VALUE!", "<0,#NUM!", "calculations")]
    [InlineData("D2", "NOT(_xlfn.ISFORMULA(_xlpm.math.nraw))", "FALSE()", "calculations")]
    [InlineData("C4", "(SIGN(STANDARDIZE(_xlpm.math.bval,1,1))=0)", "TRUE()", "calculations")]
    [InlineData("F5", "NOT(ISREF(_xlpm.math.braw))", "FALSE()", "calculations")]
    [InlineData("C6", ",A6:A9,", ",A6,", "calculations")]
    [InlineData("C1", "-99", "0", "content")]
    public Task DomainCoercionAndCachedContentHaveIndependentChecks(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);
}

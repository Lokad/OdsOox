namespace Lokad.OdsOox.Tests;

public sealed class MultinomialFormulaFixture() : SemanticFeatureFixture("multinomial-formulas.ods.xml",
    "features/multinomial-formulas-expectations.json", ["content", "bindings"]);

public sealed class MultinomialFormulaIntentTests(MultinomialFormulaFixture fixture) : IClassFixture<MultinomialFormulaFixture>
{
    [Theory]
    [InlineData("C1", ",A1,", ",A2,", "bindings", "content")]
    [InlineData("C1", ",B1,", ",B2,", "bindings", "content")]
    [InlineData("C5", ",A5:B5,", ",A5:C5,", "bindings", "content")]
    [InlineData("C1", "99", "56", "content", "bindings")]
    public Task SavedValuesAndLiveReferencesHaveIndependentChecks(string cell, string token, string replacement,
        string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);
}

namespace Lokad.OdsOox.Tests;

public sealed class UnicodeCharacterFixture() : SemanticFeatureFixture("unichar.ods.xml",
    "features/unichar-expectations.json", ["content", "calculations"]);

public sealed class UnicodeCharacterIntentTests(UnicodeCharacterFixture fixture) : IClassFixture<UnicodeCharacterFixture>
{
    [Theory]
    [InlineData("B1", "cached", "other cache", "content")]
    [InlineData("B1", ",A1,", ",65,", "calculations")]
    [InlineData("B3", ")*1024", ")*512", "calculations")]
    [InlineData("B6", "INDEX(A6:A7,1,1)", "INDEX(A6:A7,2,1)", "calculations")]
    public Task SavedValuesAndLiveCharactersHaveIndependentChecks(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);
}

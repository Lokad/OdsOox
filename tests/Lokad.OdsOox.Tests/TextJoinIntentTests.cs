namespace Lokad.OdsOox.Tests;

public sealed class TextJoinFixture() : SemanticFeatureFixture("text-join.ods.xml", "features/text-join-expectations.json", ["content", "calculations"]);

public sealed class TextJoinIntentTests(TextJoinFixture fixture) : IClassFixture<TextJoinFixture>
{
    [Theory]
    [InlineData("D1", "f", """_xlfn.TEXTJOIN(B5,C1*0+1,A1:B3,"tail")""", "calculations")]
    [InlineData("D2", "f", """_xlfn.TEXTJOIN(A5:B5,TRUE(),A1:B3,"different tail")""", "calculations")]
    [InlineData("D4", "f", """_xlfn.IFNA(_xlfn.TEXTJOIN("-",TRUE(),A1,C2),"north")""", "calculations")]
    [InlineData("D1", "v", "north;β;γ;🧮;tail", "content")]
    public Task SchemaValidEditsDistinguishLiveJoiningFromSavedValues(string address, string field, string replacement, string affectedIntent) =>
        fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, address, field, replacement, affectedIntent));
}

namespace Lokad.OdsOox.Tests;

public sealed class UnicodeFixture() : SemanticFeatureFixture("unicode.ods.xml", "features/unicode-expectations.json", ["content", "calculations"]);

public sealed class UnicodeIntentTests(UnicodeFixture fixture) : IClassFixture<UnicodeFixture>
{
    [Theory]
    [InlineData("B1", "f", "129518+0*LEN(A1)", "calculations")]
    [InlineData("B2", "f", """_xlfn.UNICODE("é"&A2)""", "calculations")]
    [InlineData("B8", "f", """ISERROR(_xlfn.UNICODE(A8&"x"))""", "calculations")]
    [InlineData("B9", "f", "_xlfn.IFNA(_xlfn.UNICODE(A9),65)", "calculations")]
    [InlineData("B1", "v", "129518", "content")]
    public Task SchemaValidEditsDistinguishLiveCodePointBehaviorFromSavedValues(string address, string field, string replacement, string affectedIntent) =>
        fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, address, field, replacement, affectedIntent));

    [Fact]
    public Task IsolatedHighSurrogatesUseTheirOwnCodePoint()
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, "B10", ",55296+QUOTIENT(", ",55297+QUOTIENT(", "calculations");
}

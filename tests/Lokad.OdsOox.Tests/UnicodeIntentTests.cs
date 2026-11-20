using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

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

    [Fact]
    public Task NumericDecodingUsesTheLiveCutoffWorksheet() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string helper = "xl/worksheets/sheet2.xml";
            var s = SpreadsheetPrintTests.S;
            var sheet = SpreadsheetFormulaTests.Read(zip, helper);
            var cutoff = sheet.Descendants(s + "v").ElementAt(2907);
            Assert.Equal("999999999999999.5", cutoff.Value);
            cutoff.Value = "1000000000000000";
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", helper, "xl/worksheets/edited-cutoffs.xml", "worksheet", sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Contains("B15: recalculated value differs from independent source intent.", ContentExpectations.Check(path, expected, "calculations"));
    });

    [Fact]
    public async Task CutoffWorksheetCannotCaptureAuthoredOrMissingSheets()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Entry"><table:table-column table:number-columns-repeated="3"/><table:table-row>
              <table:table-cell office:value-type="float" office:value="9E-15"/>
              <table:table-cell table:formula="of:=UNICODE([.A1])"/>
              <table:table-cell table:formula="of:=[$'_OdsOoxNumberCodePoints2'.$A$1]"/>
            </table:table-row></table:table>
            <table:table table:name="_odsooxnumbercodepoints"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
            var sheets = book.Descendants(s + "sheet").ToArray();
            Assert.Equal(["Entry", "_odsooxnumbercodepoints", "_OdsOoxNumberCodePoints3"], sheets.Select(sheet => (string?)sheet.Attribute("name")));
            Assert.Equal("veryHidden", (string?)sheets[2].Attribute("state"));
            Assert.Equal("'_OdsOoxNumberCodePoints3'!$A$1:$A$5545", Assert.Single(book.Descendants(s + "definedName")).Value);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyBoundValidationPredicatesProduceCutoffs(bool bound)
    {
        var binding = bound ? " table:content-validation-name=\"Rule\"" : "";
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:content-validations><table:content-validation table:name="Rule" table:base-cell-address="Entry.A1"
                table:condition="of:is-true-formula(UNICODE([.A1])=57)"/></table:content-validations>
            <table:table table:name="Entry"><table:table-column/><table:table-row>
              <table:table-cell{binding} office:value-type="float" office:value="9E-15"/>
            </table:table-row></table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
            Assert.Equal(bound ? 2 : 1, book.Descendants(s + "sheet").Count());
            Assert.Equal(bound ? 2 : 0, book.Descendants(s + "definedName").Count());
        });
    }
}

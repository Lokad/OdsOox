using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class SheetFunctionTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private const string GeneratedCount = "_OdsOox.GeneratedSheetCount";
    private const string GeneratedIndices = "_OdsOox.GeneratedSheetIndices";

    [Fact]
    public async Task SheetReferencesKeepTheirShapeAndWorkbookCountGroupsWithArithmetic()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Start">
              <table:table-row>
                <table:table-cell table:formula="of:=SHEET()" office:value-type="float" office:value="1"/>
                <table:table-cell table:formula="of:=SHEET(([$'Data 2'.$A$1]))" office:value-type="float" office:value="2"/>
                <table:table-cell table:formula="of:=SHEETS([$Start.$A$1:$'Data 2'.$B$2])" office:value-type="float" office:value="2"/>
                <table:table-cell table:formula="of:=2*SHEETS()" office:value-type="float" office:value="4"/>
              </table:table-row>
            </table:table>
            <table:table table:name="Data 2">
              <table:table-row>
                <table:table-cell table:formula="of:=NA()" office:value-type="string" office:string-value="#N/A"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formulas = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").Select(f => f.Value);
            Assert.Equal(["_xlfn.SHEET()", "_xlfn.SHEET('Data 2'!$A$1)",
                "_xlfn.SHEETS('Start:Data 2'!$A$1:$B$2)", "2*(_xlfn.SHEETS()-" + GeneratedCount + ")"], formulas);
            var name = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "definedName"));
            Assert.Equal(GeneratedCount, (string?)name.Attribute("name"));
            Assert.Equal("1", (string?)name.Attribute("hidden"));
            Assert.Equal("0", name.Value);
        });
    }

    [Fact]
    public async Task WorkbookNamesAndLiveValidationExcludeBothKindsOfHelperSheet()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Pick" table:condition="of:cell-content-is-in-list(&quot;x&quot;;&quot;y&quot;)"/>
              <table:content-validation table:name="Bound" table:base-cell-address="$Entry.$B$1"
                table:condition="of:cell-content-is-whole-number() and cell-content-is-between(1,SHEETS())"/>
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row>
                <table:table-cell table:content-validation-name="Pick" office:value-type="string" office:string-value="x"/>
                <table:table-cell table:content-validation-name="Bound" office:value-type="float" office:value="1"/>
                <table:table-cell table:formula="of:=UNICODE([.$A$1])" office:value-type="float" office:value="120"/>
                <table:table-cell table:formula="of:=SHEET([.$A$1]&amp;&quot;&quot;)" office:value-type="float" office:value="1"/>
              </table:table-row>
            </table:table>
            <table:named-expressions>
              <table:named-expression table:name="LiveCount" table:expression="of:=SHEETS()"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var hidden = book.Descendants(S + "sheet").Where(s => (string?)s.Attribute("state") == "veryHidden")
                .Select(s => (string?)s.Attribute("name") ?? throw new InvalidDataException()).ToArray();
            Assert.Equal(["_OdsOoxValidation", "_OdsOoxNumberCodePoints"], hidden);
            var names = book.Descendants(S + "definedName").ToDictionary(d => (string)d.Attribute("name")!, d => d.Value);
            Assert.Equal("2", names[GeneratedCount]);
            Assert.Equal("'_OdsOoxValidation'!$B$1:$B$2", names[GeneratedIndices]);
            Assert.Equal("(_xlfn.SHEETS()-" + GeneratedCount + ")", names["LiveCount"]);
            Assert.Contains(names, pair => pair.Key != "LiveCount" && pair.Value == names["LiveCount"]);
            var firstHelper = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            Assert.Equal(["_xlfn.SHEET('_OdsOoxValidation'!$A$1)", "_xlfn.SHEET('_OdsOoxNumberCodePoints'!$A$1)"],
                firstHelper.Descendants(S + "f").Select(f => f.Value));
        });
    }

    [Theory]
    [InlineData("SHEET(1;2)", ConversionFailure.InvalidInput)]
    [InlineData("SHEETS([.A2]~[.B2])", ConversionFailure.UnsupportedContent)]
    [InlineData("SHEET(IFERROR(NA();[.B2]))", ConversionFailure.UnsupportedContent)]
    public async Task RejectsMalformedCallsAndUnqualifiedReferenceSelections(string formula, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + formula, "float", "17"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

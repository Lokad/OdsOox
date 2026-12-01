using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class SheetFunctionTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private const string GeneratedCount = "_OdsOox.GeneratedSheetCount";
    private const string GeneratedIndices = "_OdsOox.GeneratedSheetIndices";

    [Fact]
    public async Task CellQueriesKeepScopeAndReturnAValueFromNamedRanges()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Start"><table:table-row>
              <table:table-cell table:formula="of:=CELL(&quot;SHEET&quot;;[$'Data 2'.$B$1:.$C$2])"
                office:value-type="float" office:value="2"/>
              <table:table-cell table:formula="of:=ISREF(CELL(&quot;CONTENTS&quot;;ScopedRange))"
                office:value-type="boolean" office:boolean-value="false"/>
            </table:table-row>
              <table:named-expressions>
                <table:named-range table:name="ScopedRange" table:base-cell-address="$Start.$A$1"
                  table:cell-range-address="$'Data 2'.$B$1:.$C$2"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Data 2"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formulas = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").Select(f => f.Value).ToArray();
            Assert.Equal(2, formulas.Length);
            Assert.Contains("_xlfn.SHEET('Data 2'!$B$1:$C$2)", formulas[0], StringComparison.Ordinal);
            Assert.Contains(GeneratedIndices, formulas[0], StringComparison.Ordinal);
            Assert.StartsWith("ISREF(_xlfn.LET(", formulas[1], StringComparison.Ordinal);
            Assert.Contains("INDEX(ScopedRange,1,1)", formulas[1], StringComparison.Ordinal);
            Assert.Contains("IF(ISBLANK(", formulas[1], StringComparison.Ordinal);
            Assert.Contains("IF(ISLOGICAL(", formulas[1], StringComparison.Ordinal);
            Assert.Contains("IFERROR(", formulas[1], StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task CellAddressesUseLiveWorksheetPositionsAndExcludeTheirHelperFromSheetQueries()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Main"><table:table-row>
              <table:table-cell table:formula="of:=CELL(&quot;ADDRESS&quot;;[$'Data.Set'.$B$2])"
                office:value-type="string" office:string-value="$'Data.Set'.$B$2"/>
              <table:table-cell table:formula="of:=CELL(&quot;ADDRESS&quot;;INDEX([.E10:.F11];1;2))"
                office:value-type="string" office:string-value="$F$10"/>
              <table:table-cell table:formula="of:=CELL(&quot;SHEET&quot;;[$'Data.Set'.$B$2])"
                office:value-type="float" office:value="2"/>
            </table:table-row></table:table>
            <table:table table:name="Data.Set"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="_OdsOoxAddressSheets"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formulas = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").Select(f => f.Value).ToArray();
            Assert.Equal(3, formulas.Length);
            Assert.Contains("ADDRESS(ROW('Data.Set'!$B$2),COLUMN('Data.Set'!$B$2))", formulas[0], StringComparison.Ordinal);
            Assert.Contains("_OdsOox.AddressSheetQualifiers,MATCH(", formulas[0], StringComparison.Ordinal);
            Assert.Contains("INDEX(E10:F11,1,2)", formulas[1], StringComparison.Ordinal);
            Assert.Contains(GeneratedIndices, formulas[2], StringComparison.Ordinal);

            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var sheets = workbook.Descendants(S + "sheet").ToArray();
            Assert.Equal(4, sheets.Length);
            Assert.Equal("_OdsOoxAddressSheets2", (string?)sheets[3].Attribute("name"));
            Assert.Equal("veryHidden", (string?)sheets[3].Attribute("state"));
            var names = workbook.Descendants(S + "definedName").ToDictionary(n => Assert.IsType<XAttribute>(n.Attribute("name")).Value, n => n.Value);
            Assert.Equal("'_OdsOoxAddressSheets2'!$A$1:$A$3", names["_OdsOox.AddressSheetPositions"]);
            Assert.Equal("'_OdsOoxAddressSheets2'!$C$1:$C$3", names["_OdsOox.AddressSheetQualifiers"]);
            Assert.Equal("'_OdsOoxAddressSheets2'!$B$1:$B$1", names[GeneratedIndices]);

            var helper = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet4.xml");
            var cells = helper.Descendants(S + "c").ToDictionary(c => Assert.IsType<XAttribute>(c.Attribute("r")).Value);
            Assert.Equal("IFERROR(_xlfn.SHEET('Data.Set'!$A:$XFD),0)", cells["A2"].Element(S + "f")?.Value);
            Assert.Contains("_xlfn.FORMULATEXT(A2)", cells["C2"].Element(S + "f")?.Value, StringComparison.Ordinal);
            Assert.Equal("_xlfn.SHEET('_OdsOoxAddressSheets2'!$A$1)", cells["B1"].Element(S + "f")?.Value);
        });
    }

    [Fact]
    public async Task CellSelectorsKeepTheirOrdinalAndErrorChecksInOneScope()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Main"><table:table-row>
              <table:table-cell table:formula="of:=CELL(&quot;ROW&quot;;IFNA(INDEX([.B3:.D7];IF([.E1];1;8);1);[.F9]))"
                office:value-type="float" office:value="3"/>
              <table:table-cell table:formula="of:=ISREF(CELL(&quot;CONTENTS&quot;;IF([.E1];[.B3];[.F9])))"
                office:value-type="boolean" office:boolean-value="false"/>
            </table:table-row></table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formulas = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").Select(f => f.Value).ToArray();
            Assert.Equal(2, formulas.Length);
            Assert.All(formulas, formula => Assert.Equal(2, formula.Split("_xlfn.LET(").Length));
            Assert.Contains("IF(E1,1,8)", formulas[0], StringComparison.Ordinal);
            Assert.Equal(2, formulas[0].Split("IF(E1,1,8)").Length);
            Assert.Contains("IF(ISREF(INDEX(B3:D7,", formulas[0], StringComparison.Ordinal);
            Assert.Contains("ROW(F9)", formulas[0], StringComparison.Ordinal);
            Assert.StartsWith("ISREF(_xlfn.LET(", formulas[1], StringComparison.Ordinal);
            Assert.Contains("ISLOGICAL(", formulas[1], StringComparison.Ordinal);
        });
    }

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
            var formulas = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").Select(f => f.Value).ToArray();
            Assert.Equal(4, formulas.Length);
            Assert.Contains("_xlfn.SHEET()", formulas[0], StringComparison.Ordinal);
            Assert.Contains("_xlfn.SHEET('Data 2'!$A$1)", formulas[1], StringComparison.Ordinal);
            Assert.Contains("_xlfn.SHEETS('Start:Data 2'!$A$1:$B$2)", formulas[2], StringComparison.Ordinal);
            Assert.Contains("_xlfn.SHEET('Start:Data 2'!$A$1:$B$2)", formulas[2], StringComparison.Ordinal);
            foreach (var formula in formulas.Take(3))
            {
                Assert.Contains(GeneratedIndices, formula, StringComparison.Ordinal);
                Assert.Contains("SUMPRODUCT(", formula, StringComparison.Ordinal);
            }
            Assert.Equal("2*(_xlfn.SHEETS()-" + GeneratedCount + ")", formulas[3]);
            var names = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
            Assert.Equal([GeneratedCount, GeneratedIndices], names.Select(n => (string?)n.Attribute("name")));
            Assert.All(names, n =>
            {
                Assert.Equal("1", (string?)n.Attribute("hidden"));
                Assert.Equal("0", n.Value);
            });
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
                <table:table-cell table:formula="of:=SHEET([.$A$1])" office:value-type="float" office:value="1"/>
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

    [Fact]
    public async Task WorksheetSpanCountSharesTheGeneratedChoiceSelector()
    {
        using var input = Input(Cell("of:=SHEETS(CHOOSE(IF([.A2]<2;1;2);[.A3];[.A4]))", "float", "1"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f")).Value;
            Assert.StartsWith("_xlfn.LET(", expression, StringComparison.Ordinal);
            Assert.Equal(0, expression.LastIndexOf("_xlfn.LET(", StringComparison.Ordinal));
            Assert.Contains("_xlfn.SHEETS(CHOOSE(", expression, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ErrorFallbacksKeepReferencesInLiveSheetQueries()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Entry">
              <table:table-row>
                <table:table-cell table:formula="of:=SHEET(IFERROR([.A2];[.B2]))"
                  office:value-type="float" office:value="1"/>
                <table:table-cell table:formula="of:=SHEETS(CHOOSE(2;[.A2];IFNA(NA();[.A2:$Tail.B2])))"
                  office:value-type="float" office:value="2"/>
              </table:table-row>
            </table:table>
            <table:table table:name="Tail"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formulas = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").Select(f => f.Value).ToArray();
            Assert.Equal(2, formulas.Length);
            Assert.Contains("ISERROR(A2)", formulas[0], StringComparison.Ordinal);
            Assert.Contains("_xlfn.SHEET(IF(", formulas[0], StringComparison.Ordinal);
            Assert.Contains("ISNA(NA())", formulas[1], StringComparison.Ordinal);
            Assert.Contains("_xlfn.SHEETS(CHOOSE(", formulas[1], StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn.IFNA(", formulas[1], StringComparison.Ordinal);
            Assert.All(formulas, formula => Assert.Contains(GeneratedIndices, formula, StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("SHEET(IF([.A2]<2;MOD(3;2);[.C2]))", "_xlfn.SHEET(IF(")]
    [InlineData("SHEETS(IFNA(NA();IF([.A2]<2;MOD(3;2);[.C2])))", "_xlfn.SHEETS(IF(")]
    public async Task ReusesComputedBranchesInLiveSheetQueries(string formula, string nativeQuery)
    {
        using var input = Input(Cell("of:=" + formula, "float", "1"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f")).Value;
            Assert.Contains(nativeQuery, expression, StringComparison.Ordinal);
            Assert.Contains("C2", expression, StringComparison.Ordinal);
            Assert.StartsWith("_xlfn.LET(", expression, StringComparison.Ordinal);
            Assert.Equal(0, expression.LastIndexOf("_xlfn.LET(", StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("SHEET(([.A2]:[.B2]):[.C2])", "MIN(_xlfn.SHEET(A2),_xlfn.SHEET(B2),_xlfn.SHEET(C2))")]
    [InlineData("2*SHEETS([.A2];[.B2];[.A2];[.C2];[.D2])",
        "2*SUM(_xlfn.SHEETS(A2),_xlfn.SHEETS(B2),_xlfn.SHEETS(A2),_xlfn.SHEETS(C2),_xlfn.SHEETS(D2))")]
    public async Task MeasuresRangeEnvelopesAndCountsEveryVariadicReference(string formula, string expected)
    {
        using var input = Input(Cell("of:=" + formula, "float", "1"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f")).Value;
            Assert.Contains(expected, expression, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("SHEETS([.A2:.B3]![.B2:.C4])", "ROWS(B2:C4)")]
    [InlineData("SHEET(IF([.A2]<2;[.A3:.A4];[.B3:.B4]):[.C5]![.C3:.C4])", "ROWS(IF(")]
    public async Task IntersectionsMeasureLiveGridBounds(string formula, string expected)
    {
        using var input = Input(Cell("of:=" + formula, "float", "1"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f")).Value;
            Assert.Contains(expected, expression, StringComparison.Ordinal);
            Assert.Contains("#NULL!", expression, StringComparison.Ordinal);
            Assert.Contains(GeneratedIndices, expression, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("SHEET([.A2]~[.A2])", "#VALUE!")]
    [InlineData("SHEETS(([.A2]~[.B2])![.A2])", "#NULL!")]
    [InlineData("SHEETS(([.A2]~[.C2]):[.B2])", "MAX(")]
    public async Task ReferenceListsRetainMultiplicityAndMeasureTheirEnvelope(string formula, string expected)
    {
        using var input = Input(Cell("of:=" + formula, "float", "1"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f")).Value;
            Assert.Contains(expected, expression, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ReferenceListProductsRespectTheFormulaLengthBound()
    {
        var list = string.Join('~', Enumerable.Repeat("[.A2]", 32));
        using var input = Input(Cell($"of:=SHEET(({list})!({list}))", "float", "1"), "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedInput);
    }

    [Theory]
    [InlineData("AREAS([.A2:.B3])", "_xlfn.SHEETS(A2:B3)")]
    [InlineData("AREAS([.A2]~[.A2])", ",2,#VALUE!)")]
    [InlineData("AREAS(([.A2]~[.B2])![.A2])", "#NULL!")]
    [InlineData("AREAS(IFNA(NA();[.A2]))", "_xlfn.SHEETS(IF(")]
    [InlineData("AREAS({1;2})", "#VALUE!")]
    public async Task AreaCountsReuseReferenceGeometryWithoutGeneratedSheetIndexes(string formula, string expected)
    {
        using var input = Input(Cell("of:=" + formula, "float", "1"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f")).Value;
            Assert.Contains(expected, expression, StringComparison.Ordinal);
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.Empty(workbook.Descendants(S + "definedName"));
        });
    }

    [Theory]
    [InlineData("SHEET(1;2)", ConversionFailure.InvalidInput)]
    [InlineData("AREAS()", ConversionFailure.InvalidInput)]
    [InlineData("AREAS([.A2];[.B2])", ConversionFailure.InvalidInput)]
    [InlineData("AREAS(IF(TRUE();[.A2]~[.B2];[.C2]))", ConversionFailure.UnsupportedContent)]
    [InlineData("AREAS(INDEX([.A2]~[.B2];1;1))", ConversionFailure.UnsupportedContent)]
    [InlineData("AREAS(INDEX(NamedArea;1;1))", ConversionFailure.UnsupportedContent)]
    [InlineData("SHEETS(IF(TRUE();[.A2]:[.B2];[.C2]);[.D2])", ConversionFailure.UnsupportedContent)]
    [InlineData("SHEET(IFERROR([.A2:.B2];[.C2]))", ConversionFailure.UnsupportedContent)]
    [InlineData("SHEETS(IFNA([.A2:.B2];[.C2]))", ConversionFailure.UnsupportedContent)]
    public async Task RejectsMalformedCallsAndUnqualifiedReferenceSelections(string formula, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + formula, "float", "17"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}

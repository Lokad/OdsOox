using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFilterEdgeTests
{
    private static readonly XNamespace S = SpreadsheetFilterTests.S;
    private static string Table(string rows) => "<table:table table:name=\"Entry\"><table:table-column table:number-columns-repeated=\"2\"/>" + rows + "</table:table>";
    private static MemoryStream Source(string before, string rows, string ranges) => SpreadsheetStyleTests.Package("", "", before + Table(rows) + "<table:database-ranges>" + ranges + "</table:database-ranges>");

    [Theory]
    [InlineData("table:condition-source=\"cell-range\" table:condition-source-range-address=\"Entry.A1:.B2\"")]
    [InlineData("table:target-range-address=\"Entry.A1:.B2\"")]
    [InlineData("table:display-duplicates=\"false\"")]
    public async Task AdvancedCopiedAndDistinctFiltersDoNotLeavePartialCriteria(string attributes)
    {
        var range = SpreadsheetFilterTests.Range(SpreadsheetFilterTests.Term(1, ">", "1", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2")
            .Replace("<table:filter>", "<table:filter " + attributes + ">", StringComparison.Ordinal);
        await SpreadsheetFilterTests.Lossy(Source("", SpreadsheetFilterTests.Header + SpreadsheetFilterTests.Data("Red", "5", ""), range),
            zip => Assert.Empty(SpreadsheetFilterTests.Auto(zip).Elements()));
    }

    [Fact]
    public async Task ASecondDatabaseFilterIsDiagnosedAndBothRangeNamesRemainAvailable()
    {
        var first = SpreadsheetFilterTests.Range(SpreadsheetFilterTests.Term(1, ">", "1", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2");
        var second = SpreadsheetFilterTests.Range(SpreadsheetFilterTests.Term(1, "<", "10", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2")
            .Replace("table:name=\"Data\"", "table:name=\"Extra\"", StringComparison.Ordinal);
        await SpreadsheetFilterTests.Lossy(Source("", SpreadsheetFilterTests.Header + SpreadsheetFilterTests.Data("Red", "5", ""), first + second),
            zip =>
            {
                Assert.Equal("greaterThan", (string?)SpreadsheetFilterTests.Auto(zip).Descendants(S + "customFilter").Single().Attribute("operator"));
                Assert.Equal(["Data", "Extra"], SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "definedName").Select(e => (string?)e.Attribute("name")));
            });
    }

    [Fact]
    public async Task DatabaseAliasCollisionsRequireLossAndKeepTheAuthoredDefinedName()
    {
        var definition = "<table:named-expressions><table:named-range table:name=\"Data\" table:cell-range-address=\"$Entry.$A$1\" table:base-cell-address=\"$Entry.$A$1\"/></table:named-expressions>";
        await SpreadsheetFilterTests.Lossy(Source(definition, SpreadsheetFilterTests.Header,
            SpreadsheetFilterTests.Range("", "table:display-filter-buttons=\"true\"", "Entry.A1:.B1")),
            zip => Assert.EndsWith("!$A$1", SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "definedName").Single().Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task MergedDataAndTypedEmptyStringsHaveExplicitUnqualifiedMappingDiagnostics()
    {
        var merged = "<table:table-row><table:table-cell office:value-type=\"float\" office:value=\"5\" table:number-columns-spanned=\"2\"/><table:covered-table-cell/></table:table-row>";
        await SpreadsheetFilterTests.Lossy(SpreadsheetFilterTests.Source(SpreadsheetFilterTests.Header + merged,
            SpreadsheetFilterTests.Term(0, ">", "1", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2"),
            zip => Assert.Equal("A2:B2", (string?)SpreadsheetPrintTests.Sheet(zip).Descendants(S + "mergeCell").Single().Attribute("ref")));
        await SpreadsheetFilterTests.Lossy(SpreadsheetFilterTests.Source(SpreadsheetFilterTests.Header + SpreadsheetFilterTests.Data("", "5", ""),
            SpreadsheetFilterTests.Term(0, "empty", "", "text"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2"),
            zip => Assert.Equal("inlineStr", (string?)SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "A2").Attribute("t")));
    }

    [Fact]
    public async Task AHeaderMergeExtendingIntoFilteredDataIsAlsoDiagnosed()
    {
        var rows = "<table:table-row><table:table-cell table:number-rows-spanned=\"2\" office:value-type=\"string\"><text:p>Name</text:p></table:table-cell><table:table-cell office:value-type=\"string\"><text:p>Amount</text:p></table:table-cell></table:table-row>"
            + "<table:table-row><table:covered-table-cell/><table:table-cell office:value-type=\"float\" office:value=\"5\"/></table:table-row>";
        await SpreadsheetFilterTests.Lossy(SpreadsheetFilterTests.Source(rows, SpreadsheetFilterTests.Term(1, ">", "1", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2"),
            zip => Assert.Equal("A1:A2", (string?)SpreadsheetPrintTests.Sheet(zip).Descendants(S + "mergeCell").Single().Attribute("ref")));
    }

    [Theory]
    [InlineData(32)]
    [InlineData(10000)]
    public async Task OversizedSheetReferencesFailBeforeAnUnboundedDiagnosticLocationIsRetained(int length)
    {
        using var input = SpreadsheetFilterTests.Source(SpreadsheetFilterTests.Header, "", "table:display-filter-buttons=\"true\"", new string('A', length) + ".A1:.B1");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); Assert.Null(error.Diagnostic.Sheet); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task AWholeHeightBlankRegionKeepsItsBoundsWithoutEvaluatingOrExpandingRows()
    {
        using var input = SpreadsheetFilterTests.Source(SpreadsheetFilterTests.Header + "<table:table-row table:number-rows-repeated=\"1048575\"><table:table-cell table:number-columns-repeated=\"2\"/></table:table-row>",
            SpreadsheetFilterTests.Term(0, "!empty", "", "text"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B1048576");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            Assert.Equal("A1:B1048576", (string?)SpreadsheetFilterTests.Auto(zip).Attribute("ref"));
            Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "row"));
        });
    }

    [Theory]
    [InlineData("office:value-type=\"float\" office:value=\"0.25\"")]
    [InlineData("office:value-type=\"percentage\" office:value=\"0.25\"")]
    [InlineData("office:value-type=\"currency\" office:value=\"0.25\" office:currency=\"USD\"")]
    public async Task NumericCriteriaUseScalarValuesForPlainPercentAndCurrencyCaches(string attributes)
    {
        var row = "<table:table-row><table:table-cell office:value-type=\"string\"><text:p>Red</text:p></table:table-cell><table:table-cell " + attributes + "/></table:table-row>";
        using var input = SpreadsheetFilterTests.Source(SpreadsheetFilterTests.Header + row, SpreadsheetFilterTests.Term(1, ">", "0.2", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            Assert.Equal("0.2", (string?)SpreadsheetFilterTests.Auto(zip).Descendants(S + "customFilter").Single().Attribute("val"));
            Assert.Equal("0.25", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "B2").Element(S + "v")?.Value);
        });
    }

    [Theory]
    [InlineData("office:value-type=\"date\" office:date-value=\"2026-11-13\"")]
    [InlineData("office:value-type=\"time\" office:time-value=\"PT12H\"")]
    [InlineData("office:value-type=\"boolean\" office:boolean-value=\"true\"")]
    public async Task TemporalAndBooleanFilterCoercionNeedsExplicitLoss(string attributes)
    {
        var row = "<table:table-row><table:table-cell office:value-type=\"string\"><text:p>Red</text:p></table:table-cell><table:table-cell " + attributes + "/></table:table-row>";
        await SpreadsheetFilterTests.Lossy(SpreadsheetFilterTests.Source(SpreadsheetFilterTests.Header + row,
            SpreadsheetFilterTests.Term(1, ">", "1", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2"),
            zip => Assert.Equal("1", (string?)SpreadsheetFilterTests.Auto(zip).Descendants(S + "customFilter").Single().Attribute("val")));
    }

    [Fact]
    public async Task FilteringPrintSetupValidationLinksAndNotesShareOneOrderedWorksheet()
    {
        var rows = SpreadsheetFilterTests.Header + "<table:table-row><table:table-cell table:content-validation-name=\"Len\" office:value-type=\"string\"><office:annotation><text:p>note</text:p></office:annotation><text:p><text:a xlink:href=\"https://example.invalid/\">Red</text:a></text:p></table:table-cell><table:table-cell office:value-type=\"float\" office:value=\"5\"/></table:table-row>";
        var definition = "<table:content-validations><table:content-validation table:name=\"Len\" table:condition=\"of:cell-content-text-length() &lt; 10\"/></table:content-validations>";
        var table = Table(rows).Replace("table:name=\"Entry\"", "table:name=\"Entry\" table:style-name=\"Sheet\"", StringComparison.Ordinal);
        using var input = SpreadsheetStyleTests.Package(SpreadsheetPrintTests.Definitions(SpreadsheetPrintTests.Letter),
            "<office:automatic-styles><style:style style:name=\"Sheet\" style:family=\"table\" style:parent-style-name=\"Base\"/></office:automatic-styles>",
            definition + table + "<table:database-ranges>" + SpreadsheetFilterTests.Range(SpreadsheetFilterTests.Term(1, ">", "1", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:.B2") + "</table:database-ranges>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var sheet = SpreadsheetPrintTests.Sheet(zip); var properties = sheet.Elements(S + "sheetPr").Single();
            Assert.Equal("1", (string?)properties.Attribute("filterMode")); Assert.Single(properties.Elements(S + "pageSetUpPr"));
            Assert.Single(sheet.Elements(S + "autoFilter")); Assert.Single(sheet.Descendants(S + "dataValidation")); Assert.Single(sheet.Descendants(S + "hyperlink"));
            Assert.Single(sheet.Elements(S + "legacyDrawing")); Assert.Single(sheet.Elements(S + "pageSetup"));
        });
    }
}

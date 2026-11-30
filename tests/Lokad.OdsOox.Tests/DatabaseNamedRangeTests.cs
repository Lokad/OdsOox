using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DatabaseNamedRangeTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public async Task AbsoluteNamedExpressionsSupplyDatabaseAndCriteriaGeometry()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DGET(Data_Bank;2;Query_Bank)"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="Data_Bank" table:expression="of:=([$Data.$C$1:.$D$4])"/>
              <table:named-expression table:name="Query_Bank" table:expression="[$Data.$F$1:.$F$2]"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(package)).Element(S + "f")!.Value;
        Assert.Contains("Data_Bank", formula, StringComparison.Ordinal);
        Assert.Contains("Query_Bank", formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuthoredDatabaseNamesKeepBothOperandsLiveAlongsideAutoFilter()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DGET(Data_Bank;2;Query_Bank)"/>
            </table:table-row></table:table>
            <table:database-ranges>
              <table:database-range table:name="Data_Bank" table:target-range-address="$Data.$C$1:.$D$4" table:display-filter-buttons="true"/>
              <table:database-range table:name="Query_Bank" table:target-range-address="$Data.$F$1:.$F$2"/>
            </table:database-ranges>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var definitions = workbook.Descendants(S + "definedName").ToDictionary(name => (string)name.Attribute("name")!, name => name.Value);
        Assert.Equal("'Data'!$C$1:$D$4", definitions["Data_Bank"]);
        Assert.Equal("'Data'!$F$1:$F$2", definitions["Query_Bank"]);
        var sheet = SpreadsheetFormulaTests.Read(package, "xl/worksheets/sheet1.xml");
        Assert.Equal("C1:D4", (string?)Assert.Single(sheet.Descendants(S + "autoFilter")).Attribute("ref"));
        var formula = Assert.Single(sheet.Descendants(S + "f")).Value;
        Assert.Contains("Data_Bank", formula, StringComparison.Ordinal);
        Assert.Contains("Query_Bank", formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DatabaseAliasCannotGiveFixedBoundsToCollidingScalarName()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=DGET(Data_Bank;2;[.F1:.F2])" office:value-type="float" office:value="999"/>
            </table:table-row></table:table>
            <table:named-expressions><table:named-expression table:name="Data_Bank" table:expression="of:=2"/></table:named-expressions>
            <table:database-ranges>
              <table:database-range table:name="Data_Bank" table:target-range-address="$Data.$C$1:.$D$4"/>
            </table:database-ranges>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("fixed cell range in its visible scope", StringComparison.Ordinal));
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("collides with a native defined name", StringComparison.Ordinal));
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        Assert.Equal("2", Assert.Single(workbook.Descendants(S + "definedName")).Value);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(package));
        Assert.Null(cell.Element(S + "f"));
        Assert.Equal("999", cell.Element(S + "v")?.Value);
    }

    [Fact]
    public async Task QualifiedWorkbookRangeUsesOneHiddenAliasInTheUnshadowedWorksheet()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Report">
              <table:table-row>
                <table:table-cell table:formula="of:=DGET('Neutral'.Data_Bank;2;Query_Bank)"/>
                <table:table-cell table:formula="of:=DCOUNT('neutral'.DATA_BANK;'Neutral'.Data_Bank;Query_Bank)"/>
              </table:table-row>
              <table:named-expressions>
                <table:named-range table:name="Data_Bank" table:cell-range-address="$Report.$F$1:.$G$4"/>
                <table:named-range table:name="Query_Bank" table:cell-range-address="$Report.$J$1:.$J$2"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Neutral"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Data_Bank" table:cell-range-address="$Neutral.$A$1:.$B$4"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(package, "xl/workbook.xml");
        var alias = Assert.Single(workbook.Descendants(S + "definedName"), name => (string?)name.Attribute("hidden") == "1");
        var name = (string?)alias.Attribute("name");
        Assert.False(string.IsNullOrEmpty(name));
        Assert.Equal("1", (string?)alias.Attribute("localSheetId"));
        Assert.Equal("Data_Bank", alias.Value, ignoreCase: true);
        var formulas = SpreadsheetFormulaTests.Cells(package).SelectMany(cell => cell.Elements(S + "f")).ToArray();
        Assert.Equal(2, formulas.Length);
        Assert.All(formulas, formula => Assert.Contains("'Neutral'!" + name, formula.Value, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Neutral")]
    [InlineData("Missing")]
    public async Task QualifiedScalarShadowOrMissingSheetCannotBorrowWorkbookRange(string qualifier)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:calculation-settings table:use-regular-expressions="false"/>
            <table:table table:name="Report"><table:table-row>
              <table:table-cell table:formula="of:=DGET('{qualifier}'.Data_Bank;2;[$Report.$J$1:.$J$2])" office:value-type="float" office:value="999"/>
            </table:table-row></table:table>
            <table:table table:name="Neutral">
              <table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions><table:named-expression table:name="Data_Bank" table:expression="of:=2"/></table:named-expressions>
            </table:table>
            <table:named-expressions><table:named-range table:name="Data_Bank" table:cell-range-address="$Report.$A$1:.$B$4"/></table:named-expressions>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failed = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failed.Failure);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("A1", diagnostic.Cell);
        Assert.Contains("fixed cell range in its visible scope", diagnostic.Message, StringComparison.Ordinal);
    }
}

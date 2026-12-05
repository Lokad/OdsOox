using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class LiteralSearchFixture() : SearchFixture("literal");

public class SearchFixture(string mode) : SemanticFeatureFixture("search-" + mode + ".ods.xml",
    "features/search-" + mode + "-expectations.json", ["content", "calculations"]);

public sealed class SearchIntentTests(LiteralSearchFixture fixture) : IClassFixture<LiteralSearchFixture>
{
    [Theory]
    [InlineData("wildcard")]
    [InlineData("regex-literal")]
    public async Task NativeSearchAndEditsFollowTheWorkbookMode(string mode)
    {
        var modeFixture = new SearchFixture(mode);
        try { await modeFixture.InitializeAsync(); }
        finally { await modeFixture.DisposeAsync(); }
    }

    [Theory]
    [InlineData("A1", "f", "SEARCH(B1,C1,D1)", "calculations")]
    [InlineData("A4", "f", "SEARCH(\"x\",C4,D4)", "calculations")]
    [InlineData("A6", "f", "SEARCH(B6,C6)", "calculations")]
    [InlineData("A7", "f", "IFERROR(SEARCH(\"\",C7,D7),0)", "calculations")]
    [InlineData("A1", "v", "7", "content")]
    public Task SavedValuesAndLiveSearchAreIndependent(string cell, string field, string replacement, string affected)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, cell, field, replacement, affected));

    [Fact]
    public Task RemovingTheCompatibilityRequestPreservesLiveSupplementaryCharacterPositions()
        => fixture.WithCopyAsync((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/workbook.xml";
                var workbook = SpreadsheetFormulaTests.Read(zip, part);
                XNamespace compatibility = "http://schemas.microsoft.com/office/spreadsheetml/2024/workbookCompatibilityVersion";
                var version = Assert.Single(workbook.Descendants(compatibility + "version"));
                Assert.Equal("2", (string?)version.Attribute("setVersion"));
                Assert.IsType<XElement>(version.Parent?.Parent).Remove();
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                workbook.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expectations, "content"));
            Assert.Empty(ContentExpectations.Check(path, expectations, "calculations"));
        });
}

public sealed class SearchFormulaTests
{
    [Theory]
    [InlineData(false, false, "SEARCH([.B1];[.C1];[.D1])", "IF(IF(", true, false)]
    [InlineData(false, true, "SEARCH([.B1];[.C1];[.D1])", "IF(IF(", true, true)]
    [InlineData(false, true, "SEARCH([.B1];[.C1])", "IF(IF(", false, true)]
    [InlineData(false, false, "SEARCH(\"b\";[.C1];[.D1])", "IF(IF(", true, false)]
    [InlineData(false, true, "SEARCH(\"*b\";[.C1];[.D1])", "IF(IF(", true, true)]
    [InlineData(false, true, "SEARCH(\"b\";[.C1];[.D1])", "IF(IF(", true, false)]
    [InlineData(false, false, "SEARCH(\"\";[.C1];[.D1])", "IF(ISERROR(TRUNC(", true, false)]
    [InlineData(true, false, "SEARCH(\"b\";[.C1];[.D1])", "SEARCH(", false, false)]
    [InlineData(false, false, "SEARCH(NA();[.C1];[.D1])", "_xlfn.LET(", false, false)]
    [InlineData(false, false, "SEARCH([.B1:.B1];[.C1];[.D1])", "_xlfn.LET(", false, false)]
    [InlineData(false, false, "IFERROR(SEARCH(\"b\";[.C1];[.D1]);0)", "IFERROR(IF(IF(", true, false)]
    [InlineData(false, true, "IFERROR(SEARCH([.B1];[.C1]);-11)", "IFERROR(IF(IF(", false, true)]
    [InlineData(false, true, "IFERROR(SEARCH(\"?b\";[.C1];[.D1]);999)", "IFERROR(IF(IF(", true, true)]
    [InlineData(false, false, "IFERROR(SEARCH(\"b\";[.C1];[.D1]);[.E1])", "IFERROR(SEARCH(", false, false)]
    [InlineData(false, false, "IFERROR(SEARCH(\"b\";[.C1];[.D1])+1;0)", "IFERROR(SEARCH(", false, false)]
    [InlineData(false, false, "IFERROR(SEARCH(\"b\";[.C1];[.D1]);0)+1", "IFERROR(SEARCH(", false, false)]
    [InlineData(false, false, "ISNUMBER(SEARCH(\"b\";[.C1];[.D1]))", "ISNUMBER(IF(IF(", true, false)]
    [InlineData(false, true, "ISNUMBER(SEARCH([.B1];[.C1]))", "ISNUMBER(IF(IF(", false, true)]
    [InlineData(false, true, "ISNUMBER(SEARCH(\"?b\";[.C1];[.D1]))", "ISNUMBER(IF(IF(", true, true)]
    [InlineData(false, false, "ISNUMBER(SEARCH(\"b\";[.C1];[.D1])+1)", "ISNUMBER(SEARCH(", false, false)]
    [InlineData(false, false, "ISNUMBER(SEARCH(\"b\";[.C1];[.D1]))+1", "ISNUMBER(SEARCH(", false, false)]
    [InlineData(true, false, "ISNUMBER(SEARCH(\"b\";[.C1];[.D1]))", "ISNUMBER(SEARCH(", false, false)]
    public async Task OrdinaryReferenceSearchKeepsOperandPrecedence(bool regex, bool wildcard, string source, string prefix,
        bool explicitGuard, bool scalarWildcard)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:calculation-settings table:use-regular-expressions="{{(regex ? "true" : "false")}}"
              table:use-wildcards="{{(wildcard ? "true" : "false")}}"/>
            <table:table table:name="Search">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="2"
                  table:formula="of:={{System.Security.SecurityElement.Escape(source)}}"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var sheet = SpreadsheetPrintTests.S;
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(sheet + "f")).Value;
            Assert.StartsWith(prefix, formula, StringComparison.Ordinal);
            Assert.Equal(explicitGuard, formula.Contains("SEARCH(\"x\",\"x\",0),IF(ISERROR(C1),C1,", StringComparison.Ordinal));
            Assert.Equal(explicitGuard, formula.Contains("IF(ISTEXT(D1),IF(TRIM(D1)=\"TRUE\",1,IF(TRIM(D1)=\"FALSE\",0,D1)),D1))", StringComparison.Ordinal));
            Assert.Equal(prefix.Contains("IF(IF(", StringComparison.Ordinal), formula.Contains("LEN(_xlfn.UNICHAR(128512))=2", StringComparison.Ordinal));
            Assert.Equal(scalarWildcard, formula.Contains("_xlfn.REGEXEXTRACT(", StringComparison.Ordinal));
            if (scalarWildcard)
            {
                Assert.Contains("IF(OR(_xlpm.searchPos.length=0,LEN(", formula, StringComparison.Ordinal);
                Assert.Contains(")>4679),SEARCH(", formula, StringComparison.Ordinal);
                Assert.Contains(",_xlpm.searchPos.subject" + (explicitGuard ? ",_xlpm.searchPos.ordinal)" : ")"),
                    formula, StringComparison.Ordinal);
                Assert.Contains("IF(SUM(_xlpm.searchPos.width)>_xlpm.searchPos.length,", formula, StringComparison.Ordinal);
                Assert.Contains("_xlfn.REGEXTEST(", formula, StringComparison.Ordinal);
            }
            Assert.Equal("2", cell.Element(sheet + "v")?.Value);
        });
    }

    [Theory]
    [InlineData("SEARCH(\"a\")", ConversionFailure.InvalidInput)]
    [InlineData("SEARCH(;\"abc\")", ConversionFailure.InvalidInput)]
    [InlineData("SEARCH(\"a.b\";\"abc\")", ConversionFailure.UnsupportedContent)]
    [InlineData("SEARCH([.B1];\"abc\")", ConversionFailure.UnsupportedContent)]
    [InlineData("SEARCH(\"a\";[.B1:.B2]&\"c\")", ConversionFailure.UnsupportedContent)]
    [InlineData("SEARCH(\"a\";[.B1]~[.B2])", ConversionFailure.UnsupportedContent)]
    public async Task ShapeAndPatternFailuresUseTheSharedPolicies(string formula, ConversionFailure failure)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "999");
        using var input = SpreadsheetFormulaTests.Input(cell, "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Equal(0, budget.Current);
        if (failure == ConversionFailure.InvalidInput) { return; }

        using var lossyInput = SpreadsheetFormulaTests.Input(cell, "");
        using var lossyOutput = new MemoryStream();
        sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(lossyInput, lossyOutput, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("SEARCH", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(lossyOutput, ZipArchiveMode.Read, true);
        var s = SpreadsheetPrintTests.S;
        var converted = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(converted.Element(s + "f"));
        Assert.Equal("999", converted.Element(s + "v")?.Value);
        Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "extLst"));
    }
}

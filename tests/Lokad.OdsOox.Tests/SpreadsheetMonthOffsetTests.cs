using System.IO.Compression;
using System.Text.Json;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class MonthOffsetFixture() : SemanticFeatureFixture(
    "month-offsets.ods.xml", "features/month-offsets-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetMonthOffsetTests(MonthOffsetFixture fixture) : IClassFixture<MonthOffsetFixture>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task MonthEndCalculationAndStoredResultFailIndependently(bool editFormula) => fixture.WithCopyAsync((path, expected) =>
    {
        const string part = "xl/worksheets/sheet1.xml";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var s = SpreadsheetPrintTests.S;
            var xml = SpreadsheetFormulaTests.Read(zip, part);
            var cell = xml.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "E10");
            var changed = cell.Element(s + (editFormula ? "f" : "v")) ?? throw new InvalidDataException("Missing month-end formula or cache.");
            if (editFormula)
            {
                Assert.Contains("EOMONTH(", changed.Value);
                changed.Value = changed.Value.Replace("EOMONTH(", "EDATE(", StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/active.xml", "worksheet", xml);
            }
            else
            {
                changed.Value = "0";
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                xml.Save(stream);
            }
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, editFormula ? "content" : "calculations"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, editFormula ? "calculations" : "content"));
    });
}

public sealed class SpreadsheetMonthOffsetBoundaryTests
{
    [Theory]
    [InlineData("EDATE(DATE(1900;1;31);1)", "number", "60")]
    [InlineData("EOMONTH(EDATE(DATE(2024;1;31);1);1)", "number", "45382")]
    [InlineData("EDATE((-1.75);0.9)", "number", "-1")]
    [InlineData("EDATE(60;NA())", "error", "#N/A")]
    [InlineData("EOMONTH(1/0;NA())", "error", "#DIV/0!")]
    [InlineData("EDATE(\"0000-12-31\";0)", "error", "#VALUE!")]
    [InlineData("EOMONTH(60;\"\")", "error", "#VALUE!")]
    public async Task ScalarOffsetsComposeAndRespectTheirErrorOrder(string formula, string type, string value)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "");
        await CheckCalculationAsync(source, type, value, 1);
    }

    [Theory]
    [InlineData("EDATE(DATE(2024;1;31);EDATE(1;0))", "number", "45351", 1)]
    [InlineData("EDATE(DATE(2024;1;31);-(EDATE(1;0)))", "number", "45291", 1)]
    [InlineData("DATE(EDATE(32;1);1;1)", "number", "21916", 1)]
    [InlineData("DATE(DATE(1900;2;28);1;1)", "number", "21916", 1)]
    [InlineData("EDATE(61;IF(FALSE();DATE(1/0;1;1);1))", "number", "92", 1)]
    [InlineData("EDATE(DATE(NA();1;1);EDATE(1/0;0))", "error", "#N/A", 1)]
    public async Task GeneratedCalendarArgumentsKeepTheirScopesAndErrorOrder(string formula, string type, string value, int letCalls)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "");
        await CheckCalculationAsync(source, type, value, letCalls);
    }

    [Theory]
    [InlineData("EDATE(61;IF(TRUE();DATE(1/0;1;1);1))", "error", "#DIV/0!")]
    [InlineData("EDATE(61;IF(NA();DATE(1/0;1;1);EDATE(1/0;0)))", "error", "#N/A")]
    [InlineData("EDATE(1/0;IF(NA();DATE(1900;1;1);1))", "error", "#DIV/0!")]
    [InlineData("EDATE(IF(FALSE();DATE(1/0;1;1);\"2024-01-31\");1)", "number", "45351")]
    [InlineData("EDATE(61;IF(FALSE();IF(1/0;DATE(1/0;1;1);EDATE(1/0;0));1))", "number", "92")]
    public async Task ComposedBranchesKeepErrorsAndCoercionLocal(string formula, string type, string value)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "");
        await CheckCalculationAsync(source, type, value, 1);
    }

    [Fact]
    public async Task ARangePredicateRetainsItsOriginalConditionalScope()
    {
        using var source = SpreadsheetFormulaTests.Input(
            SpreadsheetFormulaTests.Cell("of:=EDATE(61;IF([.B1:.B2];DATE(1900;1;1);1))", "float", "987.125"), "");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        Assert.Equal(2, LetCount(zip));
    }

    [Fact]
    public async Task ProvenNumericDateDoesNotUseAnExplicitTextYearWindow()
    {
        using var source = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:null-year="1950"/>
            <table:table table:name="Formulas"><table:table-row>
              <table:table-cell office:value-type="float" office:value="987.125" table:formula="of:=EDATE(DATE(45;1;31);1)"/>
            </table:table-row></table:table>
            """);
        await CheckCalculationAsync(source, "number", "53021", 1); // 2045-02-28
    }

    [Fact]
    public async Task InvocationScopesIgnoreWhitespace()
    {
        using var compact = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=EDATE(DATE(1900;1;31);EDATE(1;0))", "float", "987.125"), "");
        using var spaced = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=EDATE( DATE( 1900 ; 1 ; 31 ) ; EDATE( 1 ; 0 ) )", "float", "987.125"), "");
        using var first = await SpreadsheetFormulaTests.Convert(compact);
        using var second = await SpreadsheetFormulaTests.Convert(spaced);
        Assert.Equal(first.ToArray(), second.ToArray());
    }

    [Theory]
    [InlineData("EDATE()")]
    [InlineData("EDATE(1;)")]
    [InlineData("EOMONTH(;1)")]
    [InlineData("EOMONTH(1;2;3)")]
    public async Task InvalidArityFailsUnderBothPolicies(string formula)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                source, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("EDATE([.B1:.B2];1)", "")]
    [InlineData("EOMONTH(60;[.B1:.B2])", "")]
    [InlineData("EDATE(60;1)", "<table:calculation-settings><table:null-date table:date-value=\"1904-01-01\"/></table:calculation-settings>")]
    [InlineData("EOMONTH([.B1];1)", "<table:calculation-settings table:null-year=\"1950\"/>")]
    public async Task UnsupportedOffsetsRequireLossPermissionAndRetainCache(string formula, string settings)
    {
        using var source = SpreadsheetStyleTests.Package("", "", settings + """
            <table:table table:name="Formulas"><table:table-row>
              <table:table-cell office:value-type="float" office:value="987.125" table:formula="of:=
            """ + formula + "\"/></table:table-row></table:table>");
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, strict, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        source.Position = 0;
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("987.125", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
    }

    [Fact]
    public async Task AdmissionFailuresRefundMonthOffsetBindings()
    {
        using var source = SpreadsheetFormulaTests.Input(
            SpreadsheetFormulaTests.Cell("of:=EDATE(DATE([.B1];1;31);IF([.C1]>0;EDATE(1;0);1))", "float", "987.125"), "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static async Task CheckCalculationAsync(MemoryStream source, string type, string value, int letCalls)
    {
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true))
        { Assert.Equal(letCalls, LetCount(zip)); }
        var intent = JsonSerializer.SerializeToElement(new { sheet = "Formulas" });
        var expectations = JsonSerializer.SerializeToElement(new
        {
            data = new[] { new { sheet = "Formulas", bounds = new[] { 1, 1, 1, 1 } } },
            cases = new[] { new { cell = "A1", type, value, ranges = Array.Empty<object>() } }
        });
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ArrayCalculationExpectations.Check(path, intent, expectations));
        });
    }

    private static int LetCount(ZipArchive zip)
    {
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var formula = (string?)cell.Element(SpreadsheetPrintTests.S + "f") ?? throw new InvalidDataException("Missing calendar formula.");
        return formula.Split("_xlfn.LET(", StringSplitOptions.None).Length - 1;
    }
}

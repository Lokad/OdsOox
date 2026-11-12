using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFormulaAdmissionTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EarlyCalendarsAndFormulasCannotSilentlyRecalculateAcrossDateSystems(bool dateFirst, bool lossy)
    {
        var date = SpreadsheetFormulaTests.Cell("of:=2", "date", "1900-01-01");
        // Check both an early formula cache and an early input read before a formula.
        var ordinary = SpreadsheetFormulaTests.Cell("of:=2+3", "float", "5");
        if (dateFirst) { date.Attribute("formula")?.Remove(); }
        using var input = SpreadsheetFormulaTests.Input(dateFirst ? new[] { date, ordinary } : new[] { ordinary, date }, "");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, new MemoryStream(),
            new(lossy ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("date-system-aware dependency", error.Diagnostic.Message);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentFeatureExpectationsCatchSchemaValidCacheAndNameChanges(bool mutateName)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures", "features");
        var source = Path.Combine(Path.GetTempPath(), "OdsOox-formulas-" + Guid.NewGuid().ToString("N") + ".ods");
        var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(root, "formulas.ods.xml"), source);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source));
            using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray());
            var expectations = Path.Combine(root, "expectations.json");
            Assert.Empty(TargetValidation.Validate(target));
            foreach (var fixture in new[] { "formulas", "formula-inputs", "formula-quoted" }) { Assert.Empty(ContentExpectations.Check(target, expectations, fixture)); }
            using (var zip = ZipFile.Open(target, ZipArchiveMode.Update))
            {
                var part = mutateName ? "xl/workbook.xml" : "xl/worksheets/sheet3.xml";
                var document = SpreadsheetFormulaTests.Read(zip, part);
                if (mutateName) { document.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == "Rate" && n.Attribute("localSheetId") is null).Value = "0.9"; }
                else { document.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "D2").Element(S + "v")?.SetValue("0.9"); }
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                document.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(target));
            Assert.Equal(mutateName ? "Defined-name scope/expression differs." : "D2: numeric/cached value differs.", Assert.Single(ContentExpectations.Check(target, expectations, "formulas")));
        }
        finally { File.Delete(source); File.Delete(target); }
    }

    [Theory]
    [InlineData("of:=[.XFE1]")]
    [InlineData("of:=[.A1048577]")]
    [InlineData("length")]
    [InlineData("nesting")]
    [InlineData("arguments")]
    public async Task NativeBoundsAreFormatFailuresAndRefundTheBorrowedBudget(string formula)
    {
        formula = formula switch
        {
            "length" => "of:=" + new string('(', 4096) + "1" + new string(')', 4096),
            "nesting" => "of:=" + string.Concat(Enumerable.Repeat("ABS(", 65)) + "1" + new string(')', 65),
            "arguments" => "of:=SUM(" + string.Join(';', Enumerable.Repeat("1", 256)) + ")", _ => formula
        };
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(formula, "float", "1"), "");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task AdmissionAndCancellationCoverCompilerNamesRowsAndFinalizationThenPermitReuse()
    {
        var definitions = string.Concat(Enumerable.Range(0, 25).Select(i => "<table:named-expression table:name=\"Name_" + i + "\" table:expression=\"of:=" + i + "+2\"/>"));
        using var input = SpreadsheetStyleTests.Package("", "", "<table:named-expressions>" + definitions + "</table:named-expressions>"
            + "<table:table table:name=\"Formula\"><table:table-row><table:table-cell table:formula=\"of:=IF(TRUE();SUM([.A1:.C3]);Name_0)\" office:value-type=\"float\" office:value=\"9\" table:number-columns-repeated=\"40\"/></table:table-row></table:table>");
        var bytes = input.ToArray();
        using var baseline = new TrackingBudget(long.MaxValue);
        using var expected = new MemoryStream();
        await SpreadsheetConversionTests.Convert(input, expected, baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        for (var request = 1; request <= baseline.Admissions; request++)
        {
            using var budget = new TrackingBudget(long.MaxValue) { RefuseAt = request };
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(new MemoryStream(bytes), new MemoryStream(), budget,
                new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
            Assert.Equal(0, budget.Current);
            budget.RefuseAt = int.MaxValue;
            using var retry = new MemoryStream();
            await SpreadsheetConversionTests.Convert(new MemoryStream(bytes), retry, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), retry.ToArray());
            using var cancellation = new CancellationTokenSource();
            using var canceled = new TrackingBudget(long.MaxValue);
            canceled.BeforeAdmission = () => { if (canceled.Admissions == request) { cancellation.Cancel(); } };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SpreadsheetConversionTests.Convert(new MemoryStream(bytes), new MemoryStream(), canceled,
                new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token));
            Assert.Equal(0, canceled.Current);
        }
        Assert.False(baseline.Disposed);
    }

    [Fact]
    public async Task DeepParenthesesRemainIterativeAndAsyncOnlyHostsProduceTheSameBytes()
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + new string('(', 3000) + "1" + new string(')', 3000), "float", "1"), "");
        var bytes = input.ToArray();
        using var expected = await SpreadsheetFormulaTests.Convert(input);
        using var source = new AsyncOnlyStream(new MemoryStream(bytes), true);
        using var actual = new MemoryStream();
        using var target = new AsyncOnlyStream(actual, false);
        using var budget = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(expected.ToArray(), actual.ToArray());
        Assert.Equal(0, budget.LiveBytes);
        Assert.False(source.Disposed);
        Assert.False(target.Disposed);
    }

    [Theory]
    [InlineData("<table:named-expression table:name=\"Rate\" table:expression=\"of:=1\"/><table:named-range table:name=\"rate\" table:cell-range-address=\"$Sheet.$A$1\"/>")]
    [InlineData("<table:named-expression table:name=\"Rate\" table:expression=\"of:=1\"><text:p>child</text:p></table:named-expression>")]
    public async Task DuplicateNamesAndMalformedDefinitionsFailRatherThanChangingIdentity(string definitions)
    {
        using var input = SpreadsheetStyleTests.Package("", "", "<table:named-expressions>" + definitions + "</table:named-expressions><table:table table:name=\"Sheet\"/>");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("<table:named-expression table:name=\"R1C1\" table:expression=\"of:=1\"/>")]
    [InlineData("<table:named-range table:name=\"Relative\" table:base-cell-address=\"Sheet.C3\" table:cell-range-address=\"Sheet.A1\"/>")]
    public async Task UnmappedNamesAndRelativeBasesAreExplicitLosses(string definitions)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetStyleTests.Package("", "", "<table:named-expressions>" + definitions + "</table:named-expressions><table:table table:name=\"Sheet\"/>");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var operation = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict) { await Assert.ThrowsAsync<ConversionException>(() => operation); }
            else
            {
                await operation;
                Assert.Single(sink.Diagnostics);
                using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
            }
            Assert.Equal(0, budget.Current);
        }
    }
}

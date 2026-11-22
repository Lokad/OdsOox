using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DateDifFixture() : SemanticFeatureFixture(
    "datedif.ods.xml", "features/datedif-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetDateDifIntentTests(DateDifFixture fixture) : IClassFixture<DateDifFixture>
{
    [Fact]
    public Task ACorrectCacheAndSnapshotCannotReplaceTheLiveInterval()
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string sheet = "xl/worksheets/sheet1.xml";
            var ns = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetFormulaTests.Read(zip, sheet);
                var cell = xml.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "E4");
                var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("The date interval formula is missing.");
                formula.Value = "IF(AND(ISNUMBER(B4),ISNUMBER(C4),ISTEXT(D4)),324,324)";
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", sheet, "xl/worksheets/active.xml", "worksheet", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "calculations"));
        });
}

public sealed class SpreadsheetDateDifTests
{
    [Theory]
    [InlineData("DATEDIF(60;61)")]
    [InlineData("DATEDIF(60;61;)")]
    [InlineData("DATEDIF(60;61;\"d\";0)")]
    public async Task DateIntervalsRequireThreeNonemptyArguments(string expression)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "1"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task AParsedDateAndLiveIntervalShareOneScope()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=DATEDIF(DATEVALUE([.B2]);[.C2];[.D2])", "float", "987.125"), "");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "c"));
            var formula = Assert.IsType<XElement>(cell.Element(ns + "f")).Value;
            Assert.Single(formula.Split("_xlfn.LET(", StringSplitOptions.None).Skip(1));
            foreach (var address in new[] { "B2", "C2", "D2" }) { Assert.Contains(address, formula, StringComparison.Ordinal); }
            Assert.Equal("987.125", cell.Element(ns + "v")?.Value);
        });
    }
}

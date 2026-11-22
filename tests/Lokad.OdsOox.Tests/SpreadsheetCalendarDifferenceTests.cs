using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CalendarDifferenceFixture() : SemanticFeatureFixture(
    "calendar-differences.ods.xml", "features/calendar-differences-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetCalendarDifferenceTests(CalendarDifferenceFixture fixture) : IClassFixture<CalendarDifferenceFixture>
{
    [Fact]
    public Task AModeEditDetectsAnIncorrectCalendarBranchWithOriginalCachesIntact()
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string sheet = "xl/worksheets/sheet1.xml";
            var ns = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetFormulaTests.Read(zip, sheet);
                var cell = xml.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "E1");
                var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("The week difference formula is missing.");
                const string boundary = "INT((_xlpm.o.e.i-(-693593))/7)-INT((_xlpm.o.s.i-(-693593))/7)";
                Assert.Contains(boundary, formula.Value, StringComparison.Ordinal);
                formula.Value = formula.Value.Replace(boundary, "0", StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", sheet, "xl/worksheets/active.xml", "worksheet", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.Single(ContentExpectations.Check(path, expected, "calculations"));
        });
}

public sealed class SpreadsheetCalendarDifferenceArgumentTests
{
    [Theory]
    [InlineData("WEEKS(0;7)")]
    [InlineData("MONTHS(0;7;)")]
    [InlineData("YEARS(0;7;0;1)")]
    public async Task TheAddInsRequireThreeExplicitArguments(string expression)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=ORG.OPENOFFICE." + expression, "float", "1"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }
}

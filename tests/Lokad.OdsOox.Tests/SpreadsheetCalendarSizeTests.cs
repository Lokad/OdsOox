using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CalendarSizeFixture() : SemanticFeatureFixture(
    "calc-calendar-sizes.ods.xml", "features/calc-calendar-sizes-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetCalendarSizeTests(CalendarSizeFixture fixture) : IClassFixture<CalendarSizeFixture>
{
    [Fact]
    public Task ADateEditDetectsAnIncorrectLeapWednesdayRule()
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string sheet = "xl/worksheets/sheet1.xml";
            var ns = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetFormulaTests.Read(zip, sheet);
                var cell = xml.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "C7");
                var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("The weeks-in-year formula is missing.");
                const string wednesday = "_xlpm.o.j=2";
                Assert.Contains(wednesday, formula.Value, StringComparison.Ordinal);
                formula.Value = formula.Value.Replace(wednesday, "_xlpm.o.j=1", StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", sheet, "xl/worksheets/active.xml", "worksheet", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.Single(ContentExpectations.Check(path, expected, "calculations"));
        });
}

public sealed class SpreadsheetCalendarSizeArgumentTests
{
    [Theory]
    [InlineData("DAYSINMONTH()")]
    [InlineData("ISLEAPYEAR(0;1)")]
    public async Task TheAddInsRequireOneExplicitArgument(string expression)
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

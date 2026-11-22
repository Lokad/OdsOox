using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class YearFracFixture() : SemanticFeatureFixture(
    "yearfrac.ods.xml", "features/yearfrac-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetYearFracIntentTests(YearFracFixture fixture) : IClassFixture<YearFracFixture>
{
    [Fact]
    public Task IncorrectYearLengthFailsCalculationWithCachesAndInputsIntact()
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string sheet = "xl/worksheets/sheet1.xml";
            var ns = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetFormulaTests.Read(zip, sheet);
                var cell = xml.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "E3");
                var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("The year fraction formula is missing.");
                Assert.Contains("365+OR(", formula.Value, StringComparison.Ordinal);
                formula.Value = formula.Value.Replace("365+OR(", "364+OR(", StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", sheet, "xl/worksheets/active.xml", "worksheet", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "calculations"));
        });
}

public sealed class SpreadsheetYearFracTests
{
    [Theory]
    [InlineData("YEARFRAC(60)")]
    [InlineData("YEARFRAC(60;;1)")]
    [InlineData("YEARFRAC(60;61;1;0)")]
    public async Task YearFractionsRequireTwoDatesAndAtMostOneBasis(string expression)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "1"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }
}

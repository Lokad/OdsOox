using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class RomanFormulaFixture() : SemanticFeatureFixture(
    "roman-formulas.ods.xml", "features/roman-formulas-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetRomanFormulaTests(RomanFormulaFixture fixture) : IClassFixture<RomanFormulaFixture>
{
    [Fact]
    public Task ChangingTheModeDetectsAConstantModeWithTheSameInitialResult()
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string sheet = "xl/worksheets/sheet1.xml";
            var ns = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetFormulaTests.Read(zip, sheet);
                var cell = xml.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "G1");
                var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("The Roman numeral formula is missing.");
                const string native = "ROMAN(_xlpm.rm.0.nwhole,_xlpm.rm.0.mwhole)";
                Assert.Contains(native, formula.Value, StringComparison.Ordinal);
                formula.Value = formula.Value.Replace(native, "ROMAN(_xlpm.rm.0.nwhole,1)", StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", sheet, "xl/worksheets/active.xml", "worksheet", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            var differences = ContentExpectations.Check(path, expected, "calculations");
            Assert.NotEmpty(differences);
            Assert.All(differences, difference => Assert.Contains("G1", difference, StringComparison.Ordinal));
        });
}

public sealed class SpreadsheetRomanArgumentTests
{
    [Theory]
    [InlineData("ROMAN()", ConversionFailure.InvalidInput)]
    [InlineData("ROMAN(;4)", ConversionFailure.InvalidInput)]
    [InlineData("ROMAN(1;2;3)", ConversionFailure.InvalidInput)]
    [InlineData("ROMAN([.A1]~[.A2])", ConversionFailure.UnsupportedContent)]
    public async Task RomanRequiresANumberAndAtMostOneMode(string expression, ConversionFailure failure)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "string", "saved"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Equal(0, budget.Current);
    }
}

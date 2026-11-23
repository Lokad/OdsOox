using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ArabicFormulaFixture() : SemanticFeatureFixture(
    "arabic-formulas.ods.xml", "features/arabic-formulas-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetArabicFormulaTests(ArabicFormulaFixture fixture) : IClassFixture<ArabicFormulaFixture>
{
    [Fact]
    public Task ChangingTheNumeralDetectsAFixedResultEvenWhenTheCacheAndInitialResultAgree()
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string sheet = "xl/worksheets/sheet1.xml";
            var ns = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetFormulaTests.Read(zip, sheet);
                var cell = xml.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "G1");
                var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("The ARABIC formula is missing.");
                const string result = ",#VALUE!,_xlpm.ar.0.total)";
                Assert.Contains(result, formula.Value, StringComparison.Ordinal);
                formula.Value = formula.Value.Replace(result, ",#VALUE!,9)", StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", sheet, "xl/worksheets/active.xml", "worksheet", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            var differences = ContentExpectations.Check(path, expected, "calculations");
            Assert.NotEmpty(differences);
            Assert.All(differences, difference => Assert.StartsWith("G1 operand-edit probe:", difference, StringComparison.Ordinal));
        });
}

public sealed class SpreadsheetArabicArgumentTests
{
    [Theory]
    [InlineData("ARABIC()", ConversionFailure.InvalidInput)]
    [InlineData("ARABIC(\"I\";\"X\")", ConversionFailure.InvalidInput)]
    [InlineData("ARABIC([.A1]~[.A2])", ConversionFailure.UnsupportedContent)]
    public async Task ArabicRequiresOneQualifiedOperand(string expression, ConversionFailure failure)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "91"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Equal(0, budget.Current);
    }
}

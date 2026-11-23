using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DecimalFormulaFixture() : SemanticFeatureFixture(
    "decimal-formulas.ods.xml", "features/decimal-formulas-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetDecimalFormulaTests(DecimalFormulaFixture fixture) : IClassFixture<DecimalFormulaFixture>
{
    [Fact]
    public Task ChangingRadixDigitsDistinguishesRecalculationFromTheStoredValue()
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string sheet = "xl/worksheets/sheet1.xml";
            var ns = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetFormulaTests.Read(zip, sheet);
                var cell = xml.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "G1");
                var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("The DECIMAL formula is missing.");
                const string result = ",#NUM!,_xlpm.dc.0.part3)";
                Assert.Contains(result, formula.Value, StringComparison.Ordinal);
                formula.Value = formula.Value.Replace(result, ",#NUM!,255)", StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", sheet, "xl/worksheets/active.xml", "worksheet", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            var differences = ContentExpectations.Check(path, expected, "calculations");
            Assert.NotEmpty(differences);
            Assert.All(differences, difference => Assert.StartsWith("G1 operand-edit probe:", difference, StringComparison.Ordinal));
        });
}

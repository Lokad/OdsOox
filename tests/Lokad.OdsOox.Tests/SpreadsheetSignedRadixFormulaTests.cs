using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SignedRadixFormulaFixture() : SemanticFeatureFixture(
    "signed-radix-formulas.ods.xml", "features/signed-radix-formulas-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetSignedRadixFormulaTests(SignedRadixFormulaFixture fixture) : IClassFixture<SignedRadixFormulaFixture>
{
    [Fact]
    public Task OperandEditsDetectFrozenRadixConversion()
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string part = "xl/worksheets/sheet1.xml";
            var ns = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var sheet = SpreadsheetFormulaTests.Read(zip, part);
                var cell = sheet.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "G2");
                var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("The signed conversion formula is missing.");
                formula.Value = $"_xlfn.LET(_xlpm.cached,{formula.Value},\"FFFFFFFFFF\")";
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/active.xml", "worksheet", sheet);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            var differences = ContentExpectations.Check(path, expected, "calculations");
            Assert.NotEmpty(differences);
            Assert.All(differences, difference => Assert.StartsWith("G2 operand-edit probe:", difference, StringComparison.Ordinal));
        });
}

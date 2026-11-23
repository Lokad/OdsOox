using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ByteCharacterFormulaFixture() : SemanticFeatureFixture(
    "byte-character-formulas.ods.xml", "features/byte-character-formulas-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetByteCharacterFormulaTests(ByteCharacterFormulaFixture fixture) : IClassFixture<ByteCharacterFormulaFixture>
{
    [Fact]
    public Task OperandEditDetectsFrozenCharacter()
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string part = "xl/worksheets/sheet1.xml";
            var ns = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var sheet = SpreadsheetFormulaTests.Read(zip, part);
                var cell = sheet.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "G1");
                var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("The character formula is missing.");
                formula.Value = $"_xlfn.LET(_xlpm.cached,{formula.Value},\"A\")";
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/active.xml", "worksheet", sheet);
            }

            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            var differences = ContentExpectations.Check(path, expected, "calculations");
            Assert.NotEmpty(differences);
            Assert.All(differences, difference => Assert.StartsWith("G1 operand-edit probe:", difference, StringComparison.Ordinal));
        });
}

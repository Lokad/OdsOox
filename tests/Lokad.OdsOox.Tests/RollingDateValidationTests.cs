using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class RollingDateValidationFixture() : SemanticFeatureFixture("rolling-date-validation.ods.xml", "features/rolling-date-validation-expectations.json", ["rolling-date-validation"]);

public sealed class RollingDateValidationTests(RollingDateValidationFixture fixture) : IClassFixture<RollingDateValidationFixture>
{
    [Theory]
    [InlineData("A1", "formula1", "45292")]
    [InlineData("A1", "formula2", "TODAY()+2")]
    [InlineData("A2", "formula1", "TODAY()-0.25")]
    public Task SchemaValidBoundChangesFailIntentWithTheOriginalValues(string range, string operand, string replacement) =>
        fixture.WithCopyAsync((path, expectations) =>
        {
            const string part = "xl/worksheets/sheet1.xml";
            var s = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetConversionTests.ReadXml(zip, part);
                var rule = xml.Descendants(s + "dataValidation").Single(v => (string?)v.Attribute("sqref") == range);
                var bound = rule.Element(s + operand) ?? throw new InvalidDataException();
                bound.Value = ValidationTestFormula.WithBody(bound.Value, replacement);
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                xml.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.Check(path, expectations, "rolling-date-validation"));
        });
}

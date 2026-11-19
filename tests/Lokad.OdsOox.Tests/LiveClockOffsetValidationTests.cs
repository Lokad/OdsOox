using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class LiveClockOffsetValidationFixture() : SemanticFeatureFixture("live-clock-offsets.ods.xml",
    "features/live-clock-offsets-expectations.json", ["entry", "offsets", "rules"]);

public sealed class LiveClockOffsetValidationTests(LiveClockOffsetValidationFixture fixture) : IClassFixture<LiveClockOffsetValidationFixture>
{
    [Theory]
    [InlineData("A1", "formula2", "TODAY()+2")]
    [InlineData("A3", "formula2", "TODAY()+$C$1")]
    [InlineData("D5:D6", "formula1", "TODAY()+$F$4")]
    public Task LiveBoundsRejectSnapshotsAndWrongCallers(string range, string operand, string replacement)
        => fixture.WithCopyAsync((path, expectations) =>
        {
            const string part = "xl/worksheets/sheet1.xml";
            var s = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
                var rule = sheet.Descendants(s + "dataValidation").Single(v => (string?)v.Attribute("sqref") == range);
                var bound = rule.Element(s + operand) ?? throw new InvalidDataException();
                bound.Value = ValidationTestFormula.WithBody(bound.Value, replacement);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/checked.xml", "worksheet", sheet);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.Check(path, expectations, "rules"));
            Assert.Empty(ContentExpectations.Check(path, expectations, "entry"));
            Assert.Empty(ContentExpectations.Check(path, expectations, "offsets"));
        });

    [Fact]
    public Task EditToAStoredOffsetFailsOnlyItsContentIntent()
        => fixture.WithCopyAsync((path, expectations) =>
        {
            const string part = "xl/worksheets/sheet2.xml";
            var s = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
                var cell = sheet.Descendants(s + "c").Single(v => (string?)v.Attribute("r") == "A2");
                cell.Element(s + "v")?.SetValue("9");
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/checked.xml", "worksheet", sheet);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expectations, "rules"));
            Assert.Empty(ContentExpectations.Check(path, expectations, "entry"));
            Assert.NotEmpty(ContentExpectations.Check(path, expectations, "offsets"));
        });
}

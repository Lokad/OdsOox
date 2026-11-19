using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TrimmedMeanFixture()
    : SemanticFeatureFixture("trimmed-mean.ods.xml", "features/trimmed-mean-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetTrimmedMeanTests(TrimmedMeanFixture fixture) : IClassFixture<TrimmedMeanFixture>
{
    [Theory]
    [InlineData("C3", "0.4)", "0.39)")]
    [InlineData("C7", ">=1)", ">1)")]
    [InlineData("C17", "(A1:A4,A1)", "(A1:A4,A2)")]
    public Task AlteringTrimOrCutoffFailsOnlyCalculationIntent(string address, string before, string after)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/worksheets/sheet1.xml";
                var s = SpreadsheetPrintTests.S;
                var worksheet = SpreadsheetConversionTests.ReadXml(zip, part);
                var formula = worksheet.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address)
                    .Elements(s + "f").Single();
                Assert.Contains(before, formula.Value, StringComparison.Ordinal);
                formula.Value = formula.Value.Replace(before, after, StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/trimmed-mean.xml", "worksheet", worksheet);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            var errors = ContentExpectations.Check(path, expected, "calculations");
            Assert.NotEmpty(errors);
            Assert.All(errors, error => Assert.StartsWith(address + ":", error.Replace(" operand-edit probe", "", StringComparison.Ordinal)));
        });
}

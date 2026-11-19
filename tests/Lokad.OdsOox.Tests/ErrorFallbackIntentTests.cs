using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ErrorFallbackFixture() : SemanticFeatureFixture("error-fallback.ods.xml", "features/error-fallback-expectations.json", ["content", "calculations"]);

public sealed class ErrorFallbackIntentTests(ErrorFallbackFixture fixture) : IClassFixture<ErrorFallbackFixture>
{
    [Theory]
    [InlineData("C2", "f", "IFERROR(1/A2,B2)", "calculations")]
    [InlineData("C1", "f", "_xlfn.IFNA(A1,7+0*B1)", "calculations")]
    [InlineData("C4", "f", "ISBLANK(_xlfn.IFNA(A4+0,B4))", "calculations")]
    [InlineData("C1", "v", "7", "content")]
    public Task SchemaValidEditsDistinguishFallbackBehaviorFromSavedValues(string address, string field, string replacement, string affectedIntent) =>
        fixture.WithCopyAsync((path, expectations) =>
        {
            const string part = "xl/worksheets/sheet1.xml";
            var s = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetConversionTests.ReadXml(zip, part);
                var cell = xml.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address);
                var element = cell.Element(s + field) ?? throw new InvalidDataException();
                element.Value = replacement;
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                xml.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.Check(path, expectations, affectedIntent));
            Assert.Empty(ContentExpectations.Check(path, expectations, affectedIntent == "content" ? "calculations" : "content"));
        });
}

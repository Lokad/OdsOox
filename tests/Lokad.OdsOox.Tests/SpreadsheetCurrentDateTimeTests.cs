using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CurrentDateTimeFixture() : SemanticFeatureFixture("current-date-time.ods.xml", "features/current-date-time-expectations.json", ["content", "bindings"]);

public sealed class SpreadsheetCurrentDateTimeTests(CurrentDateTimeFixture fixture) : IClassFixture<CurrentDateTimeFixture>
{
    [Theory]
    [InlineData("A1", "f", "DATE(2001,2,3)", "bindings")]
    [InlineData("B1", "f", "TODAY()+0.5", "bindings")]
    [InlineData("B1", "v", "36925.25", "content")]
    public Task SchemaValidChangesDistinguishLiveClockBindingsFromSavedValues(string address, string field, string value, string failedIntent) =>
        fixture.WithCopyAsync((path, expectations) =>
        {
            const string part = "xl/worksheets/sheet1.xml";
            var s = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetConversionTests.ReadXml(zip, part);
                var cell = xml.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address);
                var element = cell.Element(s + field) ?? throw new InvalidDataException();
                element.Value = value;
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                xml.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.Check(path, expectations, failedIntent));
            Assert.Empty(ContentExpectations.Check(path, expectations, failedIntent == "content" ? "bindings" : "content"));
        });
}

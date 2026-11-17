using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetNativeErrorIntentFixture() : SemanticFeatureFixture("native-errors.ods.xml", "features/native-errors-expectations.json", ["errors", "other"]) { }

public sealed class SpreadsheetNativeErrorIntentTests(SpreadsheetNativeErrorIntentFixture fixture) : IClassFixture<SpreadsheetNativeErrorIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("errors")] [InlineData("other")]
    public Task OriginalTypesAndSavedCachesPassSeparatelyFromIndependentCalculation(string intent)
        => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, intent)));

    [Theory]
    [InlineData("text")] [InlineData("code")] [InlineData("formula-on-constant")] [InlineData("missing-cache")]
    [InlineData("operand")] [InlineData("stale-cache")] [InlineData("live-worksheet")]
    public Task SchemaValidMutationsFailWithoutCouplingUnrelatedSheetIntent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var cell = sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == (mutation == "operand" ? "C1" : mutation == "stale-cache" ? "D1" : "A1"));
            switch (mutation)
            {
                case "text": case "live-worksheet": cell.SetAttributeValue("t", "str"); break;
                case "code": cell.Element(S + "v")?.SetValue("#N/A"); break;
                case "formula-on-constant": cell.AddFirst(new XElement(S + "f", "NA()")); break;
                case "missing-cache": cell.Element(S + "v")?.Remove(); break;
                case "operand": cell.Element(S + "f")?.SetValue("IFERROR(B1,41)"); break;
                case "stale-cache": cell.Element(S + "v")?.SetValue("#DIV/0!"); break;
            }
            if (mutation == "live-worksheet") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/errors.xml", "worksheet", sheet); }
            else { Write(zip, "xl/worksheets/sheet1.xml", sheet); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "errors")); Assert.Empty(ContentExpectations.Check(path, expected, "other"));
    });

    [Fact]
    public Task AnEquivalentLiveWorksheetPassesWithTheOldPartStillPresent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update)) { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/errors.xml", "worksheet", SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml")); }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "errors"));
    });

    [Fact]
    public Task ACorrectedCacheStillFailsItsSavedIntentEvenWhenTheLiveCalculationRemainsCorrect() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "C1").Element(S + "v")?.SetValue("41"); Write(zip, part, sheet);
        }
        using var intent = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(expected)); var errors = intent.RootElement.GetProperty("spreadsheets").GetProperty("errors");
        Assert.Empty(ArrayCalculationExpectations.Check(path, errors, errors.GetProperty("errorCalculations")));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "errors"));
    });

    private static void Write(ZipArchive zip, string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
}

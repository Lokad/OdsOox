using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetCodeNameIntentFixture() : SemanticFeatureFixture("code-names.ods.xml", "features/code-names-expectations.json", ["orders", "archive", "empty", "unbound"]) { }

public sealed class SpreadsheetCodeNameIntentTests(SpreadsheetCodeNameIntentFixture fixture) : IClassFixture<SpreadsheetCodeNameIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("orders")]
    [InlineData("archive")]
    [InlineData("empty")]
    [InlineData("unbound")]
    public Task EachSheetRetainsItsOwnIdentityAndOriginalCellState(string intent) => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, intent)));

    [Theory]
    [InlineData("sheet-missing")]
    [InlineData("sheet-wrong")]
    [InlineData("workbook-missing")]
    [InlineData("workbook-wrong")]
    [InlineData("live-sheet")]
    [InlineData("live-workbook")]
    [InlineData("cache")]
    public Task SchemaValidIdentityAndBindingChangesFailWhileOtherSheetIntentsRemainIndependent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            if (mutation == "sheet-missing") { sheet.Root?.Element(S + "sheetPr")?.Attribute("codeName")?.Remove(); }
            else if (mutation is "sheet-wrong" or "live-sheet") { sheet.Root?.Element(S + "sheetPr")?.SetAttributeValue("codeName", "WrongCode"); }
            else if (mutation == "workbook-missing") { workbook.Root?.Element(S + "workbookPr")?.Attribute("codeName")?.Remove(); }
            else if (mutation is "workbook-wrong" or "live-workbook") { workbook.Root?.Element(S + "workbookPr")?.SetAttributeValue("codeName", "WrongBook"); }
            else if (mutation == "cache") { sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B1").Element(S + "v")?.SetValue("14"); }
            if (mutation == "live-sheet") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/code-name.xml", "worksheet", sheet); }
            else { Write(zip, "xl/worksheets/sheet1.xml", sheet); }
            if (mutation == "live-workbook") { NativeDocumentMutation.RedirectRelatedPart(zip, "", "xl/workbook.xml", "xl/code-name.xml", "officeDocument", workbook); }
            else { Write(zip, "xl/workbook.xml", workbook); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "orders"));
        foreach (var intent in new[] { "archive", "empty", "unbound" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    [Theory]
    [InlineData("empty", 3)]
    [InlineData("unbound", 4)]
    public Task InventedCodeIdentitiesFailTheIntentForAnUnassignedSheet(string intent, int sheet) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = "xl/worksheets/sheet" + sheet + ".xml"; var document = SpreadsheetConversionTests.ReadXml(zip, part);
            var properties = document.Root?.Element(S + "sheetPr");
            if (properties is null) { properties = new XElement(S + "sheetPr"); document.Root?.AddFirst(properties); }
            properties.SetAttributeValue("codeName", "Invented"); Write(zip, part, document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, intent));
        Assert.Empty(ContentExpectations.Check(path, expected, "orders"));
    });

    [Fact]
    public Task EquivalentLiveWorkbookAndWorksheetPassWithOriginalPartsStillPresent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/code-name.xml", "worksheet", SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"));
            NativeDocumentMutation.RedirectRelatedPart(zip, "", "xl/workbook.xml", "xl/code-name.xml", "officeDocument", SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml"));
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "orders", "archive", "empty", "unbound" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    private static void Write(ZipArchive zip, string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
}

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
            if (mutation == "live-sheet") { RedirectSheet(zip, sheet); }
            else { Write(zip, "xl/worksheets/sheet1.xml", sheet); }
            if (mutation == "live-workbook") { RedirectWorkbook(zip, workbook); }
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
            RedirectSheet(zip, SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"));
            RedirectWorkbook(zip, SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml"));
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "orders", "archive", "empty", "unbound" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    private static void RedirectSheet(ZipArchive zip, XDocument sheet)
    {
        const string part = "xl/_rels/workbook.xml.rels"; var links = SpreadsheetConversionTests.ReadXml(zip, part);
        links.Root?.Elements().Single(e => (string?)e.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/code-name.xml");
        Write(zip, part, links); Write(zip, "xl/worksheets/code-name.xml", sheet); AddType(zip, "/xl/worksheets/sheet1.xml", "/xl/worksheets/code-name.xml");
    }
    private static void RedirectWorkbook(ZipArchive zip, XDocument workbook)
    {
        const string part = "_rels/.rels"; var links = SpreadsheetConversionTests.ReadXml(zip, part);
        links.Root?.Elements().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).SetAttributeValue("Target", "xl/code-name.xml");
        Write(zip, part, links); Write(zip, "xl/code-name.xml", workbook); Write(zip, "xl/_rels/code-name.xml.rels", SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels"));
        AddType(zip, "/xl/workbook.xml", "/xl/code-name.xml");
    }
    private static void AddType(ZipArchive zip, string original, string replacement)
    {
        const string part = "[Content_Types].xml"; var types = SpreadsheetConversionTests.ReadXml(zip, part);
        var type = new XElement(types.Root?.Elements().Single(e => (string?)e.Attribute("PartName") == original) ?? throw new InvalidDataException());
        type.SetAttributeValue("PartName", replacement); types.Root?.Add(type); Write(zip, part, types);
    }
    private static void Write(ZipArchive zip, string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
}

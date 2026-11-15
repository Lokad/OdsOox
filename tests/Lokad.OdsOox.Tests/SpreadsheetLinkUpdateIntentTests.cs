using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetLinkUpdateIntentFixture() : SemanticFeatureFixture("link-updates.ods.xml", "features/link-updates-expectations.json", ["links", "other"]) { }

public sealed class SpreadsheetLinkUpdateIntentTests(SpreadsheetLinkUpdateIntentFixture fixture) : IClassFixture<SpreadsheetLinkUpdateIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("links")] [InlineData("other")]
    public Task BothSheetsRetainTheirOriginalDataAndWorkbookPolicy(string intent) => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, intent)));

    [Theory]
    [InlineData("always")] [InlineData("missing")] [InlineData("live-workbook")] [InlineData("cache")]
    public Task SchemaValidPolicyAndBindingChangesFailWhileOtherSheetDataRemainIndependent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            if (mutation == "missing") { workbook.Root?.Element(S + "workbookPr")?.Attribute("updateLinks")?.Remove(); }
            else if (mutation == "cache")
            {
                const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
                sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B1").Element(S + "v")?.SetValue("14"); Write(zip, part, sheet);
            }
            else { workbook.Root?.Element(S + "workbookPr")?.SetAttributeValue("updateLinks", "always"); }
            if (mutation == "live-workbook") { Redirect(zip, workbook); }
            else { Write(zip, "xl/workbook.xml", workbook); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "links")); Assert.Empty(ContentExpectations.Check(path, expected, "other"));
    });

    [Fact]
    public Task EquivalentLiveWorkbookPassesWithTheCanonicalWorkbookStillPresent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update)) { Redirect(zip, SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml")); }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "links")); Assert.Empty(ContentExpectations.Check(path, expected, "other"));
    });

    [Fact]
    public Task ApplicationPolicyCanUseTheNativeDefaultInsteadOfAnExplicitAttribute() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/workbook.xml"; var workbook = SpreadsheetConversionTests.ReadXml(zip, part); workbook.Root?.Element(S + "workbookPr")?.Attribute("updateLinks")?.Remove(); Write(zip, part, workbook);
        }
        var mutable = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(expected)) ?? throw new InvalidDataException();
        var intent = mutable["spreadsheets"]?["links"] ?? throw new InvalidDataException(); intent["linkUpdates"] = "userSet";
        var modified = path + ".json";
        try { File.WriteAllText(modified, mutable.ToJsonString()); Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, modified, "links")); }
        finally { File.Delete(modified); }
    });

    private static void Redirect(ZipArchive zip, XDocument workbook)
    {
        var links = SpreadsheetConversionTests.ReadXml(zip, "_rels/.rels");
        links.Root?.Elements().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).SetAttributeValue("Target", "xl/link-policy.xml");
        Write(zip, "_rels/.rels", links); Write(zip, "xl/link-policy.xml", workbook); Write(zip, "xl/_rels/link-policy.xml.rels", SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels"));
        var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
        var type = new XElement(types.Root?.Elements().Single(e => (string?)e.Attribute("PartName") == "/xl/workbook.xml") ?? throw new InvalidDataException());
        type.SetAttributeValue("PartName", "/xl/link-policy.xml"); types.Root?.Add(type); Write(zip, "[Content_Types].xml", types);
    }
    private static void Write(ZipArchive zip, string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
}

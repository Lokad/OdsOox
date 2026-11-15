using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPermissionIntentFixture() : SemanticFeatureFixture("permissions.ods.xml", "features/permissions-expectations.json", ["mixed", "inverse", "empty", "inactive", "default"]) { }

public sealed class SpreadsheetPermissionIntentTests(SpreadsheetPermissionIntentFixture fixture) : IClassFixture<SpreadsheetPermissionIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static readonly string[] PermissionNames = ["selectLockedCells", "selectUnlockedCells", "insertColumns", "insertRows", "deleteColumns", "deleteRows", "autoFilter", "pivotTables"];

    [Theory]
    [InlineData("mixed")]
    [InlineData("inverse")]
    [InlineData("empty")]
    [InlineData("inactive")]
    [InlineData("default")]
    public Task EachPermissionProfileRetainsOriginalCellsStylesAndCaches(string intent) => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, intent)));

    [Theory]
    [InlineData("selectLockedCells")]
    [InlineData("selectUnlockedCells")]
    [InlineData("insertColumns")]
    [InlineData("insertRows")]
    [InlineData("deleteColumns")]
    [InlineData("deleteRows")]
    [InlineData("autoFilter")]
    [InlineData("pivotTables")]
    [InlineData("defaults")]
    [InlineData("live-binding")]
    public Task SchemaValidPermissionMutationsFailOnlyTheAffectedSheetIntent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            var protection = sheet.Root?.Element(S + "sheetProtection") ?? throw new InvalidDataException();
            if (mutation == "defaults") { foreach (var name in PermissionNames) { protection.Attribute(name)?.Remove(); } }
            else if (mutation == "live-binding")
            {
                var links = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels");
                links.Root?.Elements().Single(e => (string?)e.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/permission-shadow.xml"); Write("xl/_rels/workbook.xml.rels", links);
                var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
                types.Root?.Add(new XElement(ct + "Override", new XAttribute("PartName", "/xl/worksheets/permission-shadow.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"))); Write("[Content_Types].xml", types);
                protection.SetAttributeValue("autoFilter", "1"); Write("xl/worksheets/permission-shadow.xml", sheet);
                sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            }
            else
            {
                var fallback = mutation.StartsWith("select", StringComparison.Ordinal) ? "0" : "1";
                var value = (string?)protection.Attribute(mutation) ?? fallback;
                protection.SetAttributeValue(mutation, value == "1" ? "0" : "1");
            }
            Write(part, sheet);
            void Write(string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "mixed"));
        foreach (var other in new[] { "inverse", "empty", "inactive", "default" }) { Assert.Empty(ContentExpectations.Check(path, expected, other)); }
    });

    [Fact]
    public Task InactiveOptionsAreCheckedIndependentlyOfTheSheetFlag() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet4.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            sheet.Root?.Element(S + "sheetProtection")?.SetAttributeValue("insertRows", "1");
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); sheet.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "inactive"));
        Assert.Empty(ContentExpectations.Check(path, expected, "mixed"));
    });

    [Fact]
    public Task EquivalentNativeBooleanSpellingsRetainAllIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            for (var number = 1; number <= 5; number++)
            {
                var part = "xl/worksheets/sheet" + number + ".xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
                foreach (var attribute in sheet.Root?.Element(S + "sheetProtection")?.Attributes() ?? [])
                { if (attribute.Name.LocalName != "password") { attribute.Value = attribute.Value == "1" ? "true" : "false"; } }
                zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); sheet.Save(stream);
            }
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "mixed", "inverse", "empty", "inactive", "default" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });
}

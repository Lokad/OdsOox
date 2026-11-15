using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPasswordIntentFixture() : SemanticFeatureFixture("sheet-password.ods.xml", "features/sheet-password-expectations.json", ["secret", "public", "zero", "inactive"]) { }

public sealed class SpreadsheetPasswordIntentTests(SpreadsheetPasswordIntentFixture fixture) : IClassFixture<SpreadsheetPasswordIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("secret")]
    [InlineData("public")]
    [InlineData("zero")]
    [InlineData("inactive")]
    public Task EachOriginalSheetRetainsItsVerifierFlagStylesAndStaleCache(string intent) => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, intent)));

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong")]
    [InlineData("reversed")]
    [InlineData("strong")]
    [InlineData("disabled")]
    [InlineData("worksheet-binding")]
    public Task SchemaValidPasswordChangesFailOnlyTheAffectedSheetIntent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            var protection = sheet.Root?.Element(S + "sheetProtection") ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "missing": protection.Attribute("password")?.Remove(); break;
                case "wrong": protection.SetAttributeValue("password", "DAA6"); break;
                case "reversed": protection.SetAttributeValue("password", "A7DA"); break;
                case "strong": protection.SetAttributeValue("algorithmName", "SHA-512"); protection.SetAttributeValue("hashValue", "AQID"); break;
                case "disabled": protection.SetAttributeValue("sheet", "0"); break;
                case "worksheet-binding":
                    Write("xl/worksheets/password-shadow.xml", sheet);
                    var links = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels");
                    links.Root?.Elements().Single(e => (string?)e.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/password-shadow.xml"); Write("xl/_rels/workbook.xml.rels", links);
                    var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
                    types.Root?.Add(new XElement(ct + "Override", new XAttribute("PartName", "/xl/worksheets/password-shadow.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"))); Write("[Content_Types].xml", types);
                    protection.SetAttributeValue("password", "DAA6"); Write("xl/worksheets/password-shadow.xml", sheet);
                    sheet = SpreadsheetConversionTests.ReadXml(zip, part); break;
            }
            Write(part, sheet);
            void Write(string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "secret"));
        foreach (var other in new[] { "public", "zero", "inactive" }) { Assert.Empty(ContentExpectations.Check(path, expected, other)); }
    });

    [Theory]
    [InlineData("zero", 3)]
    [InlineData("inactive", 4)]
    public Task ZeroAndInactiveVerifiersAreNotMistakenForAbsence(string intent, int number) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = "xl/worksheets/sheet" + number + ".xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            sheet.Root?.Element(S + "sheetProtection")?.Attribute("password")?.Remove();
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); sheet.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, intent));
        Assert.Empty(ContentExpectations.Check(path, expected, "secret"));
    });

    [Fact]
    public Task EquivalentHexadecimalSpellingRetainsIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            sheet.Root?.Element(S + "sheetProtection")?.SetAttributeValue("password", "daa7");
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); sheet.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "secret"));
    });
}

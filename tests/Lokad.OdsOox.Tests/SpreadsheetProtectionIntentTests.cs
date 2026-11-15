using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetProtectionIntentFixture() : SemanticFeatureFixture("protection.ods.xml", "features/protection-expectations.json", ["protected", "unprotected", "explicit-false"]) { }

public sealed class SpreadsheetProtectionIntentTests(SpreadsheetProtectionIntentFixture fixture) : IClassFixture<SpreadsheetProtectionIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("protected")]
    [InlineData("unprotected")]
    [InlineData("explicit-false")]
    public Task AuthoredProtectionRetainsFormulasValuesAndEffectiveCellStyles(string intent) => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, intent)));

    [Theory]
    [InlineData("remove-sheet")]
    [InlineData("sheet")]
    [InlineData("objects")]
    [InlineData("scenarios")]
    [InlineData("formatCells")]
    [InlineData("formatColumns")]
    [InlineData("formatRows")]
    [InlineData("insertColumns")]
    [InlineData("insertRows")]
    [InlineData("insertHyperlinks")]
    [InlineData("deleteColumns")]
    [InlineData("deleteRows")]
    [InlineData("sort")]
    [InlineData("autoFilter")]
    [InlineData("pivotTables")]
    [InlineData("selectLockedCells")]
    [InlineData("selectUnlockedCells")]
    [InlineData("invented-password")]
    [InlineData("cell-locked")]
    [InlineData("formula-hidden")]
    [InlineData("cell-binding")]
    [InlineData("base-override")]
    [InlineData("row-binding")]
    [InlineData("column-binding")]
    [InlineData("worksheet-target")]
    [InlineData("styles-target")]
    public Task SchemaValidProtectionAndLiveBindingChangesFailIntent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml";
            var sheet = Read(zip, part); var styles = Read(zip, "xl/styles.xml");
            var protection = sheet.Root?.Element(S + "sheetProtection") ?? throw new InvalidDataException();
            var cells = sheet.Descendants(S + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
            var formats = styles.Root?.Element(S + "cellXfs")?.Elements().ToArray() ?? [];
            XElement Format(string address) => formats[(int?)cells[address].Attribute("s") ?? 0];
            switch (mutation)
            {
                case "remove-sheet": protection.Remove(); break;
                case "selectLockedCells" or "selectUnlockedCells": protection.SetAttributeValue(mutation, "1"); break;
                case "invented-password": protection.SetAttributeValue("password", "ABCD"); break;
                case "cell-locked": Format("B1").Element(S + "protection")?.SetAttributeValue("locked", "1"); break;
                case "formula-hidden": Format("C1").Element(S + "protection")?.SetAttributeValue("hidden", "0"); break;
                case "cell-binding": cells["C1"].SetAttributeValue("s", (string?)cells["A1"].Attribute("s")); break;
                case "base-override": Format("E1").SetAttributeValue("applyProtection", "0"); break;
                case "row-binding": sheet.Descendants(S + "row").Single(r => (string?)r.Attribute("r") == "2").SetAttributeValue("s", (string?)cells["B1"].Attribute("s")); break;
                case "column-binding": sheet.Descendants(S + "col").Single().SetAttributeValue("style", "0"); break;
                case "worksheet-target":
                    var links = Read(zip, "xl/_rels/workbook.xml.rels");
                    links.Root?.Elements().Single(e => (string?)e.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/sheet2.xml");
                    Write("xl/_rels/workbook.xml.rels", links); break;
                case "styles-target":
                    Format("C1").Element(S + "protection")?.SetAttributeValue("hidden", "0");
                    Write("xl/protection-styles.xml", styles);
                    var relationships = Read(zip, "xl/_rels/workbook.xml.rels");
                    relationships.Root?.Elements().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/styles", StringComparison.Ordinal) == true).SetAttributeValue("Target", "protection-styles.xml");
                    Write("xl/_rels/workbook.xml.rels", relationships);
                    var types = Read(zip, "[Content_Types].xml"); XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
                    types.Root?.Add(new XElement(ct + "Override", new XAttribute("PartName", "/xl/protection-styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"))); Write("[Content_Types].xml", types);
                    styles = Read(zip, "xl/styles.xml"); break;
                default: protection.SetAttributeValue(mutation, "0"); break;
            }
            Write(part, sheet); Write("xl/styles.xml", styles);
            void Write(string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "protected"));
    });

    [Fact]
    public Task ExplicitDefaultPermissionsAndBooleanAliasesRetainIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = Read(zip, part);
            var protection = sheet.Root?.Element(S + "sheetProtection") ?? throw new InvalidDataException();
            foreach (var name in new[] { "sheet", "objects", "scenarios", "formatCells", "formatColumns", "formatRows", "insertColumns", "insertRows", "insertHyperlinks", "deleteColumns", "deleteRows", "sort", "autoFilter", "pivotTables" }) { protection.SetAttributeValue(name, "true"); }
            protection.SetAttributeValue("selectLockedCells", "false"); protection.SetAttributeValue("selectUnlockedCells", "false");
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); sheet.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "protected"));
    });

    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
}

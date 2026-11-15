using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetConditionalProtectionIntentFixture() : SemanticFeatureFixture("conditional-protection.ods.xml", "features/conditional-protection-expectations.json", ["protected", "open"]) { }

public sealed class SpreadsheetConditionalProtectionIntentTests(SpreadsheetConditionalProtectionIntentFixture fixture) : IClassFixture<SpreadsheetConditionalProtectionIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("protected")]
    [InlineData("open")]
    public Task BothSheetsMeetOriginalPolicyAndValueIntent(string intent) => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, intent)));

    [Theory]
    [InlineData("unlock-missing")]
    [InlineData("hide-missing")]
    [InlineData("lock-wrong")]
    [InlineData("reveal-wrong")]
    [InlineData("locked-hidden-missing")]
    [InlineData("dxf-binding")]
    [InlineData("base-inheritance")]
    [InlineData("predicate")]
    [InlineData("range")]
    [InlineData("live-styles")]
    public Task SchemaValidPolicyAndBindingChangesFailTheGlobalConditionalIntent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part); var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
            var dxfs = styles.Descendants(S + "dxf").ToArray();
            XElement Rule(string column) => sheet.Descendants(S + "conditionalFormatting").Single(e => ((string?)e.Attribute("sqref") ?? "").Split(' ').Contains(column + "1:" + column + "4", StringComparer.Ordinal)).Element(S + "cfRule") ?? throw new InvalidDataException();
            XElement Differential(string column) => dxfs[(int?)Rule(column).Attribute("dxfId") ?? -1];
            switch (mutation)
            {
                case "unlock-missing": Differential("A").Element(S + "protection")?.Remove(); break;
                case "hide-missing": Differential("C").Element(S + "protection")?.Attribute("hidden")?.Remove(); break;
                case "lock-wrong": Differential("B").Element(S + "protection")?.SetAttributeValue("locked", "0"); break;
                case "reveal-wrong": Differential("D").Element(S + "protection")?.SetAttributeValue("hidden", "1"); break;
                case "locked-hidden-missing": Differential("E").Element(S + "protection")?.Remove(); break;
                case "dxf-binding": Rule("A").SetAttributeValue("dxfId", (string?)Rule("F").Attribute("dxfId")); break;
                case "base-inheritance":
                    var cell = sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B1");
                    styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt((int?)cell.Attribute("s") ?? 0).SetAttributeValue("applyProtection", "0"); break;
                case "predicate": Rule("A").SetAttributeValue("operator", "greaterThanOrEqual"); break;
                case "range": Rule("A").Parent?.SetAttributeValue("sqref", "G1:G4"); break;
                case "live-styles":
                    Differential("A").Element(S + "protection")?.SetAttributeValue("locked", "1"); Write("xl/conditional-protection-styles.xml", styles);
                    var links = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels");
                    links.Root?.Elements().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/styles", StringComparison.Ordinal) == true).SetAttributeValue("Target", "conditional-protection-styles.xml"); Write("xl/_rels/workbook.xml.rels", links);
                    var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
                    types.Root?.Add(new XElement(ct + "Override", new XAttribute("PartName", "/xl/conditional-protection-styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"))); Write("[Content_Types].xml", types);
                    styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml"); break;
            }
            Write(part, sheet); Write("xl/styles.xml", styles);
            void Write(string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "protected"));
        Assert.Empty(ContentExpectations.Check(path, expected, "open"));
    });

    [Fact]
    public Task ExplicitDefaultProtectionCanUseAnEmptyNativeElement() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml"; var styles = SpreadsheetConversionTests.ReadXml(zip, part);
            var protection = styles.Descendants(S + "dxf").Select(d => d.Element(S + "protection")).Single(p => (string?)p?.Attribute("locked") == "1" && (string?)p?.Attribute("hidden") == "0") ?? throw new InvalidDataException();
            protection.RemoveAttributes(); zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); styles.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "protected"));
    });
}

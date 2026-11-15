using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetGridColorIntentFixture() : SemanticFeatureFixture("grid-colors.ods.xml", "features/grid-colors-expectations.json", ["grid", "other"]) { }

public sealed class SpreadsheetGridColorIntentTests(SpreadsheetGridColorIntentFixture fixture) : IClassFixture<SpreadsheetGridColorIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("grid")] [InlineData("other")]
    public Task BothSheetsRetainOriginalDataAndIndependentGridPolicy(string intent) => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, intent)));

    [Theory]
    [InlineData("default-flag")] [InlineData("palette-entry")] [InlineData("palette-alpha")] [InlineData("palette-missing")]
    [InlineData("color-binding")] [InlineData("other-sheet-binding")] [InlineData("live-styles")] [InlineData("cache")]
    public Task SchemaValidPaletteAndViewMutationsFailIndependentIntent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
            var part = mutation == "other-sheet-binding" ? "xl/worksheets/sheet2.xml" : "xl/worksheets/sheet1.xml";
            var sheet = SpreadsheetConversionTests.ReadXml(zip, part); var view = sheet.Descendants(S + "sheetView").First();
            switch (mutation)
            {
                case "default-flag": view.SetAttributeValue("defaultGridColor", "1"); break;
                case "palette-entry": case "live-styles": styles.Descendants(S + "rgbColor").First().SetAttributeValue("rgb", "0000FF00"); break;
                case "palette-alpha": styles.Descendants(S + "rgbColor").First().SetAttributeValue("rgb", "FFC0C0C0"); break;
                case "palette-missing": styles.Root?.Element(S + "colors")?.Remove(); break;
                case "color-binding": case "other-sheet-binding": view.SetAttributeValue("colorId", "1"); break;
                case "cache": sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B1").Element(S + "v")?.SetValue("14"); break;
            }
            Write(zip, part, sheet);
            if (mutation == "live-styles") { RedirectStyles(zip, styles); }
            else { Write(zip, "xl/styles.xml", styles); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "grid"));
        Assert.Empty(ContentExpectations.Check(path, expected, "other"));
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task EquivalentPaletteIndexesAndTheDefaultPaletteRetainColorIntent(bool defaults) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml"); var palette = styles.Descendants(S + "indexedColors").Single();
            if (defaults) { styles.Root?.Element(S + "colors")?.Remove(); }
            else
            {
                var colors = palette.Elements().ToArray(); palette.RemoveNodes(); (colors[0], colors[1]) = (colors[1], colors[0]); palette.Add(colors);
            }
            foreach (var part in new[] { "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml" })
            {
                var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
                foreach (var view in sheet.Descendants(S + "sheetView"))
                { view.SetAttributeValue("colorId", (int?)view.Attribute("colorId") == 0 ? defaults ? 22 : 1 : defaults ? 2 : 0); }
                Write(zip, part, sheet);
            }
            RedirectStyles(zip, styles);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "grid")); Assert.Empty(ContentExpectations.Check(path, expected, "other"));
    });

    private static void RedirectStyles(ZipArchive zip, XDocument styles)
    {
        const string part = "xl/_rels/workbook.xml.rels"; var links = SpreadsheetConversionTests.ReadXml(zip, part);
        links.Root?.Elements().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/styles", StringComparison.Ordinal) == true).SetAttributeValue("Target", "grid-palette.xml");
        Write(zip, part, links); Write(zip, "xl/grid-palette.xml", styles);
        var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
        var type = new XElement(types.Root?.Elements().Single(e => (string?)e.Attribute("PartName") == "/xl/styles.xml") ?? throw new InvalidDataException());
        type.SetAttributeValue("PartName", "/xl/grid-palette.xml"); types.Root?.Add(type); Write(zip, "[Content_Types].xml", types);
    }
    private static void Write(ZipArchive zip, string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
}

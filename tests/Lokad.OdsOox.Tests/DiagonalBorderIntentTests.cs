using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DiagonalBorderFixture() : SemanticFeatureFixture("diagonal-borders.ods.xml", "features/diagonal-borders-expectations.json", ["content", "borders"]) { }

public sealed class DiagonalBorderIntentTests(DiagonalBorderFixture fixture) : IClassFixture<DiagonalBorderFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static string Expected => Path.Combine(AppContext.BaseDirectory, "fixtures/features/diagonal-borders-expectations.json");

    [Theory]
    [InlineData("direction")] [InlineData("paint")] [InlineData("color")] [InlineData("missing")]
    [InlineData("cell")] [InlineData("base")] [InlineData("row")] [InlineData("outer")]
    [InlineData("live-styles")] [InlineData("live-sheet")] [InlineData("live-workbook")]
    public async Task SchemaValidFormattingAndLiveBindingChangesFailOnlyBorderIntent(string mutation)
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput());
        if (mutation == "live-styles") { NativeDocumentMutation.RedirectSpreadsheet(bytes, "styles.xml", "live-styles.xml", "styles"); }
        if (mutation is "live-sheet" or "live-workbook")
        {
            XDocument links;
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, true)) { links = Read(zip, "xl/_rels/workbook.xml.rels"); }
            NativeDocumentMutation.RedirectSpreadsheet(bytes, "worksheets/sheet1.xml", "worksheets/live.xml", "worksheet");
            if (mutation == "live-workbook")
            {
                NativeDocumentMutation.RedirectSpreadsheet(bytes, "workbook.xml", "live-workbook.xml", "officeDocument");
                using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true); Write(zip, "xl/_rels/workbook.xml.rels", links);
            }
        }
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var stylePart = mutation == "live-styles" ? "xl/live-styles.xml" : "xl/styles.xml";
            var sheetPart = mutation is "live-sheet" or "live-workbook" ? "xl/worksheets/live.xml" : "xl/worksheets/sheet1.xml";
            var styles = Read(zip, stylePart); var sheet = Read(zip, sheetPart);
            XElement Cell(string address) => sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address);
            var cell = Cell("A1"); var format = Format(styles, cell); var border = Border(styles, format);
            switch (mutation)
            {
                case "direction": border.SetAttributeValue("diagonalDown", "0"); border.SetAttributeValue("diagonalUp", "1"); break;
                case "paint": border.Element(S + "diagonal")?.SetAttributeValue("style", "thick"); break;
                case "color": border.Element(S + "diagonal")?.Element(S + "color")?.SetAttributeValue("rgb", "FF005500"); break;
                case "missing": border.Element(S + "diagonal")?.Remove(); break;
                case "base": format.SetAttributeValue("applyBorder", "0"); format.SetAttributeValue("xfId", "0"); break;
                case "row":
                    sheet.Descendants(S + "c").SingleOrDefault(c => (string?)c.Attribute("r") == "B3")?.Attribute("s")?.Remove();
                    sheet.Descendants(S + "row").Single(r => (string?)r.Attribute("r") == "3").SetAttributeValue("customFormat", "0"); break;
                case "outer": Border(styles, Format(styles, Cell("A2"))).Element(S + "left")?.Attribute("style")?.Remove(); break;
                case "live-styles": border.SetAttributeValue("diagonalDown", "0"); break;
                default: cell.SetAttributeValue("s", (string?)Cell("B1").Attribute("s")); break;
            }
            Write(zip, stylePart, styles); Write(zip, sheetPart, sheet);
        }
        await SpreadsheetOutputAssertions.Inspect(bytes.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expected, "content"));
            Assert.NotEmpty(ContentExpectations.Check(path, Expected, "borders"));
        });
    }

    [Fact]
    public Task ChangingTheStoredScalarFailsOnlyContentIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B5").Element(S + "v")?.SetValue("8"); Write(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "borders"));
    });

    [Fact]
    public async Task EquivalentInheritedPaintBooleanSpellingsAndInactiveRowStylesRetainBothIntents()
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput());
        NativeDocumentMutation.RedirectSpreadsheet(bytes, "styles.xml", "live-styles.xml", "styles");
        NativeDocumentMutation.RedirectSpreadsheet(bytes, "worksheets/sheet1.xml", "worksheets/live.xml", "worksheet");
        NativeDocumentMutation.RedirectSpreadsheet(bytes, "workbook.xml", "live-workbook.xml", "officeDocument");
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var styles = Read(zip, "xl/live-styles.xml"); var sheet = Read(zip, "xl/worksheets/live.xml");
            foreach (var border in styles.Root?.Element(S + "borders")?.Elements(S + "border") ?? [])
            {
                foreach (var flag in new[] { "diagonalUp", "diagonalDown" }) { border.SetAttributeValue(flag, (string?)border.Attribute(flag) == "1" ? "true" : "false"); }
                foreach (var color in border.Descendants(S + "color")) { color.SetAttributeValue("rgb", ((string?)color.Attribute("rgb"))?.ToLowerInvariant()); }
            }
            var cell = sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "A1"); var format = Format(styles, cell);
            format.SetAttributeValue("applyBorder", "0"); format.Attribute("borderId")?.Remove();
            var row = sheet.Descendants(S + "row").Single(r => (string?)r.Attribute("r") == "5");
            row.SetAttributeValue("s", (string?)sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "C1").Attribute("s")); row.SetAttributeValue("customFormat", "false");
            sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "A5").Attribute("s")?.Remove();
            Write(zip, "xl/live-styles.xml", styles); Write(zip, "xl/worksheets/live.xml", sheet);
        }
        await SpreadsheetOutputAssertions.Inspect(bytes.ToArray(), path =>
        { Assert.Empty(ContentExpectations.Check(path, Expected, "content")); Assert.Empty(ContentExpectations.Check(path, Expected, "borders")); });
    }

    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    private static XElement Format(XDocument styles, XElement cell) => styles.Root?.Element(S + "cellXfs")?.Elements(S + "xf").ElementAt((int?)cell.Attribute("s") ?? 0) ?? throw new InvalidDataException();
    private static XElement Border(XDocument styles, XElement format) => styles.Root?.Element(S + "borders")?.Elements(S + "border").ElementAt((int?)format.Attribute("borderId") ?? 0) ?? throw new InvalidDataException();
}

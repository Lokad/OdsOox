using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetViewIntentTests
{
    private static readonly XNamespace S = SpreadsheetViewTests.S;
    [Fact]
    public async Task AuthoredViewsRetainBothWindowsAndAllSheetBindings()
    { await WithFixture((path, expectations) => Assert.Empty(ContentExpectations.Check(path, expectations, "views"))); }

    [Theory]
    [InlineData("window-count")]
    [InlineData("window-active")]
    [InlineData("tabs")]
    [InlineData("sheet-count")]
    [InlineData("view-binding")]
    [InlineData("grid")]
    [InlineData("headers")]
    [InlineData("zeros")]
    [InlineData("outline")]
    [InlineData("mode")]
    [InlineData("zoom")]
    [InlineData("normal-zoom")]
    [InlineData("page-zoom")]
    [InlineData("scroll")]
    [InlineData("freeze-state")]
    [InlineData("freeze-count")]
    [InlineData("pane-scroll")]
    [InlineData("active-pane")]
    [InlineData("cursor")]
    [InlineData("selection")]
    [InlineData("worksheet-target")]
    [InlineData("workbook-target")]
    public async Task SchemaValidViewChangesFailIndependentIntent(string mutation)
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
                var part = "xl/worksheets/sheet1.xml"; var document = SpreadsheetConversionTests.ReadXml(zip, part);
                var view = document.Descendants(S + "sheetView").First(); var pane = view.Element(S + "pane"); var selection = view.Elements(S + "selection").Last();
                switch (mutation)
                {
                    case "window-count":
                        workbook.Descendants(S + "workbookView").Last().Remove();
                        for (var i = 1; i <= 4; i++)
                        {
                            var name = "xl/worksheets/sheet" + i + ".xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, name);
                            sheet.Descendants(S + "sheetView").Last().Remove(); Write(name, sheet);
                        }
                        document = SpreadsheetConversionTests.ReadXml(zip, part); break;
                    case "window-active": workbook.Descendants(S + "workbookView").First().SetAttributeValue("activeTab", "0"); break;
                    case "tabs": workbook.Descendants(S + "workbookView").First().SetAttributeValue("showSheetTabs", "1"); break;
                    case "sheet-count": document.Descendants(S + "sheetView").Last().Remove(); break;
                    case "view-binding":
                        foreach (var node in document.Descendants(S + "sheetView")) { node.SetAttributeValue("workbookViewId", (string?)node.Attribute("workbookViewId") == "0" ? "1" : "0"); } break;
                    case "grid": view.SetAttributeValue("showGridLines", "1"); break;
                    case "headers": view.SetAttributeValue("showRowColHeaders", "0"); break;
                    case "zeros": view.SetAttributeValue("showZeros", "0"); break;
                    case "outline": view.SetAttributeValue("showOutlineSymbols", "1"); break;
                    case "mode": view.SetAttributeValue("view", "pageBreakPreview"); break;
                    case "zoom": view.SetAttributeValue("zoomScale", "151"); break;
                    case "normal-zoom": view.SetAttributeValue("zoomScaleNormal", "151"); break;
                    case "page-zoom": view.SetAttributeValue("zoomScaleSheetLayoutView", "76"); break;
                    case "scroll": view.SetAttributeValue("topLeftCell", "B1"); break;
                    case "freeze-state": pane?.SetAttributeValue("state", "split"); break;
                    case "freeze-count": pane?.SetAttributeValue("xSplit", "3"); break;
                    case "pane-scroll": pane?.SetAttributeValue("topLeftCell", "G8"); break;
                    case "active-pane": pane?.SetAttributeValue("activePane", "topRight"); break;
                    case "cursor": selection.SetAttributeValue("activeCell", "I11"); selection.SetAttributeValue("sqref", "I11"); break;
                    case "selection": selection.SetAttributeValue("sqref", "I10:I11"); break;
                    case "workbook-target":
                        var alternate = XDocument.Parse(workbook.ToString()); alternate.Descendants(S + "workbookView").First().SetAttributeValue("activeTab", "0");
                        Write("xl/view-workbook.xml", alternate); Write("xl/_rels/view-workbook.xml.rels", SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels"));
                        var root = SpreadsheetConversionTests.ReadXml(zip, "_rels/.rels"); root.Root?.Elements().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).SetAttributeValue("Target", "xl/view-workbook.xml"); Write("_rels/.rels", root);
                        var content = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); XNamespace contentNs = "http://schemas.openxmlformats.org/package/2006/content-types";
                        content.Root?.Add(new XElement(contentNs + "Override", new XAttribute("PartName", "/xl/view-workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"))); Write("[Content_Types].xml", content); break;
                    default:
                        view.SetAttributeValue("zoomScale", "151"); part = "xl/worksheets/view-alternate.xml";
                        var relationships = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels");
                        relationships.Root?.Elements().Single(e => (string?)e.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/view-alternate.xml");
                        Write("xl/_rels/workbook.xml.rels", relationships);
                        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types"; var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
                        types.Root?.Add(new XElement(ct + "Override", new XAttribute("PartName", "/" + part), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
                        Write("[Content_Types].xml", types); break;
                }
                Write(part, document); Write("xl/workbook.xml", workbook);
                void Write(string name, XDocument xml) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); xml.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expectations, "views"));
        });
    }

    [Fact]
    public async Task ViewOrderAndEquivalentBooleanNumericSpellingsRetainIntent()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part); var parent = xml.Root?.Element(S + "sheetViews") ?? throw new InvalidDataException();
                var views = parent.Elements().Reverse().ToArray(); parent.RemoveNodes(); parent.Add(views);
                foreach (var a in xml.Descendants(S + "sheetView").Attributes().Where(a => a.Name.LocalName.StartsWith("show", StringComparison.Ordinal) || a.Name.LocalName == "tabSelected"))
                { a.Value = a.Value == "1" ? "true" : "false"; }
                foreach (var pane in xml.Descendants(S + "pane")) { pane.SetAttributeValue("xSplit", "2.0"); pane.SetAttributeValue("ySplit", "3.0"); }
                zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "views"));
        });
    }

    internal static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "views.ods.xml"), source);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target)); var expectations = Path.Combine(fixtures, "expectations.json");
            foreach (var key in new[] { "views-1", "views-2", "views-3" }) { Assert.Empty(ContentExpectations.Check(target, expectations, key)); }
            verify(target, expectations);
        }
        finally { File.Delete(source); File.Delete(target); }
    }
}

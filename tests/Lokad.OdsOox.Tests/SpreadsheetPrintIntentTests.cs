using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPrintIntentTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    [Theory]
    [InlineData("literal-eight")]
    [InlineData("escaped-once")]
    [InlineData("run-boundary")]
    public async Task StringIntentDecodesFourDigitEscapesOncePerTextItem(string mode)
    {
        await WithFixture((path, expectations) =>
        {
            const string literal = "outside _x0041_";
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var name = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, name);
                var text = xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "F1").Element(S + "is") ?? throw new InvalidDataException();
                text.RemoveNodes();
                if (mode == "literal-eight") { text.Add(new XElement(S + "t", "outside _x00000041_")); }
                else if (mode == "escaped-once") { text.Add(new XElement(S + "t", "outside _x005F_x0041_")); }
                else { text.Add(new XElement(S + "r", new XElement(S + "t", "outside _x00")), new XElement(S + "r", new XElement(S + "t", "41_"))); }
                zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); xml.Save(stream);
            }
            var expected = JsonNode.Parse(File.ReadAllText(expectations)) ?? throw new InvalidDataException();
            var cell = expected["spreadsheets"]?["print-layout"]?["cells"]?["F1"] ?? throw new InvalidDataException();
            cell["value"] = mode == "literal-eight" ? "outside _x00000041_" : literal;
            var control = Path.ChangeExtension(path, ".json");
            try
            {
                File.WriteAllText(control, expected.ToJsonString()); Assert.Empty(TargetValidation.Validate(path));
                Assert.Empty(ContentExpectations.Check(path, control, "print-layout"));
            }
            finally { File.Delete(control); }
        });
    }
    [Fact]
    public async Task AuthoredPrintFixtureRetainsAreasScopeInheritedLayoutAndNonprintedCells()
    { await WithFixture((path, expectations) => Assert.Empty(ContentExpectations.Check(path, expectations, "print-layout"))); }

    [Theory]
    [InlineData("paper")]
    [InlineData("orientation")]
    [InlineData("margin")]
    [InlineData("scale")]
    [InlineData("mode")]
    [InlineData("fit-limit")]
    [InlineData("order")]
    [InlineData("first-number")]
    [InlineData("first-mode")]
    [InlineData("grid")]
    [InlineData("grid-set")]
    [InlineData("center")]
    [InlineData("area")]
    [InlineData("area-scope")]
    [InlineData("titles")]
    [InlineData("worksheet-target")]
    [InlineData("header")]
    [InlineData("string-escape")]
    public async Task SchemaValidPrintMutationsFailIndependentIntent(string mutation)
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = mutation is "area" or "area-scope" or "titles" ? "xl/workbook.xml" : mutation == "fit-limit" ? "xl/worksheets/sheet2.xml" : "xl/worksheets/sheet1.xml";
                var xml = SpreadsheetConversionTests.ReadXml(zip, part);
                var setup = xml.Root?.Element(S + "pageSetup"); var options = xml.Root?.Element(S + "printOptions");
                if (mutation == "paper") { setup?.SetAttributeValue("paperSize", "5"); }
                else if (mutation == "orientation") { setup?.SetAttributeValue("orientation", "portrait"); }
                else if (mutation == "margin") { xml.Root?.Element(S + "pageMargins")?.SetAttributeValue("left", "0.6001"); }
                else if (mutation == "scale") { setup?.SetAttributeValue("scale", "86"); }
                else if (mutation == "mode") { xml.Descendants(S + "pageSetUpPr").Single().SetAttributeValue("fitToPage", "1"); }
                else if (mutation == "fit-limit") { setup?.SetAttributeValue("fitToHeight", "2"); }
                else if (mutation == "order") { setup?.SetAttributeValue("pageOrder", "downThenOver"); }
                else if (mutation == "first-number") { setup?.SetAttributeValue("firstPageNumber", "4"); }
                else if (mutation == "first-mode") { setup?.SetAttributeValue("useFirstPageNumber", "0"); }
                else if (mutation == "grid") { options?.SetAttributeValue("gridLines", "0"); }
                else if (mutation == "grid-set") { options?.SetAttributeValue("gridLinesSet", "0"); }
                else if (mutation == "center") { options?.SetAttributeValue("horizontalCentered", "0"); }
                else if (mutation == "header") { xml.Descendants(S + "oddHeader").Single().Value = "Injected"; }
                else if (mutation == "string-escape") { xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "F1").Descendants(S + "t").Single().Value = "outside _x0041_"; }
                else if (mutation is "area" or "area-scope")
                {
                    var area = xml.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == "_xlnm.Print_Area" && (string?)n.Attribute("localSheetId") == "0");
                    if (mutation == "area") { area.Value = area.Value.Replace("$C$6", "$C$5", StringComparison.Ordinal); } else { area.Attribute("localSheetId")?.Remove(); }
                }
                else if (mutation == "titles") { xml.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == "_xlnm.Print_Titles").Value = "'Print O''Brien 🧮'!$2:$2"; }
                else
                {
                    setup?.SetAttributeValue("scale", "86"); part = "xl/worksheets/alternate.xml";
                    var rels = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels");
                    rels.Root?.Elements().Single(e => (string?)e.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/alternate.xml"); Write("xl/_rels/workbook.xml.rels", rels);
                    var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
                    types.Root?.Add(new XElement(ct + "Override", new XAttribute("PartName", "/" + part), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"))); Write("[Content_Types].xml", types);
                }
                Write(part, xml);
                void Write(string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expectations, "print-layout"));
        });
    }

    [Fact]
    public async Task EquivalentPaperCodesAndBooleanSpellingsDoNotChangePrintIntent()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var name = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, name);
                xml.Root?.Element(S + "pageSetup")?.SetAttributeValue("paperSize", "18");
                foreach (var attribute in xml.Descendants().Attributes().Where(a => a.Name.LocalName is "fitToPage" or "headings" or "gridLines" or "gridLinesSet" or "horizontalCentered" or "verticalCentered" or "useFirstPageNumber"))
                { attribute.Value = attribute.Value == "1" ? "true" : "false"; }
                zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); xml.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "print-layout"));
        });
    }

    private static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "print.ods.xml"), source);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            var expectations = Path.Combine(fixtures, "expectations.json"); Assert.Empty(ContentExpectations.Check(target, expectations, "print-layout-narrow")); verify(target, expectations);
        }
        finally { File.Delete(source); File.Delete(target); }
    }
}

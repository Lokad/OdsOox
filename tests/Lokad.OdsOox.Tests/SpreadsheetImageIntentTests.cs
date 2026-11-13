using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetImageIntentTests
{
    [Fact]
    public async Task AuthoredPicturesPreserveEveryPlacementMediaByteAndCell()
    { await WithFixture((path, expectations) => Assert.Empty(ContentExpectations.Check(path, expectations, "pictures"))); }

    [Theory]
    [InlineData("name")]
    [InlineData("title")]
    [InlineData("description")]
    [InlineData("literal")]
    [InlineData("start-cell")]
    [InlineData("start-offset")]
    [InlineData("end-cell")]
    [InlineData("end-offset")]
    [InlineData("extent")]
    [InlineData("absolute")]
    [InlineData("anchor-policy")]
    [InlineData("mirror")]
    [InlineData("image-binding")]
    [InlineData("missing-picture")]
    [InlineData("stacking")]
    [InlineData("unused-media")]
    [InlineData("drawing-target")]
    public async Task SchemaValidPictureMutationsFailIndependentIntent(string mutation)
    {
        await WithFixture((path, expectations) =>
        {
            var x = SpreadsheetImageTests.D; var a = SpreadsheetImageTests.A;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = "xl/drawings/drawing1.xml"; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
                var first = doc.Root?.Elements().First() ?? throw new InvalidDataException();
                var metadata = first.Descendants(x + "cNvPr").Single(); var twoCell = doc.Root?.Element(x + "twoCellAnchor") ?? throw new InvalidDataException();
                switch (mutation)
                {
                    case "name": metadata.SetAttributeValue("name", "lost"); break;
                    case "title": metadata.SetAttributeValue("title", "lost"); break;
                    case "description": metadata.SetAttributeValue("descr", "lost"); break;
                    case "literal": metadata.SetAttributeValue("descr", ((string?)metadata.Attribute("descr"))?.Replace("_x0041_", "_x005F_x0041_", StringComparison.Ordinal)); break;
                    case "start-cell": first.Element(x + "from")?.Element(x + "col")?.SetValue("2"); break;
                    case "start-offset": first.Element(x + "from")?.Element(x + "colOff")?.SetValue("10"); break;
                    case "end-cell": twoCell.Element(x + "to")?.Element(x + "row")?.SetValue("4"); break;
                    case "end-offset": twoCell.Element(x + "to")?.Element(x + "rowOff")?.SetValue("10"); break;
                    case "extent": first.Element(x + "ext")?.SetAttributeValue("cx", "10"); break;
                    case "absolute": doc.Root?.Element(x + "absoluteAnchor")?.Element(x + "pos")?.SetAttributeValue("x", "0"); break;
                    case "anchor-policy": twoCell.SetAttributeValue("editAs", "oneCell"); break;
                    case "mirror":
                        var mirror = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing2.xml"); mirror.Descendants(a + "xfrm").Single().SetAttributeValue("flipH", "0"); Write("xl/drawings/drawing2.xml", mirror); break;
                    case "image-binding":
                        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"; first.Descendants(a + "blip").Single().SetAttributeValue(r + "embed", "i0"); break;
                    case "missing-picture": first.Remove(); break;
                    case "stacking": first.Remove(); doc.Root?.Add(first); break;
                    case "unused-media":
                        zip.GetEntry("xl/media/image2.png")?.Delete(); var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
                        types.Root?.Elements().Single(e => (string?)e.Attribute("PartName") == "/xl/media/image2.png").Remove(); Write("[Content_Types].xml", types); break;
                    default:
                        first.Element(x + "from")?.Element(x + "colOff")?.SetValue("10"); part = "xl/drawings/alternate.xml";
                        Write("xl/drawings/_rels/alternate.xml.rels", SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/_rels/drawing1.xml.rels"));
                        var links = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/_rels/sheet1.xml.rels"); links.Root?.Elements().Single(e => (string?)e.Attribute("Id") == "rIdDrawing").SetAttributeValue("Target", "../drawings/alternate.xml"); Write("xl/worksheets/_rels/sheet1.xml.rels", links);
                        var ct = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); XNamespace c = "http://schemas.openxmlformats.org/package/2006/content-types";
                        ct.Root?.Add(new XElement(c + "Override", new XAttribute("PartName", "/" + part), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.drawing+xml"))); Write("[Content_Types].xml", ct); break;
                }
                Write(part, doc);
                void Write(string name, XDocument xml) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); xml.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expectations, "pictures"));
        });
    }

    [Fact]
    public async Task EquivalentLexicalCoordinatesAndBooleanFlagsPreserveIntent()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                foreach (var part in new[] { "xl/drawings/drawing1.xml", "xl/drawings/drawing2.xml" })
                {
                    var doc = SpreadsheetConversionTests.ReadXml(zip, part);
                    foreach (var e in doc.Descendants().Where(e => e.Name.LocalName is "col" or "row" or "colOff" or "rowOff")) { e.Value = "+000" + e.Value; }
                    foreach (var attr in doc.Descendants().Attributes().Where(a => a.Name.LocalName is "flipH" or "flipV")) { attr.Value = attr.Value == "1" ? "true" : "false"; }
                    zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream);
                }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "pictures"));
        });
    }

    private static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "pictures.ods.xml"), source); using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            var expectations = Path.Combine(fixtures, "expectations.json"); Assert.Empty(ContentExpectations.Check(target, expectations, "pictures-mirror")); verify(target, expectations);
        }
        finally { File.Delete(source); File.Delete(target); }
    }
}

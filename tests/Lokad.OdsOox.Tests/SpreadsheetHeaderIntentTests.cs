using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetHeaderIntentTests
{
    [Fact]
    public async Task AuthoredMultipageStoriesAndAllCellsPassIndependentIntent()
    { await WithFixture((path, expectations) => Assert.Empty(ContentExpectations.Check(path, expectations, "print-headers"))); }

    [Theory]
    [InlineData("text")]
    [InlineData("field")]
    [InlineData("field-literal")]
    [InlineData("region")]
    [InlineData("font")]
    [InlineData("size")]
    [InlineData("color")]
    [InlineData("bold")]
    [InlineData("underline")]
    [InlineData("first")]
    [InlineData("even")]
    [InlineData("scale")]
    [InlineData("alignment")]
    [InlineData("body-margin")]
    [InlineData("header-margin")]
    [InlineData("footer")]
    [InlineData("worksheet-target")]
    public async Task SchemaValidStoryMutationsFailIndependentIntent(string mutation)
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = "xl/worksheets/sheet1.xml"; var doc = SpreadsheetConversionTests.ReadXml(zip, part); var s = SpreadsheetPrintTests.S;
                var h = doc.Root?.Element(s + "headerFooter") ?? throw new InvalidDataException();
                var header = h.Element(s + "oddHeader") ?? throw new InvalidDataException();
                switch (mutation)
                {
                    case "text": header.Value = header.Value.Replace("Left", "Lost", StringComparison.Ordinal); break;
                    case "field": header.Value = header.Value.Replace("&P", "&N", StringComparison.Ordinal); break;
                    case "field-literal": header.Value = header.Value.Replace("&P", "{P}", StringComparison.Ordinal); break;
                    case "region": header.Value = header.Value.Replace("&L", "&R", StringComparison.Ordinal); break;
                    case "font": header.Value = header.Value.Replace("Arial", "Calibri", StringComparison.Ordinal); break;
                    case "size": header.Value = header.Value.Replace("&12", "&11", StringComparison.Ordinal); break;
                    case "color": header.Value = header.Value.Replace("&K123456", "&K654321", StringComparison.Ordinal); break;
                    case "bold": header.Value = header.Value.Replace(",Bold", ",Regular", StringComparison.Ordinal); break;
                    case "underline": header.Value = header.Value.Replace("&U", "", StringComparison.Ordinal); break;
                    case "first": h.SetAttributeValue("differentFirst", "0"); break;
                    case "even": h.SetAttributeValue("differentOddEven", "0"); break;
                    case "scale": h.SetAttributeValue("scaleWithDoc", "0"); break;
                    case "alignment": h.SetAttributeValue("alignWithMargins", "0"); break;
                    case "body-margin": doc.Root?.Element(s + "pageMargins")?.SetAttributeValue("top", ".5"); break;
                    case "header-margin": doc.Root?.Element(s + "pageMargins")?.SetAttributeValue("header", ".25"); break;
                    case "footer": h.Element(s + "firstFooter")?.Remove(); break;
                    default:
                        header.Value = header.Value.Replace("Left", "Lost", StringComparison.Ordinal); part = "xl/worksheets/alternate-header.xml";
                        var rel = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels");
                        rel.Root?.Elements().Single(e => (string?)e.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/alternate-header.xml"); Write("xl/_rels/workbook.xml.rels", rel);
                        var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
                        types.Root?.Add(new XElement(ct + "Override", new XAttribute("PartName", "/" + part), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"))); Write("[Content_Types].xml", types); break;
                }
                Write(part, doc);
                void Write(string name, XDocument xml) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); xml.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expectations, "print-headers"));
        });
    }

    [Fact]
    public async Task EquivalentFontCaseAndBooleanLexicalFormsKeepIntent()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = "xl/worksheets/sheet1.xml"; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
                var header = doc.Descendants(SpreadsheetPrintTests.S + "oddHeader").Single();
                header.Value = header.Value.Replace(",Regular", ",regular", StringComparison.Ordinal).Replace(",Bold", ",bold", StringComparison.Ordinal);
                foreach (var a in doc.Descendants(SpreadsheetPrintTests.S + "headerFooter").Attributes()) { a.Value = a.Value == "1" ? "true" : "false"; }
                zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "print-headers"));
        });
    }

    private static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "print-headers.ods.xml"), source);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            var expectations = Path.Combine(fixtures, "expectations.json"); Assert.Empty(ContentExpectations.Check(target, expectations, "print-headers-shared")); verify(target, expectations);
        }
        finally { File.Delete(source); File.Delete(target); }
    }
}

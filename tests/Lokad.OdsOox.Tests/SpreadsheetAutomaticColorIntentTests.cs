using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAutomaticColorIntentFixture() : SemanticFeatureFixture("spreadsheet-automatic-color.ods.xml", "features/spreadsheet-automatic-color-expectations.json", ["colors", "content"]) { }

public sealed class SpreadsheetAutomaticColorIntentTests(SpreadsheetAutomaticColorIntentFixture fixture) : IClassFixture<SpreadsheetAutomaticColorIntentFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public Task AutomaticSelectorsAndIndependentRgbResetsMeetSourceIntent() => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "colors")));

    [Theory]
    [InlineData("fixed-for-auto")] [InlineData("auto-for-fixed")]
    [InlineData("theme")] [InlineData("tint")] [InlineData("saved-rgb")] [InlineData("font-binding")]
    public Task SchemaValidColorAndBindingChangesFailWhileContentChecksStayIndependent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml"; var styles = SpreadsheetConversionTests.ReadXml(zip, part); var fonts = styles.Root?.Element(S + "fonts")?.Elements(S + "font").ToArray() ?? [];
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            if (mutation == "saved-rgb")
            {
                var run = sheet.Descendants(S + "r").Single(node => node.Element(S + "t")?.Value == "Saved green."); run.Element(S + "rPr")?.Element(S + "color")?.SetAttributeValue("rgb", "FF000000"); Write(zip, "xl/worksheets/sheet1.xml", sheet);
            }
            else if (mutation == "font-binding")
            {
                var cell = sheet.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "A3");
                var format = styles.Root?.Element(S + "cellXfs")?.Elements(S + "xf").ElementAt((int?)cell.Attribute("s") ?? 0); format?.SetAttributeValue("applyFont", "0"); Write(zip, part, styles);
            }
            else
            {
                var color = mutation == "auto-for-fixed" ? fonts.SelectMany(font => font.Elements(S + "color")).First(node => (string?)node.Attribute("rgb") == "FFAA0000") : fonts.SelectMany(font => font.Elements(S + "color")).First(node => (string?)node.Attribute("auto") == "1");
                if (mutation == "theme") { color.SetAttributeValue("theme", "1"); }
                else if (mutation == "tint") { color.SetAttributeValue("tint", "0.5"); }
                else { color.RemoveAttributes(); color.SetAttributeValue(mutation == "auto-for-fixed" ? "auto" : "rgb", mutation == "auto-for-fixed" ? "1" : "FF000000"); }
                Write(zip, part, styles);
            }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "colors")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task AContentChangeDoesNotFailTheIndependentCellColorIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part); sheet.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "A1").Descendants(S + "t").Single().Value = "changed"; Write(zip, part, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "colors")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("indexed")] [InlineData("implicit")] [InlineData("false-auto-rgb")]
    public Task EquivalentNativeColorSelectorsRemainAccepted(string form) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            foreach (var part in new[] { "xl/styles.xml", "xl/worksheets/sheet1.xml" })
            {
                var document = SpreadsheetConversionTests.ReadXml(zip, part);
                foreach (var color in document.Descendants(S + "color").ToArray())
                {
                    if (form == "false-auto-rgb") { if (color.Attribute("rgb") is not null) { color.SetAttributeValue("auto", "0"); } continue; }
                    if ((string?)color.Attribute("auto") != "1") { continue; }
                    if (form == "indexed") { color.RemoveAttributes(); color.SetAttributeValue("indexed", "64"); }
                    else { color.Remove(); }
                }
                Write(zip, part, document);
            }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "colors"));
    });

    [Fact]
    public Task RichColorsFollowTheLiveSharedStringRelationship() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string sheetPart = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, sheetPart);
            var cell = sheet.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "A7"); var body = cell.Element(S + "is") ?? throw new InvalidDataException();
            var shared = new XDocument(new XElement(S + "sst", new XAttribute("count", "1"), new XAttribute("uniqueCount", "1"), new XElement(S + "si", body.Nodes())));
            body.Remove(); cell.SetAttributeValue("t", "s"); cell.Add(new XElement(S + "v", "0")); Write(zip, sheetPart, sheet); Write(zip, "xl/live-colors.xml", shared);
            XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships"; var links = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels"); links.Root?.Add(new XElement(p + "Relationship", new XAttribute("Id", "rIdColorStrings"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings"), new XAttribute("Target", "live-colors.xml"))); Write(zip, "xl/_rels/workbook.xml.rels", links);
            var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); types.Root?.Add(new XElement(types.Root.Name.Namespace + "Override", new XAttribute("PartName", "/xl/live-colors.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"))); Write(zip, "[Content_Types].xml", types);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "colors")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var shared = SpreadsheetConversionTests.ReadXml(zip, "xl/live-colors.xml"); shared.Descendants(S + "r").Single(node => node.Element(S + "t")?.Value == "Saved green.").Element(S + "rPr")?.Element(S + "color")?.SetAttributeValue("rgb", "FF000000"); Write(zip, "xl/live-colors.xml", shared);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "colors")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task TheColorOracleFollowsTheLiveStylePart() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml"); Write(zip, "xl/live-styles.xml", styles);
            var links = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels"); links.Root?.Elements().Single(link => ((string?)link.Attribute("Type"))?.EndsWith("/styles", StringComparison.Ordinal) == true).SetAttributeValue("Target", "live-styles.xml"); Write(zip, "xl/_rels/workbook.xml.rels", links);
            var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); var entry = types.Root?.Elements().Single(node => (string?)node.Attribute("PartName") == "/xl/styles.xml") ?? throw new InvalidDataException(); var other = new XElement(entry); other.SetAttributeValue("PartName", "/xl/live-styles.xml"); entry.AddAfterSelf(other); Write(zip, "[Content_Types].xml", types);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "colors"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/live-styles.xml"); var color = styles.Root?.Element(S + "fonts")?.Descendants(S + "color").First(node => (string?)node.Attribute("auto") == "1") ?? throw new InvalidDataException(); color.RemoveAttributes(); color.SetAttributeValue("rgb", "FF000000"); Write(zip, "xl/live-styles.xml", styles);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "colors")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void Write(ZipArchive zip, string part, XDocument document) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetScriptFontIntentFixture() : SemanticFeatureFixture("spreadsheet-script-fonts.ods.xml", "features/spreadsheet-script-fonts-expectations.json", ["fonts", "content"]) { }

public sealed class SpreadsheetScriptFontIntentTests(SpreadsheetScriptFontIntentFixture fixture) : IClassFixture<SpreadsheetScriptFontIntentFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public Task ActualScriptRunsAndIndependentStylesMeetTheAuthoredIntent() => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "fonts")));

    [Theory]
    [InlineData("face")] [InlineData("size")] [InlineData("bold")]
    [InlineData("italic")] [InlineData("theme")]
    public Task SchemaValidFontChangesFailWithoutChangingStoredValuesOrOtherStories(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            var properties = Cell(sheet, "A2").Descendants(S + "r").Single(run => (run.Element(S + "t")?.Value ?? "").Contains("東方", StringComparison.Ordinal)).Element(S + "rPr") ?? throw new InvalidDataException();
            if (mutation == "theme") { properties.Add(new XElement(S + "scheme", new XAttribute("val", "minor"))); }
            else { properties.Element(S + (mutation switch { "face" => "rFont", "size" => "sz", "bold" => "b", _ => "i" }))?.SetAttributeValue("val", mutation switch { "face" => "Arial", "size" => "17", _ => "1" }); }
            Write(zip, part, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "fonts")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task TheLiteralPictureUsesItsLiveCellFontBinding() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml"; var styles = SpreadsheetConversionTests.ReadXml(zip, part); var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var format = styles.Descendants(S + "cellXfs").Single().Elements().ElementAt((int?)Cell(sheet, "A11").Attribute("s") ?? 0); format.SetAttributeValue("fontId", "0"); Write(zip, part, styles);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "fonts")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("split")] [InlineData("inherited-latin")]
    public Task EquivalentRichRunPartitionsAndInheritedLatinMetricsRemainAccepted(string form) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part); var cell = Cell(sheet, "A1");
            if (form == "inherited-latin") { cell.Descendants(S + "r").First().Element(S + "rPr")?.Remove(); }
            else
            {
                var run = cell.Descendants(S + "r").Single(node => (node.Element(S + "t")?.Value ?? "").Contains("東西", StringComparison.Ordinal)); var tail = new XElement(run);
                var text = run.Element(S + "t") ?? throw new InvalidDataException(); var value = text.Value; text.Value = value[..1]; tail.Element(S + "t")?.SetValue(value[1..]); run.AddAfterSelf(tail);
            }
            Write(zip, part, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "fonts")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task HeaderAndNoteMetricsHaveSeparateIntentFromBodyFonts(bool note) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = note ? "xl/comments1.xml" : "xl/worksheets/sheet1.xml"; var document = SpreadsheetConversionTests.ReadXml(zip, part);
            if (note) { document.Descendants(S + "r").Single(node => (node.Element(S + "t")?.Value ?? "").Contains("東注", StringComparison.Ordinal)).Element(S + "rPr")?.Element(S + "sz")?.SetAttributeValue("val", "17"); }
            else { var header = document.Descendants(S + "oddHeader").Single(); header.Value = header.Value.Replace("&16&K", "&17&K", StringComparison.Ordinal); }
            Write(zip, part, document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "fonts")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task StoredValueChangesLeaveTheIndependentBodyFontIntentValid() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part); Cell(sheet, "A10").Element(S + "v")?.SetValue("43"); Write(zip, part, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "fonts")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    private static XElement Cell(XDocument sheet, string address) => sheet.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == address);
    private static void Write(ZipArchive zip, string part, XDocument document) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
}

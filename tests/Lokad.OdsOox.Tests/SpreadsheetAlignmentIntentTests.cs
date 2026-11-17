using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAlignmentIntentFixture() : SemanticFeatureFixture("spreadsheet-alignment.ods.xml", "features/spreadsheet-alignment-expectations.json", ["alignment", "content"]) { }

public sealed class SpreadsheetAlignmentIntentTests(SpreadsheetAlignmentIntentFixture fixture) : IClassFixture<SpreadsheetAlignmentIntentFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public Task FixedTypesAndIndependentInheritanceMeetAuthoredIntent() => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "alignment")));

    [Theory]
    [InlineData("horizontal")] [InlineData("cell-binding")] [InlineData("apply-flag")] [InlineData("styles-binding")]
    public Task SchemaValidAlignmentChangesFailWithoutChangingStoredValues(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
            var cell = sheet.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "A3");
            var format = styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt((int?)cell.Attribute("s") ?? 0) ?? throw new InvalidDataException();
            if (mutation == "cell-binding") { cell.SetAttributeValue("s", "0"); Write(zip, "xl/worksheets/sheet1.xml", sheet); }
            else
            {
                if (mutation == "apply-flag")
                {
                    format.SetAttributeValue("applyAlignment", "0"); format.SetAttributeValue("xfId", "0");
                    var parent = styles.Root?.Element(S + "cellStyleXfs")?.Elements().First() ?? throw new InvalidDataException(); parent.Element(S + "alignment")?.SetAttributeValue("horizontal", "center");
                }
                else { format.Element(S + "alignment")?.SetAttributeValue("horizontal", "center"); }
                if (mutation == "styles-binding")
                {
                    NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", "xl/styles.xml", "xl/alternate-styles.xml", "styles", styles);
                }
                else { Write(zip, "xl/styles.xml", styles); }
            }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "alignment")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task StoredValueMutationsLeaveAlignmentIntentValid() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var document = SpreadsheetConversionTests.ReadXml(zip, part); document.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "A2").Element(S + "v")?.SetValue("43"); Write(zip, part, document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "alignment")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("duplicate-format")] [InlineData("inherited-alignment")]
    public Task EquivalentLiveFormatBindingsRemainAccepted(string representation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml"); var cell = sheet.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "A3");
            var formats = styles.Root?.Element(S + "cellXfs") ?? throw new InvalidDataException(); var format = formats.Elements().ElementAt((int?)cell.Attribute("s") ?? 0);
            if (representation == "duplicate-format")
            { var index = formats.Elements().Count(); formats.Add(new XElement(format)); formats.SetAttributeValue("count", index + 1); cell.SetAttributeValue("s", index); Write(zip, "xl/worksheets/sheet1.xml", sheet); }
            else
            {
                var parents = styles.Root?.Element(S + "cellStyleXfs") ?? throw new InvalidDataException(); var parent = new XElement(parents.Elements().First());
                parent.Element(S + "alignment")?.ReplaceWith(new XElement(format.Element(S + "alignment") ?? throw new InvalidDataException())); var index = parents.Elements().Count(); parents.Add(parent); parents.SetAttributeValue("count", index + 1);
                format.SetAttributeValue("xfId", index); format.SetAttributeValue("applyAlignment", "0");
            }
            Write(zip, "xl/styles.xml", styles);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "alignment")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void Write(ZipArchive zip, string part, XDocument document) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFileSharingIntentFixture() : SemanticFeatureFixture("file-sharing.ods.xml", "features/file-sharing-expectations.json", ["file-sharing", "file-sharing-other"]) { }

public sealed class SpreadsheetFileSharingIntentTests(SpreadsheetFileSharingIntentFixture fixture) : IClassFixture<SpreadsheetFileSharingIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("file-sharing")]
    [InlineData("file-sharing-other")]
    public Task FileSharingAndBothOriginalSheetsMeetIndependentIntent(string intent) => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, intent)));

    [Theory]
    [InlineData("missing")]
    [InlineData("recommendation")]
    [InlineData("password-missing")]
    [InlineData("password-wrong")]
    [InlineData("password-reversed")]
    [InlineData("identity-missing")]
    [InlineData("identity-wrong")]
    [InlineData("invented-strong-verifier")]
    [InlineData("live-workbook")]
    public Task SchemaValidFileSharingChangesFailTheAffectedIntent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/workbook.xml"; var workbook = SpreadsheetConversionTests.ReadXml(zip, part);
            var sharing = workbook.Root?.Element(S + "fileSharing") ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "missing": sharing.Remove(); break;
                case "recommendation": sharing.SetAttributeValue("readOnlyRecommended", "0"); break;
                case "password-missing": sharing.Attribute("reservationPassword")?.Remove(); break;
                case "password-wrong": sharing.SetAttributeValue("reservationPassword", "DAA6"); break;
                case "password-reversed": sharing.SetAttributeValue("reservationPassword", "A7DA"); break;
                case "identity-missing": sharing.Attribute("userName")?.Remove(); break;
                case "identity-wrong": sharing.SetAttributeValue("userName", "Somebody"); break;
                case "invented-strong-verifier": sharing.SetAttributeValue("algorithmName", "SHA-512"); sharing.SetAttributeValue("hashValue", "AQID"); break;
                case "live-workbook":
                    sharing.SetAttributeValue("readOnlyRecommended", "0");
                    Write("xl/alternate-workbook.xml", workbook); Write("xl/_rels/alternate-workbook.xml.rels", SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels"));
                    var links = SpreadsheetConversionTests.ReadXml(zip, "_rels/.rels");
                    links.Root?.Elements().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).SetAttributeValue("Target", "xl/alternate-workbook.xml"); Write("_rels/.rels", links);
                    var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
                    types.Root?.Add(new XElement(ct + "Override", new XAttribute("PartName", "/xl/alternate-workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"))); Write("[Content_Types].xml", types);
                    workbook = SpreadsheetConversionTests.ReadXml(zip, part); break;
            }
            Write(part, workbook);
            void Write(string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "file-sharing"));
    });

    [Fact]
    public Task EquivalentBooleanAndHexadecimalSpellingsRetainIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/workbook.xml"; var workbook = SpreadsheetConversionTests.ReadXml(zip, part);
            var sharing = workbook.Root?.Element(S + "fileSharing") ?? throw new InvalidDataException();
            sharing.SetAttributeValue("readOnlyRecommended", "true"); sharing.SetAttributeValue("reservationPassword", "daa7");
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); workbook.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "file-sharing"));
    });
}

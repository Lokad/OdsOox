using System.IO.Compression;
using System.Xml.Linq;
using System.Text.Json.Nodes;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetViewportIntentFixture() : SemanticFeatureFixture("viewport.ods.xml", "features/viewport-expectations.json", ["viewport", "viewport-other"]) { }

public sealed class SpreadsheetViewportIntentTests(SpreadsheetViewportIntentFixture fixture) : IClassFixture<SpreadsheetViewportIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("viewport")]
    [InlineData("viewport-other")]
    public Task FirstViewAndBothOriginalSheetsMeetIndependentWindowIntent(string intent) => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, intent)));

    [Theory]
    [InlineData("missing")]
    [InlineData("left")]
    [InlineData("top")]
    [InlineData("right")]
    [InlineData("bottom")]
    [InlineData("active-sheet")]
    [InlineData("first-view")]
    [InlineData("live-workbook")]
    public Task SchemaValidViewportChangesFailTheirIndependentIntent(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/workbook.xml"; var workbook = SpreadsheetConversionTests.ReadXml(zip, part);
            var viewport = workbook.Root?.Element(S + "oleSize") ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "missing": viewport.Remove(); break;
                case "left": viewport.SetAttributeValue("ref", "A2:D4"); break;
                case "top": viewport.SetAttributeValue("ref", "B1:D4"); break;
                case "right": viewport.SetAttributeValue("ref", "B2:E4"); break;
                case "bottom": viewport.SetAttributeValue("ref", "B2:D5"); break;
                case "active-sheet": workbook.Descendants(S + "workbookView").First().SetAttributeValue("activeTab", "0"); break;
                case "first-view":
                    var views = workbook.Root?.Element(S + "bookViews") ?? throw new InvalidDataException(); var reversed = views.Elements().Reverse().ToArray(); views.ReplaceNodes(reversed); break;
                case "live-workbook":
                    viewport.SetAttributeValue("ref", "A1:C3"); Write("xl/alternate-window.xml", workbook);
                    Write("xl/_rels/alternate-window.xml.rels", SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels"));
                    var links = SpreadsheetConversionTests.ReadXml(zip, "_rels/.rels");
                    links.Root?.Elements().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).SetAttributeValue("Target", "xl/alternate-window.xml"); Write("_rels/.rels", links);
                    var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
                    types.Root?.Add(new XElement(ct + "Override", new XAttribute("PartName", "/xl/alternate-window.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"))); Write("[Content_Types].xml", types);
                    workbook = SpreadsheetConversionTests.ReadXml(zip, part); break;
            }
            Write(part, workbook);
            void Write(string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "viewport"));
        Assert.Empty(ContentExpectations.Check(path, expected, "viewport-other"));
    });

    [Fact]
    public Task EquivalentAbsoluteAndLowercaseAddressesRetainWindowIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/workbook.xml"; var workbook = SpreadsheetConversionTests.ReadXml(zip, part);
            workbook.Root?.Element(S + "oleSize")?.SetAttributeValue("ref", "$b$2:$d$4");
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); workbook.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "viewport"));
    });

    [Theory]
    [InlineData("s9", true)]
    [InlineData("$S$9:$s$9", true)]
    [InlineData("ſ9:ſ9", false)]
    public Task NativeAddressAliasesUseAsciiLetters(string reference, bool accepted) => fixture.WithCopyAsync((path, expected) =>
    {
        var intent = JsonNode.Parse(File.ReadAllText(expected)) ?? throw new InvalidDataException();
        var viewport = intent["spreadsheets"]?["viewport"]?["embeddedViewport"] ?? throw new InvalidDataException();
        viewport["first"] = "S9"; viewport["last"] = "S9";
        var temporary = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(temporary, intent.ToJsonString());
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/workbook.xml"; var workbook = SpreadsheetConversionTests.ReadXml(zip, part);
                workbook.Root?.Element(S + "oleSize")?.SetAttributeValue("ref", reference);
                zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); workbook.Save(stream);
            }
            var differences = ContentExpectations.Check(path, temporary, "viewport");
            if (accepted) { Assert.Empty(differences); } else { Assert.Contains("The embedded viewport reference is invalid.", differences); }
        }
        finally { File.Delete(temporary); }
    });
}

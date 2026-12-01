using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SheetDirectionFixture() : SemanticFeatureFixture("sheet-direction.ods.xml", "features/sheet-direction-expectations.json",
    ["LeftNone-content", "LeftNone-direction", "LeftLTR-content", "LeftLTR-direction", "LeftRTL-content", "LeftRTL-direction", "LeftPage-content", "LeftPage-direction", "RightNone-content", "RightNone-direction", "RightLTR-content", "RightLTR-direction", "RightRTL-content", "RightRTL-direction", "RightPage-content", "RightPage-direction", "AliasLeft-content", "AliasLeft-direction", "AliasRight-content", "AliasRight-direction", "NamedRight-content", "NamedRight-direction", "ResetLeft-content", "ResetLeft-direction"]) { }

public sealed class SheetDirectionIntentTests(SheetDirectionFixture fixture) : IClassFixture<SheetDirectionFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static string Expected => Path.Combine(AppContext.BaseDirectory, "fixtures/features/sheet-direction-expectations.json");
    private static IEnumerable<string> Intents(string suffix)
    {
        using var expected = JsonDocument.Parse(File.ReadAllBytes(Expected));
        return expected.RootElement.GetProperty("spreadsheets").EnumerateObject().Select(n => n.Name).Where(n => n.EndsWith(suffix, StringComparison.Ordinal)).ToArray();
    }

    [Theory]
    [InlineData("flag")] [InlineData("missing")] [InlineData("scope")]
    [InlineData("unrelated-view")] [InlineData("live-sheet")] [InlineData("live-workbook")]
    public async Task SchemaValidDirectionsAndLiveBindingsFailDirectionWhileKeepingAllLogicalContent(string mutation)
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput());
        if (mutation is "live-sheet" or "live-workbook")
        {
            XDocument links;
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, true)) { links = Read(zip, "xl/_rels/workbook.xml.rels"); }
            NativeDocumentMutation.RedirectSpreadsheet(bytes, "worksheets/sheet3.xml", "worksheets/live.xml", "worksheet");
            if (mutation == "live-workbook")
            {
                NativeDocumentMutation.RedirectSpreadsheet(bytes, "workbook.xml", "live-workbook.xml", "officeDocument");
                using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true); Write(zip, "xl/_rels/workbook.xml.rels", links);
            }
        }
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var part = mutation is "live-sheet" or "live-workbook" ? "xl/worksheets/live.xml" : "xl/worksheets/sheet3.xml";
            var sheet = Read(zip, part); var views = sheet.Root?.Element(S + "sheetViews") ?? throw new InvalidDataException(); var view = views.Elements(S + "sheetView").Single();
            switch (mutation)
            {
                case "missing": views.Remove(); break;
                case "scope":
                    views.Remove(); var first = Read(zip, "xl/worksheets/sheet1.xml"); InsertViews(first, views); Write(zip, "xl/worksheets/sheet1.xml", first); break;
                case "unrelated-view":
                    var book = Read(zip, "xl/workbook.xml"); var bookViews = book.Root?.Element(S + "bookViews") ?? throw new InvalidDataException(); bookViews.Add(new XElement(bookViews.Elements().Single())); view.SetAttributeValue("workbookViewId", "1"); Write(zip, "xl/workbook.xml", book); break;
                default: view.SetAttributeValue("rightToLeft", "false"); break;
            }
            Write(zip, part, sheet);
            if (part.EndsWith("live.xml", StringComparison.Ordinal)) { Assert.Equal("1", (string?)Read(zip, "xl/worksheets/sheet3.xml").Descendants(S + "sheetView").Single().Attribute("rightToLeft")); }
        }
        await SpreadsheetOutputAssertions.Inspect(bytes.ToArray(), path =>
        {
            foreach (var name in Intents("-content")) { Assert.Empty(ContentExpectations.Check(path, Expected, name)); }
            Assert.NotEmpty(ContentExpectations.Check(path, Expected, "LeftRTL-direction"));
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task TextOrFormulaChangesLeaveEveryDirectionIntentIndependent(bool formula) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = Read(zip, "xl/worksheets/sheet3.xml");
            if (formula) { sheet.Descendants(S + "f").Single().Value = "SUM(A3:C3)"; }
            else { sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "A2").Descendants(S + "t").Single().Value = "changed"; }
            Write(zip, "xl/worksheets/sheet3.xml", sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "LeftRTL-content"));
        foreach (var name in Intents("-direction")) { Assert.Empty(ContentExpectations.Check(path, expected, name)); }
        return Task.CompletedTask;
    });

    [Fact]
    public async Task EquivalentLivePartsExplicitLeftAndBooleanSpellingsPreserveAllIntents()
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput());
        NativeDocumentMutation.RedirectSpreadsheet(bytes, "worksheets/sheet3.xml", "worksheets/live.xml", "worksheet");
        NativeDocumentMutation.RedirectSpreadsheet(bytes, "workbook.xml", "live-workbook.xml", "officeDocument");
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            foreach (var part in zip.Entries.Where(n => n.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal) && n.FullName.EndsWith(".xml", StringComparison.Ordinal)).Select(n => n.FullName).ToArray())
            {
                var sheet = Read(zip, part);
                foreach (var view in sheet.Descendants(S + "sheetView")) { view.SetAttributeValue("rightToLeft", (string?)view.Attribute("rightToLeft") == "1" ? "true" : "false"); }
                if (!sheet.Descendants(S + "sheetView").Any()) { InsertViews(sheet, new XElement(S + "sheetViews", new XElement(S + "sheetView", new XAttribute("workbookViewId", "0"), new XAttribute("rightToLeft", "false")))); }
                Write(zip, part, sheet);
            }
        }
        await SpreadsheetOutputAssertions.Inspect(bytes.ToArray(), path =>
        {
            foreach (var name in Intents("-content").Concat(Intents("-direction"))) { Assert.Empty(ContentExpectations.Check(path, Expected, name)); }
        });
    }

    [Fact]
    public Task CellFontEditsAreOutsideColumnDirectionAndLogicalDataIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var styles = Read(zip, "xl/styles.xml"); styles.Descendants(S + "font").First().Element(S + "name")?.SetAttributeValue("val", "Arial Narrow"); Write(zip, "xl/styles.xml", styles);
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var name in Intents("-content").Concat(Intents("-direction"))) { Assert.Empty(ContentExpectations.Check(path, expected, name)); }
        return Task.CompletedTask;
    });

    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void InsertViews(XDocument sheet, XElement views)
    {
        if (sheet.Root?.Element(S + "sheetViews") is { } current) { current.ReplaceWith(views); }
        else if (sheet.Root?.Element(S + "sheetPr") is { } properties) { properties.AddAfterSelf(views); }
        else { sheet.Root?.AddFirst(views); }
    }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

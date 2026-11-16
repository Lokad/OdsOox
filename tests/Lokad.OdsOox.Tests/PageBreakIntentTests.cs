using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PageBreakFixture() : SemanticFeatureFixture("manual-page-breaks.ods.xml", "features/manual-page-breaks-expectations.json",
    ["Before-content", "Before-breaks", "After-content", "After-breaks", "Edges-content", "Edges-breaks", "Fit-content", "Fit-breaks", "Normal-content", "Normal-breaks"]) { }

public sealed class PageBreakIntentTests(PageBreakFixture fixture) : IClassFixture<PageBreakFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static string Expected => Path.Combine(AppContext.BaseDirectory, "fixtures/features/manual-page-breaks-expectations.json");
    private static readonly string[] Sheets = ["Before", "After", "Edges", "Fit", "Normal"];

    [Theory]
    [InlineData("position")] [InlineData("axis")] [InlineData("manual")] [InlineData("extent")]
    [InlineData("missing")] [InlineData("extra")] [InlineData("live-sheet")] [InlineData("live-workbook")]
    [InlineData("manual-count-missing")] [InlineData("manual-count-short")] [InlineData("manual-count")]
    public async Task SchemaValidBoundaryAndLiveBindingChangesFailOnlyBreakIntent(string mutation)
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput());
        if (mutation is "live-sheet" or "live-workbook")
        {
            XDocument links;
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, true)) { links = Read(zip, "xl/_rels/workbook.xml.rels"); }
            NativeDocumentMutation.RedirectSpreadsheet(bytes, "worksheets/sheet1.xml", "worksheets/live.xml", "worksheet");
            if (mutation == "live-workbook")
            {
                NativeDocumentMutation.RedirectSpreadsheet(bytes, "workbook.xml", "live-workbook.xml", "officeDocument");
                using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true); Write(zip, "xl/_rels/workbook.xml.rels", links);
            }
        }
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var part = mutation is "live-sheet" or "live-workbook" ? "xl/worksheets/live.xml" : "xl/worksheets/sheet1.xml";
            var sheet = Read(zip, part); var rows = sheet.Root?.Element(S + "rowBreaks") ?? throw new InvalidDataException(); var first = rows.Elements(S + "brk").First();
            switch (mutation)
            {
                case "axis":
                    var columns = sheet.Root?.Element(S + "colBreaks") ?? throw new InvalidDataException();
                    var rowPositions = rows.Elements(S + "brk").Select(n => (string?)n.Attribute("id")).ToArray(); var columnPositions = columns.Elements(S + "brk").Select(n => (string?)n.Attribute("id")).ToArray();
                    foreach (var (item, id) in rows.Elements(S + "brk").Zip(columnPositions)) { item.SetAttributeValue("id", id); }
                    foreach (var (item, id) in columns.Elements(S + "brk").Zip(rowPositions)) { item.SetAttributeValue("id", id); }
                    break;
                case "manual": first.SetAttributeValue("man", "0"); break;
                case "extent": first.SetAttributeValue("max", "7"); break;
                case "missing": rows.Remove(); break;
                case "manual-count-missing": rows.Attribute("manualBreakCount")?.Remove(); break;
                case "manual-count-short": rows.SetAttributeValue("manualBreakCount", "1"); break;
                case "manual-count": rows.SetAttributeValue("manualBreakCount", "0"); break;
                case "extra": rows.AddFirst(new XElement(S + "brk", new XAttribute("id", "1"), new XAttribute("min", "0"), new XAttribute("max", "16383"), new XAttribute("man", "1"))); rows.SetAttributeValue("count", "3"); rows.SetAttributeValue("manualBreakCount", "3"); break;
                default: first.SetAttributeValue("id", "1"); break;
            }
            Write(zip, part, sheet);
            if (part.EndsWith("live.xml", StringComparison.Ordinal)) { Assert.Equal("2", (string?)Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "brk").First().Attribute("id")); }
        }
        await SpreadsheetOutputAssertions.Inspect(bytes.ToArray(), path =>
        {
            foreach (var name in Sheets) { Assert.Empty(ContentExpectations.Check(path, Expected, name + "-content")); }
            Assert.NotEmpty(ContentExpectations.Check(path, Expected, "Before-breaks"));
            foreach (var name in Sheets.Skip(1)) { Assert.Empty(ContentExpectations.Check(path, Expected, name + "-breaks")); }
        });
    }

    [Fact]
    public Task ScalarEditsLeaveEveryManualBoundaryIntentIndependent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml"); sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "A1").Descendants(S + "t").Single().Value = "changed"; Write(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "Before-content"));
        foreach (var name in Sheets) { Assert.Empty(ContentExpectations.Check(path, expected, name + "-breaks")); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task EquivalentFlagsAndAnAutomaticBreakRetainBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            foreach (var group in sheet.Root?.Elements().Where(n => n.Name == S + "rowBreaks" || n.Name == S + "colBreaks") ?? [])
            {
                foreach (var item in group.Elements(S + "brk")) { item.SetAttributeValue("man", "true"); item.Attribute("min")?.Remove(); }
            }
            var rows = sheet.Root?.Element(S + "rowBreaks") ?? throw new InvalidDataException();
            rows.Add(new XElement(S + "brk", new XAttribute("id", "1"), new XAttribute("max", "16383"), new XAttribute("man", "false")));
            rows.SetAttributeValue("count", "3");
            Write(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var name in Sheets) { Assert.Empty(ContentExpectations.Check(path, expected, name + "-content")); Assert.Empty(ContentExpectations.Check(path, expected, name + "-breaks")); }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("count-missing")] [InlineData("count-short")] [InlineData("manual-count-excess")]
    public Task EquivalentRedundantCountsDoNotHideOrInventManualBoundaries(string spelling) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml"); var rows = sheet.Root?.Element(S + "rowBreaks") ?? throw new InvalidDataException();
            if (spelling == "count-missing") { rows.Attribute("count")?.Remove(); }
            else { rows.SetAttributeValue(spelling == "count-short" ? "count" : "manualBreakCount", spelling == "count-short" ? "1" : "3"); }
            Write(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var name in Sheets) { Assert.Empty(ContentExpectations.Check(path, expected, name + "-content")); Assert.Empty(ContentExpectations.Check(path, expected, name + "-breaks")); }
        return Task.CompletedTask;
    });

    [Fact]
    public async Task EquivalentLiveRelationshipsPreserveAllFiveSheets()
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput());
        NativeDocumentMutation.RedirectSpreadsheet(bytes, "worksheets/sheet1.xml", "worksheets/live.xml", "worksheet");
        NativeDocumentMutation.RedirectSpreadsheet(bytes, "workbook.xml", "live-workbook.xml", "officeDocument");
        await SpreadsheetOutputAssertions.Inspect(bytes.ToArray(), path =>
        {
            foreach (var name in Sheets) { Assert.Empty(ContentExpectations.Check(path, Expected, name + "-content")); Assert.Empty(ContentExpectations.Check(path, Expected, name + "-breaks")); }
        });
    }

    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

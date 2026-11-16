using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ConditionalDiagonalFixture() : SemanticFeatureFixture("conditional-diagonals.ods.xml", "features/conditional-diagonals-expectations.json", ["content", "formatting"]) { }

public sealed class ConditionalDiagonalTests(ConditionalDiagonalFixture fixture) : IClassFixture<ConditionalDiagonalFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static string Expected => Path.Combine(AppContext.BaseDirectory, "fixtures/features/conditional-diagonals-expectations.json");

    [Theory]
    [InlineData("scope")] [InlineData("rule")] [InlineData("up-flag")] [InlineData("down-flag")]
    [InlineData("paint")] [InlineData("omitted-direction")] [InlineData("missing-paint")]
    [InlineData("base")] [InlineData("target")] [InlineData("live-styles")] [InlineData("live-sheet")]
    public async Task SchemaValidProgramAndGroupedPaintChangesFailOnlyFormatting(string mutation)
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput());
        if (mutation == "live-styles") { NativeDocumentMutation.RedirectSpreadsheet(bytes, "styles.xml", "live-styles.xml", "styles"); }
        if (mutation == "live-sheet") { NativeDocumentMutation.RedirectSpreadsheet(bytes, "worksheets/sheet1.xml", "worksheets/live.xml", "worksheet"); }
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var stylePart = mutation == "live-styles" ? "xl/live-styles.xml" : "xl/styles.xml";
            var sheetPart = mutation == "live-sheet" ? "xl/worksheets/live.xml" : "xl/worksheets/sheet1.xml";
            var styles = Read(zip, stylePart); var sheet = Read(zip, sheetPart);
            var binding = sheet.Descendants(S + "conditionalFormatting").Single(n => (string?)n.Attribute("sqref") == "A1");
            var rule = binding.Element(S + "cfRule") ?? throw new InvalidDataException();
            var dxf = styles.Descendants(S + "dxf").ElementAt((int?)rule.Attribute("dxfId") ?? -1);
            var border = dxf.Element(S + "border") ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "scope": binding.SetAttributeValue("sqref", "D1"); break;
                case "rule": case "live-sheet": rule.SetAttributeValue("operator", "lessThan"); break;
                case "up-flag": border.SetAttributeValue("diagonalUp", "1"); break;
                case "down-flag": border.SetAttributeValue("diagonalDown", "0"); break;
                case "paint": case "live-styles": border.Element(S + "diagonal")?.Element(S + "color")?.SetAttributeValue("rgb", "FFCC2200"); break;
                case "omitted-direction": border.Attribute("diagonalUp")?.Remove(); break;
                case "missing-paint": border.Element(S + "diagonal")?.Remove(); break;
                case "base":
                    var columns = sheet.Descendants(S + "col").ToArray();
                    columns.Single(c => (int?)c.Attribute("min") == 2).SetAttributeValue("style", (string?)columns.Single(c => (int?)c.Attribute("min") == 1).Attribute("style"));
                    sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B3").Attribute("s")?.Remove(); break;
                case "target": rule.SetAttributeValue("dxfId", (string?)sheet.Descendants(S + "conditionalFormatting").Single(n => (string?)n.Attribute("sqref") == "B1").Element(S + "cfRule")?.Attribute("dxfId")); break;
            }
            Write(zip, stylePart, styles); Write(zip, sheetPart, sheet);
        }
        await SpreadsheetOutputAssertions.Inspect(bytes.ToArray(), path =>
        { Assert.Empty(ContentExpectations.Check(path, Expected, "content")); Assert.NotEmpty(ContentExpectations.Check(path, Expected, "formatting")); });
    }

    [Fact]
    public Task ScalarEditsStayIndependentOfTheCompleteConditionalProgram() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml"); foreach (var cell in sheet.Descendants(S + "c")) { cell.Element(S + "v")?.SetValue("-7"); } Write(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "formatting"));
    });

    [Fact]
    public Task EquivalentPartialNativeFlagsAndAnAbsentDisabledPaintRetainBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var styles = Read(zip, "xl/styles.xml"); var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var rule = sheet.Descendants(S + "conditionalFormatting").Single(n => (string?)n.Attribute("sqref") == "A1").Element(S + "cfRule");
            styles.Descendants(S + "dxf").ElementAt((int?)rule?.Attribute("dxfId") ?? -1).Element(S + "border")?.Attribute("diagonalDown")?.Remove();
            foreach (var border in styles.Descendants(S + "dxf").Elements(S + "border"))
            {
                if ((string?)border.Attribute("diagonalUp") == "0" && (string?)border.Attribute("diagonalDown") == "0") { border.Element(S + "diagonal")?.Remove(); }
                foreach (var flag in border.Attributes().Where(a => a.Name.LocalName is "diagonalUp" or "diagonalDown")) { flag.Value = flag.Value == "1" ? "true" : "false"; }
                foreach (var color in border.Descendants(S + "color")) { color.SetAttributeValue("rgb", ((string?)color.Attribute("rgb"))?.ToLowerInvariant()); }
            }
            Write(zip, "xl/styles.xml", styles);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "formatting"));
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task GroupedConditionalDiagonalsRefundEveryAdmissionAndCancellation(bool cancel)
    {
        var source = await FeatureFixtureSource.CreateAsync("conditional-diagonals.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }

    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class UnderlineSheetFixture() : SemanticFeatureFixture("underline-defaults.ods.xml", "features/underline-defaults-expectations.json", ["content", "formatting"]) { }
public sealed class UnderlineTextFixture() : SemanticFeatureFixture("underline-defaults.odt.xml", "features/underline-defaults-expectations.json", ["content", "formatting"]) { }

public sealed class UnderlineIntentTests(UnderlineSheetFixture sheetFixture, UnderlineTextFixture textFixture)
    : IClassFixture<UnderlineSheetFixture>, IClassFixture<UnderlineTextFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S, W = TextDocumentConversionTests.W;
    private static string Expected => Path.Combine(AppContext.BaseDirectory, "fixtures/features/underline-defaults-expectations.json");

    [Theory]
    [InlineData(false, "line")] [InlineData(false, "size")] [InlineData(false, "color")]
    [InlineData(false, "live-main")] [InlineData(false, "live-styles")]
    [InlineData(true, "line")] [InlineData(true, "size")] [InlineData(true, "color")]
    [InlineData(true, "live-main")] [InlineData(true, "fixed-color")]
    public async Task SchemaValidFormattingAndLiveBindingChangesFailOnlyTheirFormattingIntent(bool document, string mutation)
    {
        using var bytes = Copy(document);
        if (mutation == "live-main") { Redirect(bytes, document, document ? "document.xml" : "worksheets/sheet1.xml", "live.xml", document ? "officeDocument" : "worksheet"); }
        if (mutation == "live-styles") { Redirect(bytes, false, "styles.xml", "live-styles.xml", "styles"); }
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var main = document ? "word/" + (mutation == "live-main" ? "live.xml" : "document.xml") : "xl/" + (mutation == "live-main" ? "live.xml" : "worksheets/sheet1.xml");
            var content = Read(zip, main);
            if (document)
            {
                var properties = content.Descendants(W + "r").Single(r => r.Element(W + "t")?.Value == "SINGLE").Element(W + "rPr") ?? throw new InvalidDataException();
                if (mutation == "fixed-color") { properties.Element(W + "u")?.SetAttributeValue(W + "color", "112233"); }
                else if (mutation == "size") { properties.Element(W + "sz")?.SetAttributeValue(W + "val", "26"); }
                else if (mutation == "color") { properties.Element(W + "color")?.SetAttributeValue(W + "val", "ABCDEF"); }
                else { properties.Element(W + "u")?.SetAttributeValue(W + "val", "thick"); }
                Write(zip, main, content);
            }
            else
            {
                var part = "xl/" + (mutation == "live-styles" ? "live-styles.xml" : "styles.xml"); var styles = Read(zip, part);
                var cell = content.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "A1");
                var format = styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt((int?)cell.Attribute("s") ?? 0) ?? throw new InvalidDataException();
                var font = styles.Root?.Element(S + "fonts")?.Elements().ElementAt((int?)format.Attribute("fontId") ?? 0) ?? throw new InvalidDataException();
                if (mutation == "size") { font.Element(S + "sz")?.SetAttributeValue("val", "13"); }
                else if (mutation == "color") { font.Element(S + "color")?.SetAttributeValue("rgb", "FFABCDEF"); }
                else { font.Element(S + "u")?.SetAttributeValue("val", "singleAccounting"); }
                Write(zip, part, styles);
            }
        }
        await Inspect(document, bytes.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expected, "content"));
            var errors = ContentExpectations.Check(path, Expected, "formatting"); Assert.NotEmpty(errors);
            if (mutation == "fixed-color") { Assert.Contains(errors, e => e.Contains("follows its text color", StringComparison.Ordinal)); }
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ChangedOriginalContentLeavesIndependentFontPoliciesUntouched(bool document)
    {
        using var bytes = Copy(document); using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var part = document ? "word/document.xml" : "xl/worksheets/sheet1.xml"; var xml = Read(zip, part); XNamespace n = document ? W : S;
            xml.Descendants(n + "t").Single(t => t.Value == "OUTSIDE").Value = "CHANGED"; Write(zip, part, xml);
        }
        await Inspect(document, bytes.ToArray(), path => { Assert.NotEmpty(ContentExpectations.Check(path, Expected, "content")); Assert.Empty(ContentExpectations.Check(path, Expected, "formatting")); });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task EquivalentLiveStylesAndMainPartsRetainBothIntents(bool document)
    {
        using var bytes = Copy(document); Redirect(bytes, document, "styles.xml", "live-styles.xml", "styles");
        if (!document) { Redirect(bytes, false, "worksheets/sheet1.xml", "live-sheet.xml", "worksheet"); }
        Redirect(bytes, document, document ? "document.xml" : "workbook.xml", "live-main.xml", "officeDocument");
        await Inspect(document, bytes.ToArray(), path => { Assert.Empty(ContentExpectations.Check(path, Expected, "content")); Assert.Empty(ContentExpectations.Check(path, Expected, "formatting")); });
    }

    [Fact]
    public async Task EquivalentEscapedSheetNamesShareTheExistingDecodedWorkbookBinding()
    {
        using var bytes = Copy(false); using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        { var book = Read(zip, "xl/workbook.xml"); book.Descendants(S + "sheet").Single().SetAttributeValue("name", "_x0055_nderlines"); Write(zip, "xl/workbook.xml", book); }
        await Inspect(false, bytes.ToArray(), path => { Assert.Empty(ContentExpectations.Check(path, Expected, "content")); Assert.Empty(ContentExpectations.Check(path, Expected, "formatting")); });
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public async Task UnderlineDefaultsRetainBorrowedOwnershipAtEveryAdmissionAndCancellation(bool document, bool cancel)
    {
        var source = await FeatureFixtureSource.CreateAsync("underline-defaults." + (document ? "odt" : "ods") + ".xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, document ? TextDocumentConversionTests.Convert : SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }

    private MemoryStream Copy(bool document) { var result = new MemoryStream(); result.Write(document ? textFixture.CopyOutput() : sheetFixture.CopyOutput()); result.Position = 0; return result; }
    private static void Redirect(MemoryStream bytes, bool document, string original, string active, string kind)
    { if (document) { NativeDocumentMutation.Redirect(bytes, original, active, kind); } else { NativeDocumentMutation.RedirectSpreadsheet(bytes, original, active, kind); } }
    private static async Task Inspect(bool document, byte[] bytes, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (document ? ".docx" : ".xlsx"));
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); inspect(path); }
        finally { File.Delete(path); }
    }
    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFractionFixture() : SemanticFeatureFixture("fractions.ods.xml", "features/fractions-expectations.json", ["content", "formats", "unit-values", "unit-formats"]) { }

public sealed class SpreadsheetFractionIntentTests(SpreadsheetFractionFixture fixture) : IClassFixture<SpreadsheetFractionFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("denominator")] [InlineData("maximum")] [InlineData("integer")] [InlineData("numerator")]
    [InlineData("padding")] [InlineData("grouping")] [InlineData("literal-slash")] [InlineData("apply")]
    [InlineData("live-style")] [InlineData("live-workbook")]
    public async Task SchemaValidFormatChangesFailIndependentlyOfNumericValues(string mutation)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.CopyOutput());
        if (mutation == "live-style") { NativeDocumentMutation.RedirectSpreadsheet(stream, "styles.xml", "live-styles.xml", "styles"); }
        if (mutation == "live-workbook") { NativeDocumentMutation.RedirectSpreadsheet(stream, "workbook.xml", "live-workbook.xml", "officeDocument"); }
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var part = mutation == "live-style" ? "xl/live-styles.xml" : "xl/styles.xml"; var styles = Read(zip, part); var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var address = mutation switch { "maximum" => "B3", "padding" or "numerator" => "B4", "grouping" => "B7", _ => "B2" };
            var cell = sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address); var format = styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt((int?)cell.Attribute("s") ?? 0) ?? throw new InvalidDataException();
            var id = (string?)format.Attribute("numFmtId"); var picture = styles.Descendants(S + "numFmt").Single(f => (string?)f.Attribute("numFmtId") == id);
            if (mutation == "apply") { format.SetAttributeValue("applyNumberFormat", "0"); }
            else { picture.SetAttributeValue("formatCode", mutation switch { "maximum" => "# ?/#?", "padding" => "# ??/#?", "numerator" => "# 00/??", "grouping" => "0 ?/16", "integer" => "?/8", "literal-slash" => "# ?\"/\"8", _ => "# ?/16" }); }
            Write(zip, part, styles);
        }
        await WithFile(stream.ToArray(), (path, expected) =>
        {
            Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "formats"));
            Assert.Empty(ContentExpectations.Check(path, expected, "unit-values"));
        });
    }

    [Fact]
    public Task ChangedNumericValuesFailWithoutChangingTheirFractionPictures() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var sheet = Read(zip, part); sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "C1").Element(S + "v")?.SetValue("2"); Write(zip, part, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "formats"));
    });

    [Fact]
    public Task CellStyleBindingsCannotReplaceTheDeclaredScopeOrScalarUnit() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet2.xml"; var sheet = Read(zip, part); var cells = sheet.Descendants(S + "c").ToDictionary(c => (string?)c.Attribute("r") ?? ""); cells["A1"].SetAttributeValue("s", (string?)cells["C1"].Attribute("s")); Write(zip, part, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "unit-formats")); Assert.Empty(ContentExpectations.Check(path, expected, "unit-values")); Assert.Empty(ContentExpectations.Check(path, expected, "formats"));
    });

    [Fact]
    public Task NativeEscapedSpaceAndBuiltInFractionIdsHaveEquivalentMeaning() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml"; var styles = Read(zip, part);
            foreach (var format in styles.Descendants(S + "numFmt"))
            {
                var code = (string?)format.Attribute("formatCode") ?? "";
                if (code == "# ?/?")
                {
                    foreach (var xf in styles.Root?.Element(S + "cellXfs")?.Elements().Where(x => (string?)x.Attribute("numFmtId") == (string?)format.Attribute("numFmtId")) ?? []) { xf.SetAttributeValue("numFmtId", "12"); }
                }
                else { format.SetAttributeValue("formatCode", code.Replace(" ", "\\ ", StringComparison.Ordinal)); }
            }
            Write(zip, part, styles);
        }
        Assert.Empty(TargetValidation.Validate(path)); foreach (var intent in new[] { "content", "formats", "unit-values", "unit-formats" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    [Fact]
    public async Task FractionsShareTheExistingStyleAdmissionAndCancellationLifecycle()
    {
        var source = await FeatureFixtureSource.CreateAsync("fractions.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static async Task WithFile(byte[] bytes, Action<string, string> check)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path, Path.Combine(AppContext.BaseDirectory, "fixtures/features/fractions-expectations.json")); }
        finally { File.Delete(path); }
    }
    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output); }
}

using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetProtectionTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("none", false, false)]
    [InlineData("protected", true, false)]
    [InlineData("formula-hidden", false, true)]
    [InlineData("protected formula-hidden", true, true)]
    [InlineData("formula-hidden protected", true, true)]
    [InlineData(" &#x9;protected&#xA;formula-hidden&#xD; ", true, true)]
    [InlineData("protected protected", true, false)]
    [InlineData("formula-hidden formula-hidden", false, true)]
    public async Task CellProtectionRetainsEditingAndFormulaVisibilityIndependently(string value, bool locked, bool formulaHidden)
    {
        using var input = Source("table:protected=\"true\"", Style("P", "", value), "<table:table-cell table:style-name=\"P\" table:formula=\"of:=1+2\" office:value-type=\"float\" office:value=\"3\"/>");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Empty(ProtectionExpectations.Sheet(sheet, true));
        var cell = sheet.Descendants(S + "c").Single();
        Assert.Empty(ProtectionExpectations.Cell(Read(zip, "xl/styles.xml"), sheet, cell, Expected(locked, formulaHidden), "A1"));
        Assert.Equal("1+2", cell.Element(S + "f")?.Value); Assert.Equal("3", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("table:protected=\"false\"", false)]
    [InlineData("table:protected=\"0\"", false)]
    [InlineData("table:protected=\"true\"", true)]
    [InlineData("table:protected=\" &#x9;1&#xA; \"", true)]
    [InlineData("table:protected=\"true\" table:protection-key=\"\"", true)]
    public async Task PasswordFreeSheetsRetainDefaultPermissionsAndCellData(string attributes, bool enabled)
    {
        using var input = Source(attributes, "", "<table:table-cell office:value-type=\"string\" office:string-value=\"Keep source cell\"/>");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Empty(ProtectionExpectations.Sheet(sheet, enabled));
        Assert.Equal("Keep source cell", sheet.Descendants(S + "t").Single().Value);
        Assert.Empty(ProtectionExpectations.Cell(Read(zip, "xl/styles.xml"), sheet, sheet.Descendants(S + "c").Single(), Expected(true, false), "A1"));
    }

    [Fact]
    public async Task NamedStyleProtectionCanBeResetToTheNativeDefault()
    {
        var styles = "<office:styles>" + Style("Unlocked", "", "none") + "</office:styles>";
        var automatic = "<office:automatic-styles>" + Style("Reset", "Unlocked", "protected") + "</office:automatic-styles>";
        using var input = SpreadsheetStyleTests.Package(styles, automatic, "<table:table table:name=\"Sheet\" table:protected=\"true\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"Reset\" office:value-type=\"float\" office:value=\"42\"/></table:table-row></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Empty(ProtectionExpectations.Cell(Read(zip, "xl/styles.xml"), sheet, sheet.Descendants(S + "c").Single(), Expected(true, false), "A1"));
    }

    [Fact]
    public async Task ConditionalProtectionRetainsItsBaseAndNativeOverride()
    {
        var styles = "<office:styles>" + Style("Unlocked", "", "none") + "</office:styles>";
        var automatic = "<office:automatic-styles><style:style style:name=\"Base\" style:family=\"table-cell\"><style:map style:condition=\"cell-content()&gt;1\" style:apply-style-name=\"Unlocked\"/></style:style></office:automatic-styles>";
        using var input = SpreadsheetStyleTests.Package(styles, automatic, "<table:table table:name=\"Sheet\" table:protected=\"true\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"Base\" office:value-type=\"float\" office:value=\"42\"/></table:table-row></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Empty(ProtectionExpectations.Sheet(sheet, true));
        var formats = Read(zip, "xl/styles.xml"); var cell = sheet.Descendants(S + "c").Single();
        Assert.Empty(ProtectionExpectations.Cell(formats, sheet, cell, Expected(true, false), "A1"));
        var rule = sheet.Descendants(S + "cfRule").Single(); var differential = formats.Descendants(S + "dxf").ElementAt((int?)rule.Attribute("dxfId") ?? -1);
        Assert.Equal("0", (string?)differential.Element(S + "protection")?.Attribute("locked"));
        Assert.Equal("0", (string?)differential.Element(S + "protection")?.Attribute("hidden"));
        Assert.Equal("42", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("table:protected=\"true\" table:protection-key=\"AQID\"", "", "password", false)]
    [InlineData("table:protected=\"true\" table:protection-key=\"AQID\" table:protection-key-digest-algorithm=\"urn:unknown\"", "", "password", false)]
    [InlineData("table:protected=\"true\"", "hidden-and-protected", "Hiding all cell content", true)]
    public async Task UnqualifiedPasswordAndWholeCellHidingRequireLossPermission(string attributes, string protection, string message, bool formulaHidden)
    {
        using var input = Source(attributes, Style("P", "", protection.Length == 0 ? "protected" : protection), "<table:table-cell table:style-name=\"P\" office:value-type=\"string\" office:string-value=\"Keep source cell\"/>");
        await RejectThenAllow(input, message, formulaHidden);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("all", false)]
    [InlineData("None", false)]
    [InlineData("none protected", false)]
    [InlineData("hidden-and-protected formula-hidden", false)]
    [InlineData("protected&#xA0;", false)]
    [InlineData("&#xA0;formula-hidden", false)]
    [InlineData("yes", true)]
    [InlineData("True", true)]
    [InlineData("&#xA0;true", true)]
    public async Task MalformedProtectionFailsUnderBothPolicies(string value, bool sheet)
    {
        using var input = Source(sheet ? "table:protected=\"" + value + "\"" : "", sheet ? "" : Style("P", "", value), "<table:table-cell office:value-type=\"float\" office:value=\"1\"/>");
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task LossyWholeCellHidingKeepsTheFormulaCacheAndSupportedProtection()
    {
        using var input = Source("table:protected=\"true\"", Style("P", "", "hidden-and-protected"),
            "<table:table-cell table:style-name=\"P\" table:formula=\"of:=7+8\" office:value-type=\"float\" office:value=\"15\"/>");
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, d => d.Message.Contains("displayed content remains visible", StringComparison.Ordinal)); Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = Read(zip, "xl/worksheets/sheet1.xml"); var cell = sheet.Descendants(S + "c").Single();
        Assert.Equal("7+8", cell.Element(S + "f")?.Value); Assert.Equal("15", cell.Element(S + "v")?.Value);
        Assert.Empty(ProtectionExpectations.Cell(Read(zip, "xl/styles.xml"), sheet, cell, Expected(true, true), "A1"));
    }

    [Theory]
    [InlineData("filters")]
    [InlineData("conditional")]
    [InlineData("validation")]
    public async Task ProtectionComposesWithExistingSheetFeaturesWithoutChangingTheirIntent(string name)
    {
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods");
        var target = Path.ChangeExtension(source, ".xlsx");
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, name + ".ods.xml"), source);
            using (var zip = ZipFile.Open(source, ZipArchiveMode.Update))
            {
                XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
                var content = Read(zip, "content.xml");
                foreach (var sheet in content.Descendants(table + "table")) { sheet.SetAttributeValue(table + "protected", "true"); }
                zip.GetEntry("content.xml")?.Delete(); using var stream = zip.CreateEntry("content.xml").Open(); content.Save(stream);
            }
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            Assert.Empty(ContentExpectations.Check(target, Path.Combine(fixtures, "expectations.json"), name));
            using var native = new ZipArchive(output, ZipArchiveMode.Read, true);
            Assert.Empty(ProtectionExpectations.Sheet(Read(native, "xl/worksheets/sheet1.xml"), true));
        }
        finally { File.Delete(source); File.Delete(target); }
    }

    [Theory]
    [InlineData("ods-sheet-protection")]
    [InlineData("ods-cell-protection")]
    public async Task OriginalProtectionBoundariesAreNowStrictPositiveControls(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods");
        try
        {
            FixturePackaging.Create(Path.Combine(AppContext.BaseDirectory, "fixtures", "features", "boundaries", name + ".ods.xml"), path);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(path));
            using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            Assert.Empty(ProtectionExpectations.Sheet(sheet, name == "ods-sheet-protection"));
            Assert.Contains("Keep source cell", sheet.Descendants(S + "t").Select(n => n.Value));
            if (name == "ods-cell-protection") { Assert.Contains("Protected cell", sheet.Descendants(S + "t").Select(n => n.Value)); }
        }
        finally { File.Delete(path); }
    }

    internal static MemoryStream Source(string attributes, string definitions, string cells) => SpreadsheetStyleTests.Package("",
        "<office:automatic-styles>" + definitions + "</office:automatic-styles>", "<table:table table:name=\"Sheet\" " + attributes + "><table:table-column/><table:table-row>" + cells + "</table:table-row></table:table>");
    private static string Style(string name, string parent, string protection) => "<style:style style:name=\"" + name + "\" style:family=\"table-cell\"" + (parent.Length == 0 ? "" : " style:parent-style-name=\"" + parent + "\"") + "><style:table-cell-properties style:cell-protect=\"" + protection + "\"/></style:style>";
    private static JsonElement Expected(bool locked, bool formulaHidden) => JsonSerializer.SerializeToElement(new { locked, formulaHidden });
    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);

    private static async Task RejectThenAllow(MemoryStream input, string message, bool formulaHidden)
    {
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, d => d.Message.Contains(message, StringComparison.Ordinal)); Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.Empty(ProtectionExpectations.Sheet(sheet, true));
        Assert.Empty(ProtectionExpectations.Cell(Read(zip, "xl/styles.xml"), sheet, sheet.Descendants(S + "c").Single(), Expected(true, formulaHidden), "A1"));
    }
}

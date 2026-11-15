using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetConditionalProtectionTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    public static TheoryData<string, string, bool, bool> Cases
    {
        get
        {
            var values = new[] { ("none", false, false), ("protected", true, false), ("formula-hidden", false, true), ("protected formula-hidden", true, true) };
            var cases = new TheoryData<string, string, bool, bool>();
            foreach (var basis in values)
            { foreach (var target in values) { cases.Add(basis.Item1, target.Item1, target.Item2, target.Item3); } }
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EveryProtectionTransitionRetainsBothConditionalBitsAndTheOriginalFormula(string basis, string target, bool locked, bool formulaHidden)
    {
        using var input = Source(basis, target); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
        Assert.Empty(ProtectionExpectations.Sheet(sheet, true));
        var condition = sheet.Descendants(S + "cfRule").Single(); Assert.Equal("greaterThan", (string?)condition.Attribute("operator")); Assert.Equal("1", condition.Element(S + "formula")?.Value);
        var dxf = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "dxf").ElementAt((int?)condition.Attribute("dxfId") ?? -1);
        Assert.Equal(locked ? "1" : "0", (string?)dxf.Element(S + "protection")?.Attribute("locked"));
        Assert.Equal(formulaHidden ? "1" : "0", (string?)dxf.Element(S + "protection")?.Attribute("hidden"));
        var cell = sheet.Descendants(S + "c").Single(); Assert.Equal("1+2", cell.Element(S + "f")?.Value); Assert.Equal("99", cell.Element(S + "v")?.Value);
    }

    [Fact]
    public async Task SharedRulesRetainExplicitProtectionAcrossInheritedRowBases()
    {
        using var input = RowBasisSource();
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
        var dxfs = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "dxf").ToArray();
        var binding = sheet.Descendants(S + "conditionalFormatting").Single(); Assert.Equal("A1:A3", (string?)binding.Attribute("sqref"));
        var differential = dxfs[(int?)binding.Element(S + "cfRule")?.Attribute("dxfId") ?? -1];
        Assert.Equal("1", (string?)differential.Element(S + "protection")?.Attribute("locked"));
        Assert.Equal("0", (string?)differential.Element(S + "protection")?.Attribute("hidden"));
    }

    [Fact]
    public async Task ConditionalOracleRejectsAnInactiveRowStyle()
    {
        using var input = RowBasisSource(); using var output = await SpreadsheetFormulaTests.Convert(input);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            using var document = System.Text.Json.JsonDocument.Parse("""
                {"conditionalFormatting":{
                  "styles":{"plain":{"size":"10"},"unlocked":{"size":"10","locked":false}},
                  "programs":{"Rule":[{"operator":"greaterThan","first":"1","format":"plain"}]},
                  "sheets":[{"sheet":"Sheet","cells":{"A1":{"type":"number","value":"2"},"A2":{"type":"number","value":"2"},"A3":{"type":"number","value":"2"}},
                    "regions":[{"range":"A1","base":"plain","program":"Rule"},{"range":"A2","base":"unlocked","program":"Rule"},{"range":"B2:XFD2","base":"unlocked"},{"range":"A3","base":"plain","program":"Rule"}]}]}}
                """);
            Assert.Empty(ConditionalExpectations.Check(path, document.RootElement));
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/worksheets/sheet1.xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
                sheet.Descendants(S + "row").Single(r => (string?)r.Attribute("r") == "2").SetAttributeValue("customFormat", "0");
                zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); sheet.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ConditionalExpectations.Check(path, document.RootElement));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ExplicitTargetProtectionSurvivesABaseStyleEdit()
    {
        using var input = Source("protected", "protected"); using var output = await SpreadsheetFormulaTests.Convert(input);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/styles.xml"; var styles = SpreadsheetConversionTests.ReadXml(zip, part);
                var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
                var cell = sheet.Descendants(S + "c").Single(); var formats = styles.Root?.Element(S + "cellXfs") ?? throw new InvalidDataException();
                var format = new XElement(formats.Elements().ElementAt((int?)cell.Attribute("s") ?? 0));
                format.SetAttributeValue("applyProtection", "1"); format.Element(S + "protection")?.Remove();
                format.Add(new XElement(S + "protection", new XAttribute("locked", "0"), new XAttribute("hidden", "0")));
                cell.SetAttributeValue("s", formats.Elements().Count()); formats.Add(format); formats.SetAttributeValue("count", formats.Elements().Count());
                zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete(); using (var sheetStream = zip.CreateEntry("xl/worksheets/sheet1.xml").Open()) { sheet.Save(sheetStream); }
                zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); styles.Save(stream);
            }
            using var document = System.Text.Json.JsonDocument.Parse("""
                {"conditionalFormatting":{
                  "styles":{"plain":{"size":"10"},"unlocked":{"size":"10","locked":false}},
                  "programs":{"Rule":[{"operator":"greaterThan","first":"1","format":"plain"}]},
                  "sheets":[{"sheet":"Sheet","cells":{"A1":{"type":"number","value":"99","formula":"1+2"}},
                    "regions":[{"range":"A1","base":"unlocked","program":"Rule"}]}]}}
                """);
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ConditionalExpectations.Check(path, document.RootElement));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ConditionalProtectionAdmissionAndCancellationRefundTheBorrowedRoot()
    {
        using var input = Source("formula-hidden", "protected");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    private static MemoryStream RowBasisSource()
    {
        var common = "<office:styles><style:style style:name=\"Locked\" style:family=\"table-cell\"><style:table-cell-properties style:cell-protect=\"protected\"/></style:style><style:style style:name=\"Editable\" style:family=\"table-cell\"><style:table-cell-properties style:cell-protect=\"none\"/></style:style></office:styles>";
        var automatic = "<office:automatic-styles><style:style style:name=\"Rule\" style:family=\"table-cell\"><style:map style:condition=\"cell-content()&gt;1\" style:apply-style-name=\"Locked\"/></style:style></office:automatic-styles>";
        var row = "<table:table-row table:default-cell-style-name=\"{0}\"><table:table-cell table:style-name=\"Rule\" office:value-type=\"float\" office:value=\"2\"/></table:table-row>";
        return SpreadsheetStyleTests.Package(common, automatic, "<table:table table:name=\"Sheet\" table:protected=\"true\"><table:table-column/>"
            + row.Replace("{0}", "Locked", StringComparison.Ordinal) + row.Replace("{0}", "Editable", StringComparison.Ordinal) + row.Replace("{0}", "Locked", StringComparison.Ordinal) + "</table:table>");
    }

    internal static MemoryStream Source(string basis, string target) => SpreadsheetStyleTests.Package(
        "<office:styles><style:style style:name=\"Target\" style:family=\"table-cell\"><style:table-cell-properties style:cell-protect=\"" + target + "\"/></style:style></office:styles>",
        "<office:automatic-styles><style:style style:name=\"Base\" style:family=\"table-cell\"><style:table-cell-properties style:cell-protect=\"" + basis + "\"/><style:map style:condition=\"cell-content()&gt;1\" style:apply-style-name=\"Target\"/></style:style></office:automatic-styles>",
        "<table:table table:name=\"Sheet\" table:protected=\"true\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"Base\" table:formula=\"of:=1+2\" office:value-type=\"float\" office:value=\"99\"/></table:table-row></table:table>");
}

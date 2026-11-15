using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetDirectProtectionTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData(false, "none", false, false)]
    [InlineData(false, "protected", true, false)]
    [InlineData(false, "formula-hidden", false, true)]
    [InlineData(false, "protected formula-hidden", true, true)]
    [InlineData(true, "none", false, false)]
    [InlineData(true, "protected", true, false)]
    [InlineData(true, "formula-hidden", false, true)]
    [InlineData(true, "protected formula-hidden", true, true)]
    public async Task ExplicitDefaultDoesNotResetSheetConditionalStyleProtection(bool sheetProtected, string style, bool locked, bool formulaHidden)
    {
        using var absent = Source(sheetProtected, style, ""); using var explicitFalse = Source(sheetProtected, style, "table:protected=\"false\"");
        using var baseline = await SpreadsheetFormulaTests.Convert(absent); using var output = await SpreadsheetFormulaTests.Convert(explicitFalse);
        Assert.Equal(baseline.ToArray(), output.ToArray()); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = Read(zip);
        Assert.Empty(ProtectionExpectations.Sheet(sheet, sheetProtected));
        Assert.Empty(ProtectionExpectations.Cell(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml"), sheet,
            sheet.Descendants(S + "c").First(), JsonSerializer.SerializeToElement(new { locked, formulaHidden }), "A1"));
        CheckCells(sheet);
    }

    [Theory]
    [InlineData("0")]
    [InlineData(" &#x9;false&#xA; ")]
    public async Task ExplicitDefaultBooleanAliasesProduceIdenticalBytes(string value)
    {
        using var absent = Source(true, "none", ""); using var variant = Source(true, "none", "table:protected=\"" + value + "\"");
        using var left = await SpreadsheetFormulaTests.Convert(absent); using var right = await SpreadsheetFormulaTests.Convert(variant);
        Assert.Equal(left.ToArray(), right.ToArray());
    }

    [Theory]
    [InlineData(false, "none", false)]
    [InlineData(false, "protected", true)]
    [InlineData(true, "none", false)]
    [InlineData(true, "protected", true)]
    public async Task IndependentRestrictionRequiresLossEvenWhenTheCurrentSheetAlreadyLocksTheCell(bool sheetProtected, string style, bool locked)
    {
        using var input = Source(sheetProtected, style, "table:protected=\"true\"");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics); Assert.Contains("independent edit restriction", warning.Message, StringComparison.Ordinal);
        Assert.Equal("content.xml", warning.Part); Assert.Equal("Sheet", warning.Sheet); Assert.Equal("A1", warning.Cell); Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = Read(zip);
        Assert.Empty(ProtectionExpectations.Sheet(sheet, sheetProtected));
        Assert.Empty(ProtectionExpectations.Cell(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml"), sheet,
            sheet.Descendants(S + "c").First(), JsonSerializer.SerializeToElement(new { locked, formulaHidden = false }), "A1"));
        CheckCells(sheet);
    }

    [Theory]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("True")]
    [InlineData("2")]
    [InlineData("&#xA0;false")]
    [InlineData("false&#xA0;")]
    public async Task MalformedDirectFlagsFailUnderBothPolicies(string value)
    {
        using var input = Source(true, "none", "table:protected=\"" + value + "\"");
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("A1", error.Diagnostic.Cell); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task ExplicitDefaultAdmissionAndCancellationRefundTheBorrowedRoot()
    {
        using var input = Source(true, "formula-hidden", "table:protected=\"false\"");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    internal static MemoryStream Source(bool sheetProtected, string style, string attributes) => SpreadsheetProtectionTests.Source(
        "table:protected=\"" + (sheetProtected ? "true" : "false") + "\"",
        "<style:style style:name=\"P\" style:family=\"table-cell\"><style:table-cell-properties style:cell-protect=\"" + style + "\"/></style:style>",
        "<table:table-cell table:style-name=\"P\" " + attributes + " table:formula=\"of:=1+2\" office:value-type=\"float\" office:value=\"99\"/><table:table-cell office:value-type=\"string\" office:string-value=\"Keep source cell\"/>");
    private static XDocument Read(ZipArchive zip) => SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
    private static void CheckCells(XDocument sheet)
    {
        var cells = sheet.Descendants(S + "c").ToArray(); Assert.Equal(2, cells.Length);
        Assert.Equal("1+2", cells[0].Element(S + "f")?.Value); Assert.Equal("99", cells[0].Element(S + "v")?.Value);
        Assert.Equal("Keep source cell", cells[1].Element(S + "is")?.Value);
    }
}

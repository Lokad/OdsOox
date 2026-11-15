using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPasswordTests
{
    internal const string Legacy = "http://docs.oasis-open.org/office/ns/table/legacy-hash-excel";
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("true", "2qc=", "secret")]
    [InlineData("true", "30k=", "public")]
    [InlineData("true", "AAA=", "")]
    [InlineData("false", "2qc=", "secret")]
    public async Task LegacyPasswordAndProtectionFlagRemainIndependent(string enabled, string key, string password)
    {
        using var input = Source(enabled, key, "table:protection-key-digest-algorithm=\"" + Legacy + "\"");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
        Assert.Empty(ProtectionExpectations.Sheet(sheet, enabled == "true", password));
        CheckCells(sheet); Assert.Null(SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Root?.Element(S + "workbookProtection"));
    }

    [Theory]
    [InlineData("AAA=", "0000")]
    [InlineData("AAE=", "0001")]
    [InlineData("AP8=", "00FF")]
    [InlineData("AQA=", "0100")]
    [InlineData("//8=", "FFFF")]
    public async Task VerifierRetainsBothBytesIncludingZero(string key, string expected)
    {
        using var input = Source("true", key, "table:protection-key-digest-algorithm=\"" + Legacy + "\"");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expected, (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Root?.Element(S + "sheetProtection")?.Attribute("password"));
    }

    [Fact]
    public async Task Base64XmlWhitespaceDoesNotChangeTheVerifier()
    {
        var algorithm = "table:protection-key-digest-algorithm=\"" + Legacy + "\"";
        using var first = Source("true", "2qc=", algorithm); using var second = Source("true", " &#x9;2&#xA;qc=&#xD; ", algorithm);
        using var left = await SpreadsheetFormulaTests.Convert(first); using var right = await SpreadsheetFormulaTests.Convert(second);
        Assert.Equal(left.ToArray(), right.ToArray());
    }

    [Theory]
    [InlineData("2qc=", "")]
    [InlineData("2qc=", "table:protection-key-digest-algorithm=\"urn:unknown\"")]
    [InlineData("2qc=", "table:protection-key-digest-algorithm=\"http://www.w3.org/2000/09/xmldsig#sha1\"")]
    [InlineData("2qc=", "table:protection-key-digest-algorithm=\"http://www.w3.org/2000/09/xmldsig#sha256\"")]
    [InlineData("5en6G6MezRroT3XKqkdPOmY/BfQ=", "")]
    [InlineData("AQ==", "legacy")]
    [InlineData("AQID", "legacy")]
    [InlineData("not base64", "legacy")]
    [InlineData("2qc=&#xA0;", "legacy")]
    [InlineData(" ", "legacy")]
    [InlineData("2qc=", "second-table")]
    [InlineData("2qc=", "second-extension")]
    [InlineData("2qc=", "second-empty")]
    public async Task UnqualifiedKeysRequireExplicitLossWithoutInventingAVerifier(string key, string attributes)
    {
        attributes = attributes switch
        {
            "legacy" => "table:protection-key-digest-algorithm=\"" + Legacy + "\"",
            "second-table" => "table:protection-key-digest-algorithm=\"" + Legacy + "\" table:protection-key-digest-algorithm-2=\"http://www.w3.org/2000/09/xmldsig#sha1\"",
            "second-extension" => "table:protection-key-digest-algorithm=\"" + Legacy + "\" xmlns:x=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\" x:protection-key-digest-algorithm-2=\"urn:unknown\"",
            "second-empty" => "table:protection-key-digest-algorithm=\"" + Legacy + "\" table:protection-key-digest-algorithm-2=\"\"",
            _ => attributes
        };
        using var input = Source("true", key, attributes);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics); Assert.Contains("password requirement", warning.Message, StringComparison.Ordinal);
        Assert.Equal("content.xml", warning.Part); Assert.Equal("Sheet", warning.Sheet); Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); Assert.Empty(ProtectionExpectations.Sheet(sheet, true)); CheckCells(sheet);
    }

    [Theory]
    [InlineData("")]
    [InlineData("table:protection-key-digest-algorithm=\"urn:unknown\"")]
    [InlineData("table:protection-key-digest-algorithm-2=\"urn:unknown\"")]
    public async Task AnEmptyKeyDoesNotAcquireAPassword(string attributes)
    {
        using var input = Source("true", "", attributes); using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Empty(ProtectionExpectations.Sheet(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"), true));
    }

    [Fact]
    public async Task PasswordAdmissionRefusalAndCancellationRefundTheBorrowedRoot()
    {
        using var input = Source("true", "2qc=", "table:protection-key-digest-algorithm=\"" + Legacy + "\"");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    internal static MemoryStream Source(string enabled, string key, string attributes) => SpreadsheetProtectionTests.Source(
        "table:protected=\"" + enabled + "\" table:protection-key=\"" + key + "\" " + attributes, "",
        "<table:table-cell office:value-type=\"float\" office:value=\"7\"/><table:table-cell table:formula=\"of:=[.A1]*2\" office:value-type=\"float\" office:value=\"99\"/><table:table-cell office:value-type=\"string\" office:string-value=\"Keep source cell\"/>");

    private static void CheckCells(XDocument sheet)
    {
        var cells = sheet.Descendants(S + "c").ToArray(); Assert.Equal(3, cells.Length);
        Assert.Equal("7", cells[0].Element(S + "v")?.Value); Assert.Equal("A1*2", cells[1].Element(S + "f")?.Value);
        Assert.Equal("99", cells[1].Element(S + "v")?.Value); Assert.Equal("Keep source cell", cells[2].Element(S + "is")?.Value);
    }
}

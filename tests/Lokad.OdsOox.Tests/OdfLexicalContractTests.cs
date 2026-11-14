using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class OdfLexicalContractTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("true", true, false)]
    [InlineData("1", true, false)]
    [InlineData("false", false, false)]
    [InlineData("0", false, false)]
    [InlineData(" true ", true, true)]
    [InlineData("\t0\r\n", false, true)]
    [InlineData("TRUE", null, false)]
    [InlineData("yes", null, false)]
    [InlineData("", null, false)]
    [InlineData("t rue", null, false)]
    public async Task BooleanWhitespaceAndMissingValuesFollowTheSourceProperty(string? source, bool? parsed, bool padded)
    {
        using var style = SpreadsheetStyleTests.Package("", "<office:automatic-styles><style:style style:name=\"Test\" style:family=\"table-cell\"><style:table-cell-properties"
            + Attribute("style:shrink-to-fit", source) + "/></style:style></office:automatic-styles>", Sheet("table:style-name=\"Test\" office:value-type=\"string\" office:string-value=\"x\""));
        var styleFailure = source is not null && (parsed is null || padded) ? ConversionFailure.InvalidInput : (ConversionFailure?)null;
        await Inspect(style, false, styleFailure, zip =>
        {
            var alignment = CellFormat(zip, Read(zip, "xl/styles.xml")).Element(S + "alignment");
            Assert.Equal(parsed == true ? "1" : "0", (string?)alignment?.Attribute("shrinkToFit"));
        });

        using var cell = SpreadsheetStyleTests.Package("", "", Sheet("office:value-type=\"boolean\"" + Attribute("office:boolean-value", source)));
        await Inspect(cell, false, parsed is null ? ConversionFailure.InvalidInput : null, zip =>
        {
            Assert.Equal(parsed == true ? "1" : "0", Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v").Single().Value);
        });

        using var field = TextDocumentConversionTests.Package("<text:p><text:page-number" + Attribute("text:fixed", source) + ">7</text:page-number></text:p>", "", "");
        await Inspect(field, true, source is not null && parsed is null ? ConversionFailure.InvalidInput : null, zip =>
        {
            var native = Read(zip, "word/document.xml").Descendants(W + "fldChar").Single(field => (string?)field.Attribute(W + "fldCharType") == "begin");
            Assert.Equal(parsed == true ? "1" : null, (string?)native.Attribute(W + "fldLock"));
            Assert.Equal("7", string.Concat(Read(zip, "word/document.xml").Descendants(W + "t").Select(text => text.Value)));
        });
    }

    [Theory]
    [InlineData("#aBcD09", "ABCD09")]
    [InlineData("#000000", "000000")]
    [InlineData("#FFFFFF", "FFFFFF")]
    [InlineData("#abc", null)]
    [InlineData("#abcd12ff", null)]
    [InlineData(" #123456 ", null)]
    [InlineData("#GG1234", null)]
    [InlineData("red", null)]
    public async Task RgbTokensRemainExactAndNativeAlphaIsFamilySpecific(string source, string? rgb)
    {
        var properties = "<style:text-properties" + Attribute("fo:color", source) + "/>";
        using var sheet = SpreadsheetStyleTests.Package("", "<office:automatic-styles><style:style style:name=\"Test\" style:family=\"table-cell\">"
            + properties + "</style:style></office:automatic-styles>", Sheet("table:style-name=\"Test\" office:value-type=\"string\" office:string-value=\"x\""));
        await Inspect(sheet, false, rgb is null ? ConversionFailure.InvalidInput : null, zip =>
        {
            var styles = Read(zip, "xl/styles.xml");
            var format = CellFormat(zip, styles);
            var font = styles.Descendants(S + "fonts").Single().Elements().ElementAt((int?)format.Attribute("fontId") ?? 0);
            Assert.Equal("FF" + rgb, (string?)font.Element(S + "color")?.Attribute("rgb"));
        });

        using var document = TextDocumentConversionTests.Package("<text:p text:style-name=\"Test\">x</text:p>",
            "<style:style style:name=\"Test\" style:family=\"paragraph\">" + properties + "</style:style>", "");
        await Inspect(document, true, rgb is null ? ConversionFailure.InvalidInput : null, zip =>
            Assert.Equal(rgb, (string?)Read(zip, "word/document.xml").Descendants(W + "color").Single().Attribute(W + "val")));
    }

    [Theory]
    [InlineData("1in", "72", "1440", null, null)]
    [InlineData("2.54cm", "72", "1440", null, null)]
    [InlineData("25.4mm", "72", "1440", null, null)]
    [InlineData("6pc", "72", "1440", null, null)]
    [InlineData("72pt", "72", "1440", null, null)]
    [InlineData("+.5pt", "0.5", "10", null, null)]
    [InlineData("0.025pt", "0.025", "1", null, null)]
    [InlineData(" 1in ", "72", null, null, ConversionFailure.UnsupportedContent)]
    [InlineData("1 pt", null, null, ConversionFailure.InvalidInput, ConversionFailure.InvalidInput)]
    [InlineData("-1pt", null, "-20", ConversionFailure.InvalidInput, null)]
    [InlineData("1e2pt", null, null, ConversionFailure.InvalidInput, ConversionFailure.InvalidInput)]
    [InlineData("1,5pt", null, null, ConversionFailure.InvalidInput, ConversionFailure.InvalidInput)]
    [InlineData("1px", null, null, ConversionFailure.UnsupportedContent, ConversionFailure.UnsupportedContent)]
    [InlineData("1", null, null, ConversionFailure.UnsupportedContent, ConversionFailure.InvalidInput)]
    [InlineData("409pt", "409", "8180", null, null)]
    [InlineData("409.0001pt", null, "8180", ConversionFailure.UnsupportedInput, null)]
    public async Task PhysicalUnitsKeepFamilyBoundsWhitespaceAndNativeRounding(string source, string? points, string? twips,
        ConversionFailure? spreadsheetFailure, ConversionFailure? documentFailure)
    {
        using var sheet = SpreadsheetStyleTests.Package("", "<office:automatic-styles><style:style style:name=\"Height\" style:family=\"table-row\"><style:table-row-properties"
            + Attribute("style:row-height", source) + "/></style:style></office:automatic-styles>",
            "<table:table table:name=\"Grid\"><table:table-row table:style-name=\"Height\"><table:table-cell/></table:table-row></table:table>");
        await Inspect(sheet, false, spreadsheetFailure, zip =>
            Assert.Equal(points, (string?)Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "row").Single().Attribute("ht")));

        using var document = TextDocumentConversionTests.Package("<text:p text:style-name=\"Test\">x</text:p>",
            "<style:style style:name=\"Test\" style:family=\"paragraph\"><style:paragraph-properties" + Attribute("fo:margin-left", source) + "/></style:style>", "");
        await Inspect(document, true, documentFailure, zip =>
            Assert.Equal(twips, (string?)Read(zip, "word/document.xml").Descendants(W + "ind").Single().Attribute(W + "left")));
    }

    private static string Sheet(string cellAttributes) => "<table:table table:name=\"Grid\"><table:table-row><table:table-cell "
        + cellAttributes + "/></table:table-row></table:table>";

    // XAttribute preserves tabs/newlines as character references rather than XML attribute spaces.
    private static string Attribute(string name, string? value) => value is null ? "" : " " + name + new XAttribute("v", value).ToString()[1..];
    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);

    private static XElement CellFormat(ZipArchive zip, XDocument styles)
    {
        var cell = Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").Single();
        return styles.Descendants(S + "cellXfs").Single().Elements().ElementAt((int?)cell.Attribute("s") ?? 0);
    }

    private static async Task Inspect(MemoryStream input, bool document, ConversionFailure? failure, Action<ZipArchive> inspect)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Task Convert() => document
            ? TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None)
            : SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        if (failure is { } expected)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(Convert);
            Assert.Equal(expected, error.Failure);
            Assert.Same(error.Diagnostic, Assert.Single(sink.Diagnostics));
            Assert.Equal(ConversionDiagnosticSeverity.Error, error.Diagnostic.Severity);
        }
        else
        {
            await Convert();
            Assert.Empty(sink.Diagnostics);
            output.Position = 0;
            using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true)) { inspect(zip); }
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (document ? ".docx" : ".xlsx"));
            try
            {
                await File.WriteAllBytesAsync(path, output.ToArray());
                Assert.Empty(TargetValidation.Validate(path));
            }
            finally { File.Delete(path); }
        }
        Assert.Equal(0, budget.Current);
        Assert.True(input.CanRead);
        Assert.True(output.CanWrite);
    }
}

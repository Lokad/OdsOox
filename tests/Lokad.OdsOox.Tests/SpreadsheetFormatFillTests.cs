using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFormatFillTests
{
    private static readonly XNamespace X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Decimal = "<number:number number:decimal-places=\"2\"/>";

    [Theory]
    [InlineData("number", "<number:fill-character>-</number:fill-character>" + Decimal, "*-0.00")]
    [InlineData("number", Decimal + "<number:fill-character>.</number:fill-character>", "0.00*.")]
    [InlineData("number", "<number:fill-character>*</number:fill-character><number:fraction number:denominator-value=\"16\"/>", "**?/16")]
    [InlineData("currency", "<number:currency-symbol>$</number:currency-symbol><number:fill-character> </number:fill-character>" + Decimal, "\"$\"* 0.00")]
    [InlineData("percentage", Decimal + "<number:text>%</number:text><number:fill-character>_</number:fill-character>", "0.00%*_")]
    [InlineData("date", "<number:year number:style=\"long\"/><number:fill-character>·</number:fill-character>", "yyyy*·")]
    [InlineData("time", "<number:hours number:style=\"long\"/><number:fill-character>-</number:fill-character><number:minutes number:style=\"long\"/>", "hh*-mm")]
    [InlineData("text", "<number:text-content/><number:fill-character>.</number:fill-character>", "@*.")]
    public async Task FillCharacterPreservesThePictureAndItsLiveFormula(string kind, string fields, string expected)
    {
        using var source = Source(kind, fields);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var result = new MemoryStream(await SpreadsheetFractionTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(result);
        var cell = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(X + "c").Single();
        Assert.Equal(expected, SpreadsheetFractionTests.Code(zip, cell));
        Assert.Equal("45351", cell.Element(X + "v")?.Value);
        Assert.Equal("45350+1", cell.Element(X + "f")?.Value);
    }

    [Theory]
    [InlineData("<number:fill-character/>", Decimal, "0.00")]
    [InlineData("<number:fill-character>..</number:fill-character>", Decimal, "0.00")]
    [InlineData("<number:fill-character>🟊</number:fill-character>", Decimal, "0.00")]
    [InlineData("<number:fill-character>&#xA;</number:fill-character>", Decimal, "0.00")]
    [InlineData("<number:fill-character>*</number:fill-character>", "<number:number/>", "General")]
    [InlineData("<number:fill-character>*</number:fill-character>", "<number:text>Both</number:text>", "\"Both\"")]
    [InlineData("<number:fill-character>-</number:fill-character>", Decimal + "<number:fill-character>.</number:fill-character>", "*-0.00")]
    public async Task UnsupportedFillShapeRequiresLossPermission(string fill, string fields, string expected)
    {
        using var strict = Source("number", fill + fields);
        var refusal = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFractionTests.Convert(strict, UnsupportedContentHandling.Strict, new()));
        Assert.Equal(ConversionFailure.UnsupportedContent, refusal.Failure);
        Assert.Contains("This fill is omitted", refusal.Diagnostic.Message, StringComparison.Ordinal);

        using var lossy = Source("number", fill + fields);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var result = new MemoryStream(await SpreadsheetFractionTests.Convert(lossy, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(refusal.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(result);
        var cell = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(X + "c").Single();
        Assert.Equal(expected, SpreadsheetFractionTests.Code(zip, cell));
        Assert.Equal("45351", cell.Element(X + "v")?.Value);
        Assert.Equal("45350+1", cell.Element(X + "f")?.Value);
    }

    private static MemoryStream Source(string kind, string fields)
        => SpreadsheetStyleTests.Package("", $"""
            <office:automatic-styles>
              <number:{kind}-style style:name="N">{fields}</number:{kind}-style>
              <style:style style:name="C" style:family="table-cell" style:data-style-name="N"/>
            </office:automatic-styles>
            """, """
            <table:table table:name="Fill"><table:table-row>
              <table:table-cell table:style-name="C" office:value-type="float" office:value="45351" table:formula="of:=45350+1"/>
            </table:table-row></table:table>
            """);
}

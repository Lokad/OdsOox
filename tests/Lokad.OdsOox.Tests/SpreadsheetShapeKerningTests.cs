using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetShapeKerningTests
{
    [Fact]
    public async Task ShapeRunsKeepTheInheritedKerningPolicyAcrossLocalResets()
    {
        using var source = SpreadsheetStyleTests.Package("""
            <office:styles xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
              <style:default-style style:family="graphic">
                <style:graphic-properties draw:fill="none" draw:stroke="none" fo:wrap-option="wrap"/>
                <style:text-properties style:letter-kerning="true"/>
              </style:default-style>
              <style:style style:name="Reset" style:family="text">
                <style:text-properties style:letter-kerning="false"/>
              </style:style>
              <style:style style:name="Paragraph" style:family="paragraph">
                <style:text-properties style:letter-kerning="0"/>
              </style:style>
            </office:styles>
            """, "", """
            <table:table table:name="Shapes" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
              <table:shapes><draw:frame svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
                <draw:text-box>
                  <text:p>AV<text:span text:style-name="Reset">To</text:span>Wa</text:p>
                  <text:p text:style-name="Paragraph">AV</text:p>
                </draw:text-box>
              </draw:frame></table:shapes>
              <table:table-row/>
            </table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var a = SpreadsheetImageTests.A;
        var runs = xml.Descendants(a + "r").Select(r =>
            (r.Element(a + "t")?.Value, (string?)r.Element(a + "rPr")?.Attribute("kern")));
        Assert.Equal([("AV", "100"), ("To", "400000"), ("Wa", "100"), ("AV", "400000")], runs);
    }

    [Fact]
    public async Task KerningOnWorksheetCellSpansKeepsTheTextAndRequiresLossPermission()
    {
        using var source = SpreadsheetStyleTests.Package("""
            <office:styles><style:style style:name="Kern" style:family="text">
              <style:text-properties style:letter-kerning="true"/>
            </style:style></office:styles>
            """, "", """
            <table:table table:name="Cells"><table:table-row><table:table-cell office:value-type="string">
              <text:p><text:span text:style-name="Kern">To</text:span></text:p>
            </table:table-cell></table:table-row></table:table>
            """);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("Pair kerning in worksheet cells", Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Contains("To", SpreadsheetPrintTests.Sheet(zip).Value);
    }
}

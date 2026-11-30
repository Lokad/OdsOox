using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetShapeFontMetricsTests
{
    [Theory]
    [InlineData("false", false)] [InlineData("0", true)]
    public async Task ExplicitFontMetricsMatchOrdinaryAutomaticLineHeight(string value, bool paragraph)
    {
        using var implicitSource = Shape(null, paragraph);
        using var explicitSource = Shape(value, paragraph);
        using var expected = await SpreadsheetFormulaTests.Convert(implicitSource);
        using var output = await SpreadsheetFormulaTests.Convert(explicitSource);
        Assert.Equal(expected.ToArray(), output.ToArray());
    }

    [Fact]
    public async Task FontIndependentHeightRequiresLossPermissionAndKeepsTheStyledText()
    {
        using var source = Shape("true", false);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("Font-independent", Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var a = SpreadsheetImageTests.A;
        Assert.Equal(["A", "B", "C"], xml.Descendants(a + "t").Select(t => t.Value));
        Assert.Equal(["1200", "3400", "1200"], xml.Descendants(a + "r").Select(r => (string?)r.Element(a + "rPr")?.Attribute("sz")));
        Assert.Equal(2, xml.Descendants(a + "br").Count());
    }

    [Fact]
    public async Task AnInvalidSelectorFailsEvenWithLossPermission()
    {
        using var source = Shape("yes", false);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Shape(string? selector, bool paragraph)
    {
        var property = selector is null ? "" : $"""<style:paragraph-properties style:font-independent-line-spacing="{selector}"/>""";
        return SpreadsheetStyleTests.Package($"""
            <office:styles xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
              <style:default-style style:family="graphic">
                <style:graphic-properties draw:fill="none" draw:stroke="none" fo:wrap-option="wrap"/>
                {(!paragraph ? property : "")}
                <style:text-properties fo:font-size="12pt"/>
              </style:default-style>
              <style:style style:name="Layout" style:family="paragraph">{(paragraph ? property : "")}</style:style>
              <style:style style:name="Tall" style:family="text"><style:text-properties fo:font-size="34pt"/></style:style>
            </office:styles>
            """, "", """
            <table:table table:name="Metrics" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
              <table:shapes><draw:frame svg:x="1in" svg:y="1in" svg:width="4in" svg:height="2in">
                <draw:text-box><text:p text:style-name="Layout">A<text:line-break/><text:span text:style-name="Tall">B</text:span><text:line-break/>C</text:p></draw:text-box>
              </draw:frame></table:shapes>
              <table:table-row/>
            </table:table>
            """);
    }
}

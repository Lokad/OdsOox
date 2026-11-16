using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DiagonalBorderTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("0.75pt solid", "thin")] [InlineData("1.5pt solid", "medium")]
    [InlineData("2.25pt solid", "thick")] [InlineData("0.75pt dotted", "dotted")]
    [InlineData("1.5pt dashed", "mediumDashed")] [InlineData("2.25pt double", "double")]
    public async Task EqualDiagonalsShareTheExistingBorderParserAndNativePaint(string border, string expected)
    {
        using var input = Source("style:diagonal-bl-tr=\"" + border + " #123456\" style:diagonal-tl-br=\"" + border + " #123456\"", "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Check(path, expected + ":FF123456", expected + ":FF123456"));
    }

    [Fact]
    public async Task DefaultAndNamedInheritanceKeepAnExplicitResetIndependentOfTheOtherDirection()
    {
        var common = "<office:styles><style:default-style style:family=\"table-cell\"><style:table-cell-properties style:diagonal-bl-tr=\"0.75pt solid #123456\"/></style:default-style>"
            + SpreadsheetConditionalTests.Style("Parent", "<style:table-cell-properties style:diagonal-tl-br=\"0.75pt solid #123456\"/>")
            + "<style:style style:name=\"Child\" style:family=\"table-cell\" style:parent-style-name=\"Parent\"><style:table-cell-properties style:diagonal-bl-tr=\"none\"/></style:style></office:styles>";
        using var input = SpreadsheetStyleTests.Package(common, "", Table("Child"));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Check(path, "none", "thin:FF123456"));
    }

    [Theory]
    [InlineData("0.75pt solid #0044cc")] [InlineData("1.5pt solid #cc2200")]
    public async Task DifferentResolvedDiagonalPaintsRequireLossWithoutInventingTheSecondPaint(string up)
    {
        using var input = Source("style:diagonal-tl-br=\"0.75pt solid #cc2200\"", "<office:styles><style:default-style style:family=\"table-cell\"><style:table-cell-properties style:diagonal-bl-tr=\"" + up + "\"/></style:default-style></office:styles>");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.All(sink.Diagnostics, d => Assert.Contains("Different diagonal border", d.Message)); Assert.Equal(0, budget.Current);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Check(path, "none", "thin:FFCC2200"));
    }

    [Theory]
    [InlineData("0.75pt solid #gg0000", ConversionFailure.InvalidInput)]
    [InlineData("0.75pt 1.5pt #123456", ConversionFailure.InvalidInput)]
    [InlineData("0.75pt #123456 #654321", ConversionFailure.InvalidInput)]
    [InlineData("410pt solid #123456", ConversionFailure.UnsupportedInput)]
    public async Task MalformedOrOutOfRangeUnusedDiagonalsFailUnderEitherPolicy(string border, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("style:diagonal-bl-tr=\"" + border + "\"", ""); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
            {
                var xml = SpreadsheetConversionTests.ReadXml(zip, "content.xml"); xml.Descendants(XName.Get("table-cell", "urn:oasis:names:tc:opendocument:xmlns:table:1.0")).Single().Attribute(XName.Get("style-name", "urn:oasis:names:tc:opendocument:xmlns:table:1.0"))?.Remove();
                zip.GetEntry("content.xml")?.Delete(); using var target = zip.CreateEntry("content.xml").Open(); xml.Save(target);
            }
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(failure, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task NamespaceAliasesXmlWhitespaceAndEquivalentBorderUnitsGiveIdenticalOutput()
    {
        using var first = Source("style:diagonal-bl-tr=\"0.75pt solid #123456\" style:diagonal-tl-br=\"none\" fo:border=\"none\"", "");
        using var second = Source("xmlns:d=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" d:diagonal-tl-br=\" none \" d:diagonal-bl-tr=\" 0.0625pc solid #123456 \" fo:border=\" none \"", "");
        using var a = await SpreadsheetFormulaTests.Convert(first); using var b = await SpreadsheetFormulaTests.Convert(second); Assert.Equal(a.ToArray(), b.ToArray());
    }

    [Theory]
    [InlineData("0.75pt solid #0044cc")] [InlineData("1.5pt solid #cc2200")]
    public async Task ConflictingConditionalDiagonalsRequireLossAndKeepOtherEffects(string value)
    {
        var common = "<office:styles>" + SpreadsheetConditionalTests.Style("Target", "<style:table-cell-properties style:diagonal-bl-tr=\"" + value + "\" fo:background-color=\"#00ff00\"/>") + "</office:styles>";
        var automatic = "<office:automatic-styles>" + SpreadsheetConditionalTests.Style("P", "<style:table-cell-properties style:diagonal-tl-br=\"0.75pt solid #cc2200\"/>" + SpreadsheetConditionalTests.Map("cell-content()>0", "Target")) + "</office:automatic-styles>";
        using var input = SpreadsheetStyleTests.Package(common, automatic, Table("P"));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.All(sink.Diagnostics, d => Assert.Contains("Different diagonal border", d.Message)); Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Check(path, "none", "thin:FFCC2200"); using var zip = ZipFile.OpenRead(path); var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
            var border = Assert.Single(styles.Descendants(S + "dxf")).Element(S + "border");
            Assert.Equal("0", (string?)border?.Attribute("diagonalUp")); Assert.Equal("1", (string?)border?.Attribute("diagonalDown"));
            Assert.Equal("FFCC2200", (string?)border?.Element(S + "diagonal")?.Element(S + "color")?.Attribute("rgb"));
            Assert.Equal("FF00FF00", (string?)styles.Descendants(S + "dxf").Single().Descendants(S + "fgColor").Single().Attribute("rgb"));
        });
    }

    [Fact]
    public async Task ConditionalDirectionResetRetainsTheOtherDirectionThroughACompleteNativeGroup()
    {
        var common = "<office:styles>" + SpreadsheetConditionalTests.Style("Target", "<style:table-cell-properties style:diagonal-bl-tr=\"none\"/>") + "</office:styles>";
        var automatic = "<office:automatic-styles>" + SpreadsheetConditionalTests.Style("P", "<style:table-cell-properties style:diagonal-bl-tr=\"0.75pt solid #123456\" style:diagonal-tl-br=\"0.75pt solid #123456\"/>" + SpreadsheetConditionalTests.Map("cell-content()>0", "Target")) + "</office:automatic-styles>";
        using var input = SpreadsheetStyleTests.Package(common, automatic, Table("P")); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            using var zip = ZipFile.OpenRead(path); var border = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "dxf")).Element(S + "border");
            Assert.Equal("0", (string?)border?.Attribute("diagonalUp")); Assert.Equal("1", (string?)border?.Attribute("diagonalDown"));
            Assert.Equal("FF123456", (string?)border?.Element(S + "diagonal")?.Element(S + "color")?.Attribute("rgb"));
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task PartialConditionalDirectionsUseEachEffectiveColumnBase(bool rowDefault)
    {
        var common = "<office:styles>" + SpreadsheetConditionalTests.Style("Red", "<style:table-cell-properties style:diagonal-tl-br=\"0.75pt solid #cc2200\"/>")
            + SpreadsheetConditionalTests.Style("Blue", "<style:table-cell-properties style:diagonal-tl-br=\"0.75pt solid #0044cc\"/>")
            + SpreadsheetConditionalTests.Style("Target", "<style:table-cell-properties style:diagonal-bl-tr=\"none\"/>") + "</office:styles>";
        var automatic = "<office:automatic-styles>" + SpreadsheetConditionalTests.Style("Guard", SpreadsheetConditionalTests.Map("cell-content()>0", "Target")) + "</office:automatic-styles>";
        var table = "<table:table table:name=\"Diagonals\"><table:table-column table:default-cell-style-name=\"Red\"/><table:table-column table:default-cell-style-name=\"Blue\"/><table:table-row "
            + (rowDefault ? "table:default-cell-style-name=\"Guard\"" : "") + "><table:table-cell " + (rowDefault ? "" : "table:style-name=\"Guard\"") + " table:number-columns-repeated=\"2\" office:value-type=\"float\" office:value=\"7\"/></table:table-row></table:table>";
        using var input = SpreadsheetStyleTests.Package(common, automatic, table); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            using var zip = ZipFile.OpenRead(path); var borders = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "dxf").Elements(S + "border").ToArray();
            Assert.Contains(borders, b => (string?)b.Element(S + "diagonal")?.Element(S + "color")?.Attribute("rgb") == "FFCC2200");
            Assert.Contains(borders, b => (string?)b.Element(S + "diagonal")?.Element(S + "color")?.Attribute("rgb") == "FF0044CC");
            Assert.All(borders, b => Assert.Equal("0", (string?)b.Attribute("diagonalUp")));
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AdmissionAndCancellationRefundAllDiagonalState(bool cancel)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("diagonal-borders.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task IndependentDoubleLineWidthsRequireLossWhileRetainingTheDeclaredNativeDouble()
    {
        using var input = Source("style:diagonal-bl-tr=\"2.25pt double #123456\" style:diagonal-bl-tr-widths=\"0.75pt 0.75pt 0.75pt\"", "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("diagonal-bl-tr-widths", Assert.Single(sink.Diagnostics).Message); Assert.Equal(0, budget.Current);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Check(path, "double:FF123456", "none"));
    }

    [Fact]
    public async Task FixedDiagonalsComposeWithSupportedConditionalEffectsWithoutBecomingConditionalDeclarations()
    {
        var common = "<office:styles>" + SpreadsheetConditionalTests.Style("Green", "<style:table-cell-properties fo:background-color=\"#00ff00\"/>") + "</office:styles>";
        var automatic = "<office:automatic-styles>" + SpreadsheetConditionalTests.Style("P", "<style:table-cell-properties style:diagonal-bl-tr=\"0.75pt solid #123456\"/>" + SpreadsheetConditionalTests.Map("cell-content()>0", "Green")) + "</office:automatic-styles>";
        using var input = SpreadsheetStyleTests.Package(common, automatic, Table("P")); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Check(path, "thin:FF123456", "none"); using var zip = ZipFile.OpenRead(path); var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
            Assert.Null(Assert.Single(styles.Descendants(S + "dxf")).Element(S + "border"));
            Assert.Equal("FF00FF00", (string?)styles.Descendants(S + "dxf").Single().Descendants(S + "fgColor").Single().Attribute("rgb"));
        });
    }

    private static MemoryStream Source(string properties, string common) => SpreadsheetStyleTests.Package(common,
        "<office:automatic-styles>" + SpreadsheetConditionalTests.Style("P", "<style:table-cell-properties " + properties + "/>") + "</office:automatic-styles>", Table("P"));
    private static string Table(string style) => "<table:table table:name=\"Diagonals\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"" + style + "\" office:value-type=\"float\" office:value=\"7\"/></table:table-row></table:table>";
    private static void Check(string path, string up, string down)
    {
        var intent = JsonSerializer.SerializeToElement(new { sheet = "Diagonals", cellBorders = new Dictionary<string, object> { ["A1"] = new { diagonalUp = up, diagonalDown = down } } });
        Assert.Empty(CellBorderExpectations.Check(path, intent));
    }
}

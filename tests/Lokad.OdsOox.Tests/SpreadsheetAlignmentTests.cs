using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SpreadsheetOutputAssertions;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAlignmentTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("fix", "left", "float", "left")]
    [InlineData("fix", "right", "string", "right")]
    [InlineData("fix", "center", "boolean", "center")]
    [InlineData("fix", "justify", "string", "justify")]
    [InlineData("value-type", "center", "string", "left")]
    [InlineData("value-type", "left", "float", "right")]
    [InlineData("value-type", "left", "boolean", "right")]
    [InlineData("value-type", "right", "percentage", "right")]
    [InlineData("value-type", "center", "date", "right")]
    [InlineData("value-type", "center", "time", "right")]
    public async Task TheSelectorAndScalarTypeDetermineAlignment(string selector, string horizontal, string type, string expected)
    {
        using var source = Source(selector, horizontal, type, ""); using var output = await SpreadsheetFormulaTests.Convert(source);
        await Inspect(output.ToArray(), path => Assert.Empty(AlignmentExpectations.Check(path, Intent(expected))));
    }

    [Theory]
    [InlineData("float")] [InlineData("string")] [InlineData("boolean")]
    public async Task FormulaCachesCannotQualifyFutureValueTypeAlignment(string type)
    {
        using var source = Source("value-type", "center", type, "table:formula=\"of:=1+1\"");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Contains("recalculated formula", sink.Diagnostics[0].Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path => Assert.Empty(AlignmentExpectations.Check(path, Intent("general"))));
        source.Position = 0; using var strict = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, strict, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task DifferentFormulaCacheTypesShareOneAlignmentDecisionAndDiagnostic()
    {
        using var source = SpreadsheetStyleTests.Package("", "<office:automatic-styles><style:style style:name=\"A\" style:family=\"table-cell\"><style:table-cell-properties style:text-align-source=\"value-type\"/></style:style></office:automatic-styles>",
            "<table:table table:name=\"Alignment\"><table:table-column table:number-columns-repeated=\"3\"/><table:table-row>"
            + "<table:table-cell table:style-name=\"A\" table:formula=\"of:=1+1\" office:value-type=\"float\" office:value=\"99\"/>"
            + "<table:table-cell table:style-name=\"A\" table:formula=\"of:=1+1\" office:value-type=\"string\" office:string-value=\"stale\"/>"
            + "<table:table-cell table:style-name=\"A\" table:formula=\"of:=1+1\" office:value-type=\"boolean\" office:boolean-value=\"true\"/>"
            + "</table:table-row></table:table>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path => Assert.Empty(AlignmentExpectations.Check(path, JsonSerializer.SerializeToElement(new { sheet = "Alignment", alignments = new Dictionary<string, string> { ["A1"] = "general", ["B1"] = "general", ["C1"] = "general" } }))));
    }

    [Fact]
    public async Task FixedAlignmentAppliesToFormulasWithoutDependingOnTheirCache()
    {
        using var source = Source("fix", "right", "string", "table:formula=\"of:=1+1\""); using var output = await SpreadsheetFormulaTests.Convert(source);
        await Inspect(output.ToArray(), path => Assert.Empty(AlignmentExpectations.Check(path, Intent("right"))));
    }

    [Fact]
    public async Task AnExplicitFixedSelectorDefaultsToLeftWithoutAnInheritedParagraphAlignment()
    {
        using var source = Source("fix", "", "float", ""); using var output = await SpreadsheetFormulaTests.Convert(source);
        await Inspect(output.ToArray(), path => Assert.Empty(AlignmentExpectations.Check(path, Intent("left"))));
    }

    [Theory]
    [InlineData("fix", "left")] [InlineData("value-type", "right")]
    public async Task BlankDefaultRangesRemainCompactAndLateMetadataKeepsEarlierNativeIds(string selector, string expected)
    {
        const string cell = "<table:table-cell office:value-type=\"float\" office:value=\"42\"/>";
        using var source = SpreadsheetStyleTests.Package("", "<office:automatic-styles><style:style style:name=\"A\" style:family=\"table-cell\"><style:table-cell-properties style:text-align-source=\"" + selector + "\"/></style:style></office:automatic-styles>",
            "<table:table table:name=\"Alignment\"><table:table-column/><table:table-row>" + cell + "</table:table-row><table:table-row table:default-cell-style-name=\"A\"><table:table-cell table:number-columns-repeated=\"16384\"/></table:table-row><table:table-row>" + cell.Replace("<table:table-cell ", "<table:table-cell table:style-name=\"A\" ", StringComparison.Ordinal) + "</table:table-row></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await Inspect(output.ToArray(), path =>
        {
            using var zip = ZipFile.OpenRead(path); var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            Assert.Equal(2, sheet.Descendants(S + "c").Count());
            Assert.Empty(AlignmentExpectations.Check(path, JsonSerializer.SerializeToElement(new { sheet = "Alignment", alignments = new Dictionary<string, string> { ["A1"] = "general", ["A3"] = expected } })));
        });
    }

    [Theory]
    [InlineData("unknown")] [InlineData("FIX")]
    public async Task UnknownSelectorsRemainDiagnosedUnderBothPolicies(string selector)
    {
        using var source = Source(selector, "right", "float", ""); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        source.Position = 0; using var strict = new MemoryStream();
        await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, strict, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task TheSelectorUsesItsNamespaceIdentity()
    {
        using var source = Source("fix", "right", "string", "");
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "content.xml"); XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            var property = xml.Descendants(style + "table-cell-properties").Single(); property.Attribute(style + "text-align-source")?.Remove(); property.SetAttributeValue(XName.Get("text-align-source", "urn:unknown"), "value-type");
            zip.GetEntry("content.xml")?.Delete(); using var stream = zip.CreateEntry("content.xml").Open(); xml.Save(stream);
        }
        source.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); await Inspect(output.ToArray(), path => Assert.Empty(AlignmentExpectations.Check(path, Intent("right")))); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("value-type", "center", "value-type", "right", false)]
    [InlineData("fix", "left", "fix", "", false)]
    [InlineData("value-type", "center", "fix", "right", true)]
    [InlineData("fix", "left", "value-type", "left", true)]
    public async Task ConditionalSelectorsAreCheckedAgainstTheEffectiveBasis(string basis, string horizontal, string selector, string targetHorizontal, bool loss)
    {
        var target = "<office:styles><style:style style:name=\"Target\" style:family=\"table-cell\"><style:table-cell-properties style:text-align-source=\"" + selector + "\"/>"
            + (targetHorizontal.Length == 0 ? "" : "<style:paragraph-properties fo:text-align=\"" + targetHorizontal + "\"/>") + "<style:text-properties fo:font-weight=\"bold\"/></style:style></office:styles>";
        var automatic = "<office:automatic-styles><style:style style:name=\"A\" style:family=\"table-cell\"><style:table-cell-properties style:text-align-source=\"" + basis + "\"/><style:paragraph-properties fo:text-align=\"" + horizontal + "\"/><style:map style:condition=\"cell-content()&gt;0\" style:apply-style-name=\"Target\"/></style:style></office:automatic-styles>";
        using var source = SpreadsheetStyleTests.Package(target, automatic, "<table:table table:name=\"Alignment\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"A\" office:value-type=\"float\" office:value=\"42\"/></table:table-row></table:table>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(loss ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Equal(loss ? 1 : 0, sink.Diagnostics.Count); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path => Assert.Empty(AlignmentExpectations.Check(path, Intent(basis == "value-type" ? "right" : "left"))));
    }

    private static JsonElement Intent(string horizontal) => JsonSerializer.SerializeToElement(new { sheet = "Alignment", alignments = new Dictionary<string, string> { ["A1"] = horizontal } });

    private static MemoryStream Source(string selector, string horizontal, string type, string formula)
    {
        var value = type switch { "string" => "office:string-value=\"value\"", "boolean" => "office:boolean-value=\"true\"", "date" => "office:date-value=\"2025-03-01\"", "time" => "office:time-value=\"PT2H\"", _ => "office:value=\"42\"" };
        return SpreadsheetStyleTests.Package("", "<office:automatic-styles><style:style style:name=\"A\" style:family=\"table-cell\"><style:table-cell-properties style:text-align-source=\"" + selector + "\"/>"
            + (horizontal.Length == 0 ? "" : "<style:paragraph-properties fo:text-align=\"" + horizontal + "\"/>") + "</style:style></office:automatic-styles>",
            "<table:table table:name=\"Alignment\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"A\" office:value-type=\"" + type + "\" " + value + " " + formula + "/></table:table-row></table:table>");
    }
}

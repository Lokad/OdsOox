using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SpreadsheetOutputAssertions;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAutomaticColorTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("true", "auto")] [InlineData("1", "auto")]
    [InlineData("false", "FFAA0000")] [InlineData("0", "FFAA0000")]
    [InlineData(" &#x9;true&#xA; ", "auto")]
    public async Task ExplicitPolicySelectsAutomaticOrTheBoundRgb(string flag, string expected)
    {
        using var input = Source("style:use-window-font-color=\"" + flag + "\" fo:color=\"#AA0000\"");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await Inspect(output.ToArray(), path => Assert.Empty(FontExpectations.Check(path, Intent(expected), false)));
    }

    [Theory]
    [InlineData("")] [InlineData("yes")] [InlineData("TRUE")] [InlineData("2")]
    [InlineData("&#xA0;true")] [InlineData("false true")]
    public async Task MalformedFlagsFailUnderBothPolicies(string flag)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("style:use-window-font-color=\"" + flag + "\""); using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("content.xml", error.Diagnostic.Part); Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("true")] [InlineData("false")]
    public async Task AttributeOrderAndNamespaceAliasesDoNotChangeOutput(string flag)
    {
        using var first = Source("style:use-window-font-color=\"" + flag + "\" fo:color=\"#AA0000\"");
        using var second = Source("xmlns:p=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" fo:color=\"#AA0000\" p:use-window-font-color=\"" + flag + "\"");
        using var a = await SpreadsheetFormulaTests.Convert(first); using var b = await SpreadsheetFormulaTests.Convert(second); Assert.Equal(a.ToArray(), b.ToArray());
    }

    [Fact]
    public async Task InactiveRgbStillRequiresAValidColor()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("style:use-window-font-color=\"true\" fo:color=\"invalid\""); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task UnmappedNamespacesCannotSelectAutomaticColor()
    {
        using var input = Source("xmlns:x=\"urn:other\" x:use-window-font-color=\"true\" fo:color=\"#AA0000\""); using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); using var control = Source("fo:color=\"#AA0000\""); using var expected = await SpreadsheetFormulaTests.Convert(control); Assert.Equal(expected.ToArray(), output.ToArray());
        input.Position = 0; using var strict = new MemoryStream(); Assert.Equal(ConversionFailure.UnsupportedContent,
            (await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, strict, budget, sink, CancellationToken.None))).Failure);
    }

    [Theory]
    [InlineData("true", "auto")] [InlineData("false", "FF336699")]
    public async Task DefaultPoliciesReachUnstyledCells(string flag, string expected)
    {
        using var input = SpreadsheetStyleTests.Package("<office:styles><style:default-style style:family=\"table-cell\"><style:text-properties style:use-window-font-color=\"" + flag + "\" fo:color=\"#336699\"/></style:default-style></office:styles>", "", Table(""));
        using var output = await SpreadsheetFormulaTests.Convert(input); await Inspect(output.ToArray(), path => Assert.Empty(FontExpectations.Check(path, Intent(expected), false)));
    }

    [Fact]
    public async Task PolicyAndDormantRgbCascadeIndependentlyAcrossCellRowAndColumnDefaults()
    {
        var common = "<office:styles><style:style style:name=\"Column\" style:family=\"table-cell\"><style:text-properties style:use-window-font-color=\"true\" fo:color=\"#AA0000\"/></style:style>"
            + "<style:style style:name=\"Row\" style:family=\"table-cell\"><style:text-properties style:use-window-font-color=\"false\"/></style:style>"
            + "<style:style style:name=\"Cell\" style:family=\"table-cell\"><style:text-properties fo:color=\"#006600\"/></style:style></office:styles>";
        var cell = "<table:table-cell{0} office:value-type=\"string\"><text:p>keep</text:p></table:table-cell>";
        using var input = SpreadsheetStyleTests.Package(common, "", "<table:table table:name=\"Colors\"><table:table-column table:default-cell-style-name=\"Column\"/>"
            + "<table:table-row>" + cell.Replace("{0}", "", StringComparison.Ordinal) + "</table:table-row><table:table-row table:default-cell-style-name=\"Row\">" + cell.Replace("{0}", "", StringComparison.Ordinal)
            + "</table:table-row><table:table-row table:default-cell-style-name=\"Row\">" + cell.Replace("{0}", " table:style-name=\"Cell\"", StringComparison.Ordinal) + "</table:table-row></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input); await Inspect(output.ToArray(), path => Assert.Empty(FontExpectations.Check(path,
            JsonSerializer.SerializeToElement(new { sheet = "Colors", fontFaces = new[] { new { cell = "A1", color = "auto" }, new { cell = "A2", color = "FFAA0000" }, new { cell = "A3", color = "FF006600" } } }), false)));
    }

    [Theory]
    [InlineData("false", "true", "", "FFAA0000", "auto")]
    [InlineData("true", "false", "", "auto", "FFAA0000")]
    [InlineData("true", "", " fo:color=\"#006600\"", "auto", "auto")]
    [InlineData("true", "false", " fo:color=\"#006600\"", "auto", "FF006600")]
    public async Task ConditionalColorsRespectTheInheritedPolicyAndExplicitResets(string basis, string target, string rgb, string before, string after)
    {
        var flag = target.Length == 0 ? "" : " style:use-window-font-color=\"" + target + "\"";
        using var input = SpreadsheetStyleTests.Package("<office:styles><style:default-style style:family=\"table-cell\"><style:text-properties fo:font-size=\"11pt\"/></style:default-style><style:style style:name=\"Target\" style:family=\"table-cell\"><style:text-properties" + flag + rgb + "/></style:style></office:styles>",
            "<office:automatic-styles><style:style style:name=\"P\" style:family=\"table-cell\"><style:text-properties style:use-window-font-color=\"" + basis + "\" fo:color=\"#AA0000\"/><style:map style:condition=\"cell-content()&gt;1\" style:apply-style-name=\"Target\"/></style:style></office:automatic-styles>",
            "<table:table table:name=\"Colors\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"P\" office:value-type=\"float\" office:value=\"2\"/></table:table-row></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        var expected = JsonSerializer.SerializeToElement(new { conditionalFormatting = new {
            styles = new Dictionary<string, object> { ["plain"] = new { }, ["basis"] = new { color = before }, ["target"] = new { color = after } },
            programs = new { P = new[] { new { @operator = "greaterThan", first = "1", format = "target" } } },
            sheets = new[] { new { sheet = "Colors", cells = new Dictionary<string, object> { ["A1"] = new { type = "number", value = "2" } }, regions = new[] { new { range = "A1", @base = "basis", program = "P" } } } }
        } });
        await Inspect(output.ToArray(), path => Assert.Empty(ConditionalExpectations.Check(path, expected)));
    }

    [Fact]
    public async Task SharedConditionalMapsKeepTheDormantRgbOfEachRowBase()
    {
        var common = "<office:styles><style:style style:name=\"Red\" style:family=\"table-cell\"><style:text-properties style:use-window-font-color=\"true\" fo:color=\"#AA0000\"/></style:style>"
            + "<style:style style:name=\"Green\" style:family=\"table-cell\"><style:text-properties style:use-window-font-color=\"true\" fo:color=\"#006600\"/></style:style>"
            + "<style:style style:name=\"Off\" style:family=\"table-cell\"><style:text-properties style:use-window-font-color=\"false\"/></style:style></office:styles>";
        var row = "<table:table-row table:default-cell-style-name=\"{0}\"><table:table-cell table:style-name=\"P\" office:value-type=\"float\" office:value=\"2\"/></table:table-row>";
        using var input = SpreadsheetStyleTests.Package(common, "<office:automatic-styles><style:style style:name=\"P\" style:family=\"table-cell\"><style:map style:condition=\"cell-content()&gt;1\" style:apply-style-name=\"Off\"/></style:style></office:automatic-styles>",
            "<table:table table:name=\"Colors\"><table:table-column/>" + row.Replace("{0}", "Red", StringComparison.Ordinal) + row.Replace("{0}", "Green", StringComparison.Ordinal) + "</table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input); await Inspect(output.ToArray(), _ => { }); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml"); var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); var differentials = styles.Descendants(S + "dxf").ToArray();
        Assert.Equal(2, differentials.Length); Assert.Equal(new[] { "FFAA0000", "FF006600" }, sheet.Descendants(S + "cfRule").Select(rule => (string?)differentials[(int?)rule.Attribute("dxfId") ?? -1].Element(S + "font")?.Element(S + "color")?.Attribute("rgb")));
    }

    [Fact]
    public async Task NoteRunsReuseAutomaticColorAndTheRgbRestoredByFalse()
    {
        using var input = SpreadsheetStyleTests.Package("<office:styles><style:style style:name=\"Note\" style:family=\"paragraph\"><style:text-properties style:use-window-font-color=\"true\" fo:color=\"#AA0000\"/></style:style><style:style style:name=\"Off\" style:family=\"text\"><style:text-properties style:use-window-font-color=\"false\"/></style:style></office:styles>", "",
            "<table:table table:name=\"Colors\"><table:table-column/><table:table-row><table:table-cell><office:annotation xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" draw:text-style-name=\"Note\"><text:p>automatic<text:span text:style-name=\"Off\">fixed</text:span></text:p></office:annotation></table:table-cell></table:table-row></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input); await Inspect(output.ToArray(), _ => { }); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var colors = SpreadsheetConversionTests.ReadXml(zip, "xl/comments1.xml").Descendants(S + "color").ToArray(); Assert.Equal(2, colors.Length); Assert.Equal("1", (string?)colors[0].Attribute("auto")); Assert.Equal("FFAA0000", (string?)colors[1].Attribute("rgb"));
    }

    [Fact]
    public async Task PrintStoriesKeepDiagnosingTheirUnqualifiedAutomaticCommand()
    {
        using var input = SpreadsheetHeaderTests.Source("<style:header><text:p><text:span text:style-name=\"Auto\">automatic</text:span></text:p></style:header>", SpreadsheetHeaderTests.Geometry,
            "<style:style style:name=\"Auto\" style:family=\"text\"><style:text-properties style:use-window-font-color=\"true\" fo:color=\"#AA0000\"/></style:style>");
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); await SpreadsheetFormulaTests.Validate(output);
        input.Position = 0; using var strict = new MemoryStream(); Assert.Equal(ConversionFailure.UnsupportedContent,
            (await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, strict, budget, sink, CancellationToken.None))).Failure);
    }

    [Fact]
    public async Task Odf14AndBorrowedAdmissionUseTheSamePolicy()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("spreadsheet-automatic-color.ods.xml"); using var input = OdfVersionTests.Versioned(fixture.Input); using var output = await SpreadsheetFormulaTests.Convert(input); Assert.Equal(fixture.Output, output.ToArray());
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private const string CalcTextOpacity = "xmlns:o=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\" ";
    private const string LegacyTextOpacity = "xmlns:d=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" ";
    private const string Automatic = "style:use-window-font-color=\"true\"";

    [Theory]
    [InlineData(CalcTextOpacity + "o:opacity=\"0%\"", Automatic)]
    [InlineData(CalcTextOpacity + "o:opacity=\"0.000%\"", Automatic + " fo:color=\"#990033\"")]
    [InlineData(CalcTextOpacity + "o:opacity=\"100%\"", "fo:color=\"#990033\"")]
    [InlineData(LegacyTextOpacity + "d:opacity=\"0%\"", Automatic)]
    [InlineData(LegacyTextOpacity + "d:opacity=\"100.00%\"", "")]
    public async Task SavedOpaqueTextPropertiesReuseTheExistingFont(string opacity, string formatting)
    {
        using var source = Source(opacity + " " + formatting);
        using var control = Source(formatting);
        using var actual = await SpreadsheetFormulaTests.Convert(source);
        using var expected = await SpreadsheetFormulaTests.Convert(control);
        Assert.Equal(expected.ToArray(), actual.ToArray());
    }

    [Theory]
    [InlineData("0%", "fo:color=\"#990033\"")]
    [InlineData("0%", "style:use-window-font-color=\"false\"")]
    [InlineData("50%", Automatic)]
    public async Task ExplicitTranslucencyRequiresLossPermission(string opacity, string formatting)
    {
        using var source = Source(CalcTextOpacity + "o:opacity=\"" + opacity + "\" " + formatting);
        using var control = Source(formatting);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var expected = await SpreadsheetFormulaTests.Convert(control);
        Assert.Equal(expected.ToArray(), output.ToArray());
        Assert.Contains("}opacity", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("-0.01%")]
    [InlineData("100.001%")]
    [InlineData("50")]
    public async Task MalformedTextOpacityIsInvalidEvenWithLossPermission(string opacity)
    {
        using var source = Source(CalcTextOpacity + "o:opacity=\"" + opacity + "\" " + Automatic);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
    }

    private static JsonElement Intent(string color) => JsonSerializer.SerializeToElement(new { sheet = "Colors", fontFaces = new[] { new { cell = "A1", color } } });
    private static MemoryStream Source(string attributes) => SpreadsheetStyleTests.Package("", "<office:automatic-styles><style:style style:name=\"P\" style:family=\"table-cell\"><style:text-properties " + attributes + "/></style:style></office:automatic-styles>", Table(" table:style-name=\"P\""));
    private static string Table(string attributes) => "<table:table table:name=\"Colors\"><table:table-column/><table:table-row><table:table-cell" + attributes + " office:value-type=\"string\"><text:p>keep</text:p></table:table-cell></table:table-row></table:table>";
}

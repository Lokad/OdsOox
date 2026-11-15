using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SpreadsheetOutputAssertions;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetScriptFontTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("asian", "東", "MS Gothic")] [InlineData("complex", "אב", "Tahoma")]
    public async Task ScriptFaceSizeWeightAndSlantUseTheActualCharacters(string script, string text, string name)
    {
        using var input = Source("style:font-family-" + script + "=\"'" + name + "'\" style:font-size-" + script + "=\"18.5pt\" style:font-weight-" + script + "=\"bold\" style:font-style-" + script + "=\"italic\"", "Latin " + text);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await Inspect(output.ToArray(), path => Assert.Empty(FontExpectations.Check(path, JsonSerializer.SerializeToElement(new { sheet = "Fonts", fontFaces = new object[] {
            new { cell = "A1", text = "Latin", font = "Arial", size = 10, bold = false, italic = false },
            new { cell = "A1", text, font = name, size = 18.5, bold = true, italic = true }
        } }), false)));
    }

    [Theory]
    [InlineData("asian", "東")] [InlineData("complex", "אב")]
    public async Task MissingScriptAliasesFailUnderBothPolicies(string script, string text)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("style:font-name-" + script + "=\"Missing\"", text); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("asian", "東", "MS Gothic")] [InlineData("complex", "אב", "Tahoma")]
    public async Task AliasPrecedenceAndNamespaceAliasesIgnoreAttributeOrder(string script, string text, string face)
    {
        var common = "<office:font-face-decls><style:font-face style:name=\"Alias\" svg:font-family=\"'" + face + "'\"/></office:font-face-decls>";
        using var first = Source("style:font-name-" + script + "=\"Alias\" style:font-family-" + script + "=\"Arial\"", text, common);
        using var second = Source("xmlns:p=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" p:font-family-" + script + "=\"Arial\" p:font-name-" + script + "=\"Alias\"", text, common);
        using var a = await SpreadsheetFormulaTests.Convert(first); using var b = await SpreadsheetFormulaTests.Convert(second); Assert.Equal(a.ToArray(), b.ToArray());
        await Inspect(a.ToArray(), path => Assert.Empty(FontExpectations.Check(path, JsonSerializer.SerializeToElement(new { sheet = "Fonts", fontFaces = new[] { new { cell = "A1", text, font = face } } }), false)));
    }

    [Theory]
    [InlineData("-1pt", ConversionFailure.InvalidInput)] [InlineData("NaNpt", ConversionFailure.InvalidInput)]
    [InlineData("0.5pt", ConversionFailure.UnsupportedInput)] [InlineData("410pt", ConversionFailure.UnsupportedInput)]
    public async Task ScriptSizesKeepTheExistingAbsoluteFontBounds(string size, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("style:font-size-asian=\"" + size + "\"", "東"); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None)); Assert.Equal(failure, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task UnknownNamespacesCannotSelectAScriptFont()
    {
        using var source = Source("xmlns:x=\"urn:other\" x:font-size-asian=\"18pt\"", "東"); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        using var control = Source("", "東"); using var expected = await SpreadsheetFormulaTests.Convert(control); Assert.Equal(expected.ToArray(), output.ToArray());
    }

    [Theory]
    [InlineData(4095)] [InlineData(4096)] [InlineData(8191)] [InlineData(8192)] [InlineData(16383)]
    public async Task SupplementaryAsianScalarsRemainWholeAcrossXmlTextChunks(int prefix)
    {
        using var source = Source("style:font-family-asian=\"'MS Gothic'\" style:font-size-asian=\"16pt\"", new string('x', prefix) + "𠀀&#xA0;"); using var output = await SpreadsheetFormulaTests.Convert(source);
        await Inspect(output.ToArray(), path => Assert.Empty(FontExpectations.Check(path, JsonSerializer.SerializeToElement(new { sheet = "Fonts", fontFaces = new[] { new { cell = "A1", text = "𠀀\u00a0", font = "MS Gothic", size = 16 } } }), false)));
    }

    [Fact]
    public async Task ScriptOnlySpansDoNotInventLatinRichRuns()
    {
        const string table = "<table:table table:name=\"Fonts\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p><text:span text:style-name=\"P\">plain</text:span></text:p></table:table-cell></table:table-row></table:table>";
        const string prefix = "<office:automatic-styles><style:style style:name=\"P\" style:family=\"text\"><style:text-properties "; const string suffix = "/></style:style></office:automatic-styles>";
        using var source = SpreadsheetStyleTests.Package("", prefix + "style:font-family-asian=\"'MS Gothic'\" style:font-size-asian=\"16pt\"" + suffix, table);
        using var control = SpreadsheetStyleTests.Package("", prefix + suffix, table);
        using var output = await SpreadsheetFormulaTests.Convert(source); using var expected = await SpreadsheetFormulaTests.Convert(control); Assert.Equal(expected.ToArray(), output.ToArray());
    }

    [Fact]
    public async Task WeakCharactersRetainContextAcrossAnOtherwiseUnformattedSpan()
    {
        using var source = SpreadsheetStyleTests.Package("", "<office:automatic-styles><style:style style:name=\"P\" style:family=\"text\"><style:text-properties style:font-family-asian=\"'MS Gothic'\" style:font-size-asian=\"16pt\"/></style:style></office:automatic-styles>",
            Table("", "<text:p>東<text:span text:style-name=\"P\">&#xA0;</text:span></text:p>"));
        using var output = await SpreadsheetFormulaTests.Convert(source); await Inspect(output.ToArray(), path => Assert.Empty(FontExpectations.Check(path,
            JsonSerializer.SerializeToElement(new { sheet = "Fonts", fontFaces = new[] { new { cell = "A1", text = "\u00a0", font = "MS Gothic", size = 16 } } }), false)));
    }

    [Fact]
    public async Task IndependentScriptPropertiesComposeAcrossCellRowAndColumnDefaults()
    {
        var styles = "<office:automatic-styles><style:style style:name=\"Column\" style:family=\"table-cell\"><style:text-properties style:font-family-asian=\"'MS Gothic'\" style:font-size-asian=\"16pt\"/></style:style>"
            + "<style:style style:name=\"Row\" style:family=\"table-cell\"><style:text-properties style:font-weight-asian=\"bold\" style:font-size-complex=\"18pt\"/></style:style>"
            + "<style:style style:name=\"Cell\" style:family=\"table-cell\"><style:text-properties style:font-style-asian=\"italic\" style:font-weight-complex=\"normal\"/></style:style></office:automatic-styles>";
        using var source = SpreadsheetStyleTests.Package("", styles, "<table:table table:name=\"Fonts\"><table:table-column table:default-cell-style-name=\"Column\"/><table:table-row table:default-cell-style-name=\"Row\"><table:table-cell table:style-name=\"Cell\" office:value-type=\"string\"><text:p>東 אב</text:p></table:table-cell></table:table-row></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(source); await Inspect(output.ToArray(), path => Assert.Empty(FontExpectations.Check(path, JsonSerializer.SerializeToElement(new { sheet = "Fonts", fontFaces = new object[] {
            new { cell = "A1", text = "東", font = "MS Gothic", size = 16, bold = true, italic = true },
            new { cell = "A1", text = "אב", font = "Arial", size = 18, bold = false, italic = false }
        } }), false)));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "cellXfs").Single().Elements());
    }

    [Fact]
    public async Task RenderingMetadataSharesNativeFormatsAndDoesNotExpandBlankRanges()
    {
        var definitions = "<office:automatic-styles><style:style style:name=\"B\" style:family=\"table-cell\"><style:text-properties fo:font-weight=\"bold\"/></style:style><style:style style:name=\"A\" style:family=\"table-cell\"><style:text-properties style:font-family-asian=\"'MS Gothic'\" style:font-size-asian=\"16pt\"/></style:style></office:automatic-styles>";
        var row = "<table:table-row><table:table-cell table:style-name=\"{0}\" office:value-type=\"string\"><text:p>{1}</text:p></table:table-cell></table:table-row>";
        using var source = SpreadsheetStyleTests.Package("", definitions, "<table:table table:name=\"Fonts\"><table:table-column/>" + row.Replace("{0}", "B", StringComparison.Ordinal).Replace("{1}", "first", StringComparison.Ordinal)
            + row.Replace("{0}", "A", StringComparison.Ordinal).Replace("{1}", "東", StringComparison.Ordinal) + row.Replace("{0}", "B", StringComparison.Ordinal).Replace("{1}", "last", StringComparison.Ordinal)
            + "<table:table-row><table:table-cell table:style-name=\"A\" table:number-columns-repeated=\"16384\"/></table:table-row></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(source); await Inspect(output.ToArray(), _ => { }); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); var cells = sheet.Descendants(S + "c").ToArray(); Assert.Equal(3, cells.Length); Assert.Equal((string?)cells[0].Attribute("s"), (string?)cells[2].Attribute("s"));
        Assert.Equal(2, SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "cellXfs").Single().Elements().Count()); Assert.Equal("MS Gothic", (string?)cells[1].Descendants(S + "rFont").Single().Attribute("val"));
    }

    [Theory]
    [InlineData("float", "99")] [InlineData("string", "東")]
    public async Task CachedFormulaTypesDoNotProveAScriptDomainAfterRecalculation(string kind, string cache)
    {
        var value = kind == "string" ? " office:string-value=\"" + cache + "\"" : " office:value=\"" + cache + "\"";
        using var source = SourcePackage("style:font-size-asian=\"16pt\"", "<table:table table:name=\"Fonts\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"P\" table:formula=\"of:=1+1\" office:value-type=\"" + kind + "\"" + value + "/></table:table-row></table:table>", "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Single(sink.Diagnostics); Assert.Contains("recalculation", sink.Diagnostics[0].Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current); await SpreadsheetFormulaTests.Validate(output);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true)) { var cell = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").Single(); Assert.Equal("1+1", cell.Element(S + "f")?.Value); Assert.Equal(cache, cell.Element(S + "v")?.Value); }
        source.Position = 0; using var strict = new MemoryStream(); Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, strict, budget, sink, CancellationToken.None))).Failure);
    }

    [Fact]
    public async Task EqualScriptProfilesNeedNoFormulaSelectorOrRichRuns()
    {
        using var source = SourcePackage("fo:font-family=\"Arial\" style:font-family-asian=\"Arial\" style:font-family-complex=\"Arial\"", "<table:table table:name=\"Fonts\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"P\" table:formula=\"of:=1+1\" office:value-type=\"float\" office:value=\"99\"/></table:table-row></table:table>", "");
        using var output = await SpreadsheetFormulaTests.Convert(source); await SpreadsheetFormulaTests.Validate(output);
    }

    [Fact]
    public async Task ACellFontCannotPreserveDifferentMetricsInsideANumberPicture()
    {
        using var source = SourcePackage("style:font-size-asian=\"16pt\"", "<table:table table:name=\"Fonts\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"N\" office:value-type=\"float\" office:value=\"42\"/></table:table-row></table:table>",
            "<office:styles><number:number-style style:name=\"Picture\"><number:number number:min-integer-digits=\"1\"/><number:text>東</number:text></number:number-style><style:style style:name=\"N\" style:family=\"table-cell\" style:data-style-name=\"Picture\"><style:text-properties style:font-size-asian=\"16pt\"/></style:style></office:styles>");
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Single(sink.Diagnostics); Assert.Contains("picture", sink.Diagnostics[0].Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        source.Position = 0; using var strict = new MemoryStream(); Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, strict, budget, sink, CancellationToken.None))).Failure);
    }

    [Fact]
    public async Task OneConditionalEffectCanRepresentMatchingChangesInAllThreeScripts()
    {
        using var source = Conditional("fo:font-weight=\"bold\" style:font-weight-asian=\"bold\" style:font-weight-complex=\"bold\"");
        using var output = await SpreadsheetFormulaTests.Convert(source); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("1", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "dxf").Single().Element(S + "font")?.Element(S + "b")?.Attribute("val"));
    }

    [Theory]
    [InlineData("fo:font-weight=\"bold\" style:font-weight-asian=\"normal\" style:font-weight-complex=\"bold\"", "script font effects")]
    [InlineData("style:font-weight-asian=\"bold\"", "script font effects")]
    [InlineData("style:font-size-complex=\"18pt\"", "font face or size")]
    public async Task ConditionalScriptDifferencesKeepExplicitLossPermission(string properties, string message)
    {
        using var source = Conditional(properties); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Contains(message, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current); await SpreadsheetFormulaTests.Validate(output);
        source.Position = 0; using var strict = new MemoryStream(); Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, strict, budget, sink, CancellationToken.None))).Failure);
    }

    [Fact]
    public async Task DynamicPrintNamesKeepDiagnosedLatinFallback()
    {
        using var source = SpreadsheetHeaderTests.Source("<style:header><text:p><text:span text:style-name=\"P\"><text:sheet-name>Fonts</text:sheet-name></text:span></text:p></style:header>", SpreadsheetHeaderTests.Geometry,
            "<style:style style:name=\"P\" style:family=\"text\"><style:text-properties style:font-size-asian=\"16pt\"/></style:style>");
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Single(sink.Diagnostics); Assert.Contains("dynamic", sink.Diagnostics[0].Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        source.Position = 0; using var strict = new MemoryStream(); Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, strict, budget, sink, CancellationToken.None))).Failure);
    }

    [Fact]
    public async Task Odf14AndBorrowedAdmissionsUseTheSameProfile()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("spreadsheet-script-fonts.ods.xml"); using var source = OdfVersionTests.Versioned(fixture.Input); using var output = await SpreadsheetFormulaTests.Convert(source); Assert.Equal(fixture.Output, output.ToArray());
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static MemoryStream Source(string attributes, string text) => Source(attributes, text, "");
    private static MemoryStream Source(string attributes, string text, string common) => SourcePackage(attributes, Table(" table:style-name=\"P\"", "<text:p>" + text + "</text:p>"), common);
    private static MemoryStream SourcePackage(string attributes, string table, string common) => SpreadsheetStyleTests.Package(common, "<office:automatic-styles><style:style style:name=\"P\" style:family=\"table-cell\"><style:text-properties " + attributes + "/></style:style></office:automatic-styles>", table);
    private static string Table(string attributes, string paragraph) => "<table:table table:name=\"Fonts\"><table:table-column/><table:table-row><table:table-cell" + attributes + " office:value-type=\"string\">" + paragraph + "</table:table-cell></table:table-row></table:table>";
    private static MemoryStream Conditional(string target) => SpreadsheetStyleTests.Package(
        "<office:styles><style:default-style style:family=\"table-cell\"><style:text-properties style:font-family-asian=\"'MS Gothic'\" style:font-size-asian=\"16pt\" style:font-weight-asian=\"normal\" style:font-family-complex=\"Tahoma\" style:font-size-complex=\"14pt\" style:font-weight-complex=\"normal\"/></style:default-style>"
        + "<style:style style:name=\"Target\" style:family=\"table-cell\"><style:text-properties " + target + "/></style:style></office:styles>",
        "<office:automatic-styles><style:style style:name=\"P\" style:family=\"table-cell\"><style:map style:condition=\"cell-content()&gt;1\" style:apply-style-name=\"Target\"/></style:style></office:automatic-styles>",
        "<table:table table:name=\"Fonts\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"P\" office:value-type=\"float\" office:value=\"2\"/></table:table-row></table:table>");
}

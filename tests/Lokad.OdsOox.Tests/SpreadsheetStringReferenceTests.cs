using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetViewTests;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetStringReferenceTests
{
    private static readonly XNamespace Calc = "http://schemas.libreoffice.org/";
    private const string Identity = "{7626C862-2A13-11E5-B345-FEFF819CDC9F}";

    [Theory]
    [InlineData("2")]
    [InlineData(" &#x9;+002&#xA; ")]
    public async Task ExcelA1StringReferencesUseTheCalcWorkbookExtension(string value)
    {
        using var input = Source(Item("SyntaxStringRef", "short", value));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var extension = Assert.Single(workbook.Root?.Element(S + "extLst")?.Elements(S + "ext") ?? []);
        Assert.Equal(Identity, (string?)extension.Attribute("uri"));
        Assert.Equal("ExcelA1", (string?)extension.Element(Calc + "extCalcPr")?.Attribute("stringRefSyntax"));
        Assert.Null(workbook.Root?.Element(S + "calcPr")?.Attribute("refMode"));
    }

    [Fact]
    public async Task StringReferenceAndUnicodePoliciesShareOneExtensionList()
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=LEN([.B1])", "float", "2"), "");
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            Item("SyntaxStringRef", "short", "2")));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var extensions = Assert.Single(workbook.Root?.Elements(S + "extLst") ?? []);
        Assert.Equal(2, extensions.Elements(S + "ext").Count());
        Assert.Single(extensions.Descendants(Calc + "extCalcPr"));
        Assert.Single(extensions.Descendants(XName.Get("version", "http://schemas.microsoft.com/office/spreadsheetml/2024/workbookCompatibilityVersion")));
        Assert.Null(workbook.Root?.Element(S + "calcPr")?.Attribute("refMode"));
        Assert.Equal("LEN(B1)", Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(S + "f")?.Value);
    }

    [Theory]
    [InlineData("short", "0")]
    [InlineData("short", "2.0")]
    [InlineData("short", "32768")]
    [InlineData("short", "&#xA0;2")]
    [InlineData("int", "2")]
    public async Task OtherStringReferenceSettingsKeepTheUnmappedDiagnosticAndDefaultOutput(string type, string value)
    {
        using var input = Source(Item("UnknownBefore", "boolean", "true") + Item("SyntaxStringRef", type, value)
            + Item("UnknownAfter", "boolean", "false"));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Collection(sink.Diagnostics, before => Check(before, "UnknownBefore"), syntax => Check(syntax, "SyntaxStringRef"),
            after => Check(after, "UnknownAfter"));
        using var baseline = Source("");
        using var expected = await SpreadsheetFormulaTests.Convert(baseline);
        Assert.Equal(expected.ToArray(), output.ToArray());

        static void Check(ConversionDiagnostic diagnostic, string name)
        {
            Assert.Equal("settings.xml", diagnostic.Part);
            Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, diagnostic.Code);
            Assert.EndsWith("config:name \"" + name + "\".", diagnostic.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TwoExplicitStringReferenceSettingsAreInvalid()
    {
        using var input = Source(Item("SyntaxStringRef", "short", "2") + Item("SyntaxStringRef", "short", "2"));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task RepeatedUnsupportedModesAndNestedLexemesRemainOrderedOmissions()
    {
        const string nested = "<c:config-item c:name=\"SyntaxStringRef\" c:type=\"short\">2<c:config-item c:name=\"Other\" c:type=\"short\">2</c:config-item></c:config-item>";
        using var input = Source(Item("SyntaxStringRef", "short", "0") + nested + Item("SyntaxStringRef", "short", "0"));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(3, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic => Assert.EndsWith("config:name \"SyntaxStringRef\".", diagnostic.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("2", "INDIRECT(H1)", "ROW(INDIRECT(H1,I1))", false)]
    [InlineData("3", "INDIRECT(H1,FALSE())", "ROW(INDIRECT(H1,IF(I1,FALSE(),FALSE())))", true)]
    [InlineData("7", "INDIRECT(H1)", "ROW(INDIRECT(H1,I1))", true)]
    public async Task AuthoredIndirectRetainsTheExplicitSourceDialect(string mode, string omitted, string live, bool lossy)
    {
        using var input = SpreadsheetFormulaTests.Input(
            [
                SpreadsheetFormulaTests.Cell("of:=INDIRECT([.H1])", "float", "4"),
                SpreadsheetFormulaTests.Cell("of:=ROW(INDIRECT([.H1];[.I1]))", "float", "4"),
                SpreadsheetFormulaTests.Cell("of:=INDIRECT([.H1];)", "float", "4")
            ], "");
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            Item("SyntaxStringRef", "short", mode)));
        if (lossy) { await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0; }
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(lossy ? UnsupportedContentHandling.AllowLossy
            : UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        if (lossy)
        {
            var diagnostic = Assert.Single(sink.Diagnostics);
            Assert.Equal("settings.xml", diagnostic.Part);
            Assert.EndsWith("config:name \"SyntaxStringRef\".", diagnostic.Message, StringComparison.Ordinal);
        }
        else { Assert.Empty(sink.Diagnostics); }
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal([omitted, live, "INDIRECT(H1,FALSE())"],
                SpreadsheetFormulaTests.Cells(zip).Select(cell => cell.Element(S + "f")!.Value).ToArray());
        var syntax = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(Calc + "extCalcPr"));
        var expected = mode switch { "2" => "ExcelA1", "3" => "ExcelR1C1", _ => "CalcA1ExcelA1" };
        Assert.Equal(expected, (string?)syntax.Attribute("stringRefSyntax"));
    }

    [Fact]
    public async Task ExcelR1C1ListsUseTheSameSyntaxForGeneratedReferences()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$D$1"
                table:condition="of:cell-content-is-in-list([.A1:.B2])"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row table:number-rows-repeated="2">
              <table:table-cell table:number-columns-repeated="3"/>
              <table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            """);
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            Item("SyntaxStringRef", "short", "3")));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("settings.xml", diagnostic.Part);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        XNamespace x14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
        var source = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet1.xml").Descendants(x14 + "formula1"));
        Assert.StartsWith("OFFSET(INDIRECT(ADDRESS(1,1,1,0,", source.Value);
    }

    private static MemoryStream Source(string configuration) => SpreadsheetConfigurationTests.Source(Group(configuration), true);
    private static string Group(string configuration) => "<c:config-item-set c:name=\"v:configuration-settings\">" + configuration + "</c:config-item-set>";
}

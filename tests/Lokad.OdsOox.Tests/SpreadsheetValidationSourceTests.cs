using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetValidationSourceTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("[$Entry.$A$1:.$A$3]", "'Entry'!$A$1:$A$3")]
    [InlineData("[.$A$1:.$A$3]", "!$A$1:$A$3")]
    [InlineData("[$Other.$A$1:.$A$3]", "'Other'!$A$1:$A$3")]
    [InlineData("[$Entry.$A$1:$entry.$A$3]", "'Entry'!$A$1:$A$3")]
    [InlineData("[$Entry.$A$1:.$C$1]", "'Entry'!$A$1:$C$1")]
    [InlineData("[.$A:.$A]", "!$A:$A")]
    [InlineData("[.$1:.$1]", "!$1:$1")]
    [InlineData("[.$A$1]", "!$A$1")]
    [InlineData("[$Entry.$A$1:.$B$3]", "'Entry'!$A$1:$B$3")]
    [InlineData("[$Entry.$A:.$B]", "'Entry'!$A:$B")]
    [InlineData("[$Entry.$1:.$2]", "'Entry'!$1:$2")]
    [InlineData("[.$XFD$1048576]", "!$XFD$1048576")]
    public async Task AbsoluteSourceAreasStayLiveThroughNativeNames(string source, string expected)
    {
        using var input = Source(source); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml"); var name = Assert.Single(book.Descendants(S + "definedName"));
        Assert.Equal(2, book.Descendants(S + "sheet").Count()); Assert.Equal(expected, name.Value); Assert.Equal("1", (string?)name.Attribute("hidden"));
        var sheet = SpreadsheetPrintTests.Sheet(zip); var rule = Assert.Single(sheet.Descendants(S + "dataValidation"));
        Assert.Equal("list", (string?)rule.Attribute("type")); Assert.Equal((string?)name.Attribute("name"), rule.Element(S + "formula1")?.Value);
        Assert.Equal("0", (string?)rule.Attribute("showDropDown")); Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("stored", sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "D1").Descendants(S + "t").Single().Value);
    }

    [Fact]
    public async Task DefinedNameOperandsKeepIdentityAndLiteralEscapeText()
    {
        const string name = "Choice_β_x0041_";
        var definition = "<table:named-expressions><table:named-range table:name=\"" + name + "\" table:cell-range-address=\"$Entry.$A$1:.$A$3\"/></table:named-expressions>";
        using var input = Source(name, definition); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
        var original = Assert.Single(names, n => n.Attribute("hidden") is null); var alias = Assert.Single(names, n => (string?)n.Attribute("hidden") == "1");
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "formula1")).Value;
        Assert.Equal("Choice_β_x005F_x0041_", (string?)original.Attribute("name")); Assert.Equal("Choice_β_x005F_x0041_", alias.Value);
        Assert.Equal("0", (string?)alias.Attribute("localSheetId")); Assert.Equal("'Entry'!" + (string?)alias.Attribute("name"), formula);
    }

    [Theory]
    [InlineData("[Other.$A$1:.$A$3]")]
    [InlineData("[$Entry.$A$1:$Other.$A$3]")]
    [InlineData("SUM([.$A$1:.$A$3])")]
    public async Task UnmappedSourceExpressionsRemainExplicitLosses(string expression)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(expression); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var task = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict) { var error = await Assert.ThrowsAsync<ConversionException>(() => task); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); }
            else { await task; Assert.NotEmpty(sink.Diagnostics); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation")); }
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task UnusedRangeRulesDoNotAddNativeAliasDefinitions()
    {
        using var original = Source("[.$A$1:.$A$3]", "", false);
        using var output = await SpreadsheetFormulaTests.Convert(original); using var result = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Empty(SpreadsheetFormulaTests.Read(result, "xl/workbook.xml").Descendants(S + "definedName"));
    }

    [Theory]
    [InlineData("[.$XFE$1]", ConversionDiagnosticCode.FormatLimit)]
    [InlineData("[.$A$1048577]", ConversionDiagnosticCode.FormatLimit)]
    [InlineData("[.$A$0]", ConversionDiagnosticCode.InvalidContent)]
    public async Task SourceCoordinateBoundsFailInBothPoliciesAndRefund(string expression, ConversionDiagnosticCode code)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(expression); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(code, error.Diagnostic.Code); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
        }
    }

    [Theory]
    [InlineData("[.$A1:.$B3]", "INDEX(!$A$1:$XFD$1048576,IF(ROW(!$A1)-3<1,1048577,ROW(!$A1)-3),1):INDEX(!$A$1:$XFD$1048576,IF(ROW(!$A1)-1<1,1048577,ROW(!$A1)-1),2)")]
    [InlineData("[Entry.$A$1:.$A$3]", "!$A$1:!$A$3")]
    public async Task RelativeAreasKeepCallerCoordinatesAndGuards(string expression, string expected)
    {
        using var input = Source(expression); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var name = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
        Assert.Equal(expected, name.Value);
    }

    [Theory]
    [InlineData(null, "0")]
    [InlineData("$Entry.$D$4", "0")]
    [InlineData("Other.D4", "1")]
    public async Task NameLookupUsesTheAuthoredBaseScope(string? basis, string scope)
    {
        var definitions = "<table:named-expressions><table:named-range table:name=\"Choices\" table:cell-range-address=\"$Entry.$A$1:.$A$3\"/></table:named-expressions>";
        using var input = Source("Choices", definitions, true, basis); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var alias = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"), n => n.Attribute("hidden") is not null);
        Assert.Equal(scope, (string?)alias.Attribute("localSheetId")); Assert.Equal("Choices", alias.Value);
        Assert.Equal("'" + (scope == "0" ? "Entry" : "Other") + "'!" + (string?)alias.Attribute("name"), SpreadsheetPrintTests.Sheet(zip).Descendants(S + "formula1").Single().Value);
    }

    [Theory]
    [InlineData(".D4")]
    [InlineData("Entry.D0")]
    [InlineData("Entry.D4:Entry.E5")]
    [InlineData("Missing.D4")]
    [InlineData("_OdsOoxValidation.D4")]
    public async Task NamedSourcesRequireAnExistingSingleCellBaseWhenSpecified(string basis)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("MissingChoice", "", true, basis); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task LiteralHelpersCannotCaptureMissingRangeOrNamedSources()
    {
        var literal = SpreadsheetValidationTests.Rule("cell-content-is-in-list(\"literal\")", "", "").Replace("table:name=\"Rule\"", "table:name=\"Literal\"", StringComparison.Ordinal);
        var area = SpreadsheetValidationTests.Rule("cell-content-is-in-list([$'_OdsOoxValidation'.$A$1])", "", "");
        var named = SpreadsheetValidationTests.Rule("cell-content-is-in-list(MissingChoice)", "", "").Replace("table:name=\"Rule\"", "table:name=\"Named\"", StringComparison.Ordinal);
        var row = "<table:table-row><table:table-cell table:content-validation-name=\"Literal\"/><table:table-cell table:content-validation-name=\"Rule\"/><table:table-cell table:content-validation-name=\"Named\" table:formula=\"of:=MissingChoice\" office:value-type=\"float\" office:value=\"99\"/></table:table-row>";
        using var input = SpreadsheetValidationTests.Source(literal + area + named, row); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml"); var sheets = book.Descendants(S + "sheet").ToArray();
        Assert.Equal(new[] { "Entry", "_OdsOoxValidation2" }, sheets.Select(n => (string?)n.Attribute("name")));
        Assert.Equal("veryHidden", (string?)sheets[1].Attribute("state"));
        var names = book.Descendants(S + "definedName").ToArray(); Assert.Equal(3, names.Length);
        Assert.Contains(names, n => n.Value == "'_OdsOoxValidation'!$A$1"); Assert.Contains(names, n => n.Value == "MissingChoice" && (string?)n.Attribute("localSheetId") == "0");
        Assert.DoesNotContain(names, n => (string?)n.Attribute("name") == "MissingChoice");
        var cell = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Single(); Assert.Equal("MissingChoice", cell.Element(S + "f")?.Value); Assert.Equal("99", cell.Element(S + "v")?.Value);
        Assert.Equal(3, SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").Count());
    }

    internal static MemoryStream Source(string expression) => Source(expression, "");
    internal static MemoryStream SourceWithoutBase(string expression) => SourceWithoutBase(expression, true);
    internal static MemoryStream SourceWithoutBase(string expression, bool bound) => Source(expression, "", bound, null);
    private static MemoryStream Source(string expression, string definitions) => Source(expression, definitions, true);
    private static MemoryStream Source(string expression, string definitions, bool bound)
        => Source(expression, definitions, bound, "$Entry.$D$4");

    private static MemoryStream Source(string expression, string definitions, bool bound, string? basis)
    {
        var rule = SpreadsheetValidationTests.Rule("of:cell-content-is-in-list(" + expression + ")", "table:allow-empty-cell=\"false\"" + (basis is null ? "" : " table:base-cell-address=\"" + System.Security.SecurityElement.Escape(basis) + "\""), "");
        var rows = "<table:table-row><table:table-cell office:value-type=\"string\" office:string-value=\"One\"/><table:table-cell/><table:table-cell/><table:table-cell" + (bound ? " table:content-validation-name=\"Rule\"" : "") + " office:value-type=\"string\" office:string-value=\"stored\"/></table:table-row>";
        return SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + rule + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + "<table:table table:name=\"Other\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\" office:string-value=\"Other\"/></table:table-row></table:table>" + definitions);
    }
}

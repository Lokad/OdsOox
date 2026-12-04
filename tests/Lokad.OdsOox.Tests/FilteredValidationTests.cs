using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class FilteredValidationTests
{
    private const string SameSheetEmptyFallback = "COM.MICROSOFT.FILTER([$Other.$A$1:.$A$4];[$Other.$B$1:.$B$4];\"\")";
    private const string CrossSheetEmptyFallback = "COM.MICROSOFT.FILTER([$Other.$A$1:.$A$4];[$Entry.$B$1:.$B$4];\"\")";
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private static readonly XNamespace Xm = "http://schemas.microsoft.com/office/excel/2006/main";

    [Fact]
    public async Task InlineFiltersShareLiveBoundedProjectionAndPreserveBlankPolicies()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Allow"
                table:condition="of:cell-content-is-in-list(COM.MICROSOFT.FILTER([$Other.$A$1:.$A$4];[$Other.$B$1:.$B$4];&quot;fall;&quot;&quot;back&quot;))"/>
              <table:content-validation table:name="Reject" table:allow-empty-cell="false" table:base-cell-address="$Entry.$D$4"
                table:condition="of:cell-content-is-in-list(COM.MICROSOFT.FILTER([$other.$A$1:.$A$4]; [$Other.$B$1:.$B$4]; &quot;fall;&quot;&quot;back&quot;))"/>
              <table:content-validation table:name="Direct"
                table:condition="of:cell-content-is-in-list([$Other.$A$1:.$A$4])"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Allow"/>
              <table:table-cell table:content-validation-name="Reject"/>
              <table:table-cell table:content-validation-name="Direct"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="_OdsOoxValidation"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var result = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, result, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(result);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("A1", warning.Cell);
        Assert.Contains("reserves 4 results and 5 source rows", warning.Message, StringComparison.Ordinal);

        using var zip = new ZipArchive(result, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var helpers = book.Descendants(S + "sheet").Last();
        Assert.Equal("_OdsOoxValidation2", (string?)helpers.Attribute("name"));
        Assert.Equal("veryHidden", (string?)helpers.Attribute("state"));
        var names = book.Descendants(S + "definedName").ToArray();
        const string prefix = "_OdsOox.ValidationFixed1";
        Assert.Equal([prefix + ".Slots", prefix + ".Count", prefix + ".Overflow"], names.Select(n => (string?)n.Attribute("name")));
        Assert.Equal(["'_OdsOoxValidation2'!$D$1", "'_OdsOoxValidation2'!$G$3", "'_OdsOoxValidation2'!$G$1"], names.Select(n => n.Value));
        var entry = SpreadsheetPrintTests.Sheet(zip);
        Assert.Equal("'Other'!$A$1:$A$4", Assert.Single(entry.Descendants(S + "formula1")).Value);
        var validations = entry.Descendants(X14 + "dataValidation").ToArray();
        Assert.Equal(["1", "0"], validations.Select(v => (string?)v.Attribute("allowBlank")));
        Assert.Equal(["A1", "B1"], validations.Select(v => v.Element(Xm + "sqref")?.Value));
        const string rule = $"OFFSET({prefix}.Slots,IF({prefix}.Overflow,1,0),IF({prefix}.Overflow,3,0),IF({prefix}.Overflow,1,{prefix}.Count),1)";
        Assert.All(validations, v => Assert.Equal(rule, v.Element(X14 + "formula1")?.Element(Xm + "f")?.Value));

        var sheet = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet4.xml");
        string Cell(string address) => Assert.Single(sheet.Descendants(S + "c"), e => (string?)e.Attribute("r") == address).Value;
        var array = Assert.Single(sheet.Descendants(S + "f"), f => (string?)f.Attribute("t") == "array");
        Assert.Equal("D1:D4", (string?)array.Attribute("ref"));
        Assert.Equal("_xlfn._xlws.FILTER($F$1:$F$6,$E$1:$E$6)", array.Value);
        Assert.Contains("INDEX('Other'!$B$1:$B$4,5)", Cell("E5"), StringComparison.Ordinal);
        Assert.Contains("INDEX('Other'!$A$1:$A$4,5)", Cell("F5"), StringComparison.Ordinal);
        Assert.Equal("COUNTIF($E$1:$E$5,TRUE)=0", Cell("E6"));
        Assert.Equal("fall;\"back", Cell("F6"));
        Assert.Contains("ROWS('Other'!$B$1:$B$4)>5", Cell("G1"), StringComparison.Ordinal);
        Assert.Equal("#N/A", Cell("G2"));
        Assert.Equal("MAX(1,COUNTIF($E$1:$E$5,TRUE))", Cell("G3"));
    }

    [Fact]
    public async Task FiltersWithoutFallbackShareAnErrorSlotAndKeepLiteralFallbacksSeparate()
    {
        const string operands = "[$Other.$A$1:.$A$4]; [$Other.$B$1:.$B$4]";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Allow"
                table:condition="of:cell-content-is-in-list(COM.MICROSOFT.FILTER({{operands}} ))"/>
              <table:content-validation table:name="Reject" table:allow-empty-cell="false"
                table:condition="of:cell-content-is-in-list(COM.MICROSOFT.FILTER({{operands}}))"/>
              <table:content-validation table:name="Literal"
                table:condition="of:cell-content-is-in-list(COM.MICROSOFT.FILTER({{operands}};&quot;fallback&quot;))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Allow"/>
              <table:table-cell table:content-validation-name="Reject"/>
              <table:table-cell table:content-validation-name="Literal"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var result = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, result, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(result);

        Assert.Equal(0, budget.Current);
        Assert.Equal(new[] { "A1", "C1" }, sink.Diagnostics.Select(warning => warning.Cell));
        Assert.All(sink.Diagnostics, warning => Assert.Contains("reserves 4 results and 5 source rows", warning.Message, StringComparison.Ordinal));
        using var zip = new ZipArchive(result, ZipArchiveMode.Read, true);
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation").ToArray();
        Assert.Equal(new[] { "A1", "B1", "C1" }, rules.Select(rule => rule.Element(Xm + "sqref")?.Value));
        Assert.Equal(new[] { "1", "0", "1" }, rules.Select(rule => (string?)rule.Attribute("allowBlank")));
        var formulas = rules.Select(rule => rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value).ToArray();
        Assert.Equal(formulas[0], formulas[1]);
        Assert.Contains("OFFSET(_OdsOox.ValidationFixed1.Slots,", formulas[0], StringComparison.Ordinal);
        Assert.Contains("OFFSET(_OdsOox.ValidationFixed2.Slots,", formulas[2], StringComparison.Ordinal);

        var sheet = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        XElement Cell(string address) => Assert.Single(sheet.Descendants(S + "c"), cell => (string?)cell.Attribute("r") == address);
        Assert.Equal("e", (string?)Cell("F6").Attribute("t"));
        Assert.Equal("#N/A", Cell("F6").Element(S + "v")?.Value);
        Assert.Equal("#N/A", Cell("G2").Element(S + "v")?.Value);
        Assert.EndsWith(",COUNTIF($E$1:$E$5,TRUE)=0)", Cell("G1").Element(S + "f")?.Value, StringComparison.Ordinal);
        Assert.Equal("fallback", Cell("J6").Value);
        Assert.EndsWith("SUMPRODUCT(--ISERROR($I$1:$I$5))>0)", Cell("K1").Element(S + "f")?.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyFilterFallbackKeepsFormulaMembershipOnlyWhenBlanksAreDisallowed()
    {
        const string condition = "of:cell-content-is-in-list(COM.MICROSOFT.FILTER([$Other.$A$1:.$A$4];[$Other.$B$1:.$B$4];&quot;&quot;))";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Allow" table:condition="{{condition}}"/>
              <table:content-validation table:name="Reject" table:allow-empty-cell="false" table:condition="{{condition}}"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Allow"/>
              <table:table-cell table:content-validation-name="Reject"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var result = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, result, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(result);

        Assert.Collection(sink.Diagnostics,
            warning => Assert.Contains("operand has no mapping", warning.Message, StringComparison.Ordinal),
            warning =>
            {
                Assert.Equal("A1", warning.Cell);
                Assert.Contains("outside the supported validation profile", warning.Message, StringComparison.Ordinal);
            },
            warning =>
            {
                Assert.Equal("B1", warning.Cell);
                Assert.Contains("reserves 4 results and 5 source rows", warning.Message, StringComparison.Ordinal);
            });
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(result, ZipArchiveMode.Read, true);
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation"));
        Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("B1", rule.Element(Xm + "sqref")?.Value);
        Assert.StartsWith("OFFSET(_OdsOox.ValidationFixed1.Slots,", rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value, StringComparison.Ordinal);

        var sheet = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        string Cell(string address) => Assert.Single(sheet.Descendants(S + "c"), cell => (string?)cell.Attribute("r") == address).Value;
        Assert.Equal("\"\"", Assert.Single(sheet.Descendants(S + "c"), cell => (string?)cell.Attribute("r") == "F6").Element(S + "f")?.Value);
        Assert.Equal("COUNTIF($E$1:$E$5,TRUE)=0", Cell("E6"));
        Assert.EndsWith("SUMPRODUCT(--ISERROR($E$1:$E$5))>0)", Cell("G1"), StringComparison.Ordinal);
        Assert.Equal("#N/A", Cell("G2"));
        Assert.Equal("MAX(1,COUNTIF($E$1:$E$5,TRUE))", Cell("G3"));
    }

    [Theory]
    [InlineData("", true, false)]
    [InlineData("", false, false)]
    [InlineData(";\"\"", false, true)]
    public async Task FilterWithSeparateValueAndMaskOwnersPreservesEmptyResult(string fallback, bool allowEmpty,
        bool hasEmptyMember)
    {
        const string operands = "[$Other.$A$1:.$A$4];[$Entry.$B$1:.$B$4]";
        using var input = SpreadsheetValidationSourceTests.Source($"COM.MICROSOFT.FILTER({operands}{fallback})", allowEmpty);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var result = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, result, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(result);

        Assert.Contains("reserves 4 results and 5 source rows", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(result, ZipArchiveMode.Read, true);
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation"));
        Assert.Equal(allowEmpty ? "1" : "0", (string?)rule.Attribute("allowBlank"));
        var sheet = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        XElement Cell(string address) => Assert.Single(sheet.Descendants(S + "c"), cell => (string?)cell.Attribute("r") == address);
        var guard = Cell("G1").Value;
        Assert.Contains("ROWS('Entry'!$B$1:$B$4)<>ROWS('Other'!$A$1:$A$4)", guard, StringComparison.Ordinal);
        if (hasEmptyMember)
        {
            Assert.EndsWith("SUMPRODUCT(--ISERROR($E$1:$E$5))>0)", guard, StringComparison.Ordinal);
            Assert.Equal("\"\"", Cell("F6").Element(S + "f")?.Value);
        }
        else
        {
            Assert.EndsWith(",COUNTIF($E$1:$E$5,TRUE)=0)", guard, StringComparison.Ordinal);
            Assert.Equal("e", (string?)Cell("F6").Attribute("t"));
            Assert.Equal("#N/A", Cell("F6").Element(S + "v")?.Value);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FilterWithLiteralFallbackKeepsSeparateValueAndMaskOwners(bool allowEmpty)
        => CheckFilterOwners(allowEmpty, horizontal: false);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task HorizontalFilterKeepsSeparateValueAndMaskOwners(bool allowEmpty)
        => CheckFilterOwners(allowEmpty, horizontal: true);

    private static async Task CheckFilterOwners(bool allowEmpty, bool horizontal)
    {
        var sourceValues = horizontal ? "[$Other.$A$1:.$D$1]" : "[$Other.$A$1:.$A$4]";
        var sourceMask = horizontal ? "[$Entry.$A$2:.$D$2]" : "[$Entry.$B$1:.$B$4]";
        var expression = $"COM.MICROSOFT.FILTER({sourceValues};{sourceMask};\"fallback\")";
        using var input = SpreadsheetValidationSourceTests.Source(expression, allowEmpty);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var result = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, result, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(result);

        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("D1", warning.Cell);
        Assert.Contains(horizontal ? "reserves 4 results and 5 source columns" : "reserves 4 results and 5 source rows",
            warning.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(result, ZipArchiveMode.Read, true);
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation"));
        Assert.Equal(allowEmpty ? "1" : "0", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("D1", rule.Element(Xm + "sqref")?.Value);
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        string Cell(string address) => Assert.Single(helper.Descendants(S + "c"), cell => (string?)cell.Attribute("r") == address).Value;
        var values = horizontal ? "'Other'!$A$1:$D$1" : "'Other'!$A$1:$A$4";
        var masks = horizontal ? "'Entry'!$A$2:$D$2" : "'Entry'!$B$1:$B$4";
        var dimension = horizontal ? "COLUMNS" : "ROWS";
        var index = horizontal ? "1,5" : "5";
        Assert.Contains($"INDEX({masks},{index})", Cell("E5"), StringComparison.Ordinal);
        Assert.Contains($"INDEX({values},{index})", Cell("F5"), StringComparison.Ordinal);
        Assert.Contains($"{dimension}({masks})<>{dimension}({values})", Cell("G1"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0", null, "0")]
    [InlineData("-2.25", null, "-2.25")]
    [InlineData("+2", null, "2")]
    [InlineData("TRUE()", "b", "1")]
    [InlineData("FALSE()", "b", "0")]
    public async Task FilterWithScalarFallbackKeepsItsNativeCellType(string literal, string? type, string expected)
    {
        using var input = SpreadsheetValidationSourceTests.Source(
            $"COM.MICROSOFT.FILTER([$Other.$A$1:.$A$4];[$Entry.$B$1:.$B$4];{literal})", allowEmpty: false);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("reserves 4 results and 5 source rows", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        var cell = Assert.Single(helper.Descendants(S + "c"), node => (string?)node.Attribute("r") == "F6");
        Assert.Equal(type, (string?)cell.Attribute("t"));
        Assert.Equal(expected, (string?)cell.Element(S + "v"));
        Assert.Null(cell.Element(S + "f"));
    }

    [Theory]
    [InlineData("COM.MICROSOFT.FILTER([$Other.$A$1:.$A$257];[$Other.$B$1:.$B$257];\"fallback\")", true, "256-entry admission limit")]
    [InlineData("COM.MICROSOFT.FILTER([$Other.$A$1:.$A$4];[$Other.$B$1:.$B$4];\"fallback\")", false, "requires automatic calculation")]
    [InlineData("COM.MICROSOFT.FILTER([$Other.$A$1:.$A$4];[$Other.$B$1:.$B$5];\"fallback\")", true, "operand has no mapping")]
    [InlineData("COM.MICROSOFT.FILTER([.$A$1:.$A$4];[$Other.$B$1:.$B$4];\"fallback\")", true, "operand has no mapping")]
    [InlineData(SameSheetEmptyFallback, true, "operand has no mapping")]
    [InlineData(CrossSheetEmptyFallback, true, "operand has no mapping")]
    [InlineData("COM.MICROSOFT.FILTER([$Other.$A$1:.$A$4];[$Entry.$B$1:.$B$3])", true, "operand has no mapping")]
    [InlineData("COM.MICROSOFT.FILTER([$Other.$A$1:.$A$4];[$Other.$B$1:.$B$4];)", true, "operand has no mapping")]
    [InlineData("COM.MICROSOFT.FILTER([$Other.$A$1:.$A$4];[$Other.$B$1:.$B$5])", true, "operand has no mapping")]
    [InlineData("COM.MICROSOFT.FILTER([$Other.$A$1:.$D$1];[$Other.$B$2:.$E$2])", true, "operand has no mapping")]
    [InlineData("COM.MICROSOFT.FILTER([$Other.$A$1:.$D$1];[$Other.$A$2:.$A$5])", true, "operand has no mapping")]
    public async Task UnavailableFiltersAreDiagnosedAndOmitted(string expression, bool automatic, string expected)
    {
        using var input = SpreadsheetValidationSourceTests.Source(expression, allowEmpty: expression is SameSheetEmptyFallback or CrossSheetEmptyFallback);
        if (!automatic)
        {
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
                DocumentSettingsTests.Item("AutoCalculate", "boolean", "false")));
        }
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var result = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, result, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(expected, sink.Diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(result, ZipArchiveMode.Read, true);
        Assert.Contains(expected, sink.Diagnostics[0].Message, StringComparison.Ordinal);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Empty(sheet.Descendants(S + "dataValidation"));
        Assert.Empty(sheet.Descendants(X14 + "dataValidation"));
        Assert.Equal(2, SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "sheet").Count());
    }

    [Theory]
    [InlineData(UnsupportedContentHandling.Strict)]
    [InlineData(UnsupportedContentHandling.AllowLossy)]
    public async Task OverlongFilterIsRejectedBeforeItsOperandsAreClassified(UnsupportedContentHandling policy)
    {
        var source = "COM.MICROSOFT.FILTER([" + new string('a', 8192) + "];0;\"fallback\")";
        using var input = SpreadsheetValidationSourceTests.Source(source);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));

        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, Assert.Single(sink.Diagnostics).Code);
        Assert.Equal(0, budget.Current);
    }
}

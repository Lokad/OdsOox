using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetValidationTests
{
    internal static readonly XNamespace S = SpreadsheetPrintTests.S;
    internal static string Rule(string condition, string attributes, string children) =>
        "<table:content-validation table:name=\"Rule\" table:condition=\"" + System.Security.SecurityElement.Escape(condition) + "\" " + attributes + ">" + children + "</table:content-validation>";
    internal static string Table(string rows) => "<table:table table:name=\"Entry\"><table:table-column table:number-columns-repeated=\"4\"/>" + rows + "</table:table>";
    internal static MemoryStream Source(string rule, string rows) => SpreadsheetStyleTests.Package("", "",
        "<table:content-validations>" + rule + "</table:content-validations>" + Table(rows));
    internal const string Cell = "<table:table-cell table:content-validation-name=\"Rule\"/>";
    private static string Row(string cells) => "<table:table-row>" + cells + "</table:table-row>";

    [Theory]
    [InlineData("whole-number", "whole")]
    [InlineData("decimal-number", "decimal")]
    public async Task NumericKindsBoundsAndExistingValuesAreIndependent(string source, string native)
    {
        using var input = Source(Rule("of:cell-content-is-" + source + "() and cell-content-is-between(-.5, +12.50)", "", ""),
            Row("<table:table-cell table:content-validation-name=\"Rule\" office:value-type=\"float\" office:value=\"99\"/>"));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var validation = Single(zip);
            Assert.Equal(native, (string?)validation.Attribute("type")); Assert.Equal("between", (string?)validation.Attribute("operator"));
            Assert.Equal("-.5", validation.Element(S + "formula1")?.Value); Assert.Equal("+12.50", validation.Element(S + "formula2")?.Value);
            Assert.Equal("99", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "v").Single().Value);
            Assert.Equal("1", (string?)validation.Attribute("allowBlank")); Assert.Equal("0", (string?)validation.Attribute("showErrorMessage"));
        });
    }

    [Theory]
    [InlineData("<", "lessThan")]
    [InlineData(">", "greaterThan")]
    [InlineData("<=", "lessThanOrEqual")]
    [InlineData(">=", "greaterThanOrEqual")]
    [InlineData("=", "equal")]
    [InlineData("!=", "notEqual")]
    public async Task TextLengthComparisonsMapEveryOperator(string op, string native)
    {
        using var input = Source(Rule("cell-content-text-length() " + op + " 8", "table:allow-empty-cell=\"false\"", ""), Row(Cell));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var validation = Single(zip); Assert.Equal("textLength", (string?)validation.Attribute("type"));
            Assert.Equal(native, (string?)validation.Attribute("operator")); Assert.Equal("8", validation.Element(S + "formula1")?.Value);
            Assert.Equal("0", (string?)validation.Attribute("allowBlank")); Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
        });
    }

    [Theory]
    [InlineData("cell-content-text-length-is-between(1,5)", "textLength", "between")]
    [InlineData("cell-content-text-length-is-not-between(1,5)", "textLength", "notBetween")]
    [InlineData("cell-content-is-whole-number() and cell-content-is-not-between(1,5)", "whole", "notBetween")]
    [InlineData("cell-content-is-decimal-number() and cell-content() >= 1", "decimal", "greaterThanOrEqual")]
    public async Task NonBetweenAndUnprefixedConditionsKeepTheirMeaning(string source, string type, string op)
    {
        using var input = Source(Rule(source, "", ""), Row(Cell));
        await SpreadsheetCommentTests.Check(input, zip =>
        { var validation = Single(zip); Assert.Equal(type, (string?)validation.Attribute("type")); Assert.Equal(op, (string?)validation.Attribute("operator")); });
    }

    [Fact]
    public async Task LiteralBoundsIgnoreInertBaseAddressAndResolveTheNamespaceByUri()
    {
        var rule = Rule("calc:cell-content-is-whole-number() and cell-content() > 0",
            "xmlns:calc=\"urn:oasis:names:tc:opendocument:xmlns:of:1.2\" table:base-cell-address=\"$Entry.$D$4\"", "");
        using var input = Source(rule, Row(Cell)); await SpreadsheetCommentTests.Check(input, zip => Assert.Equal("0", Single(zip).Element(S + "formula1")?.Value));
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("warning")]
    [InlineData("information")]
    public async Task MessageFlagsWhitespaceEscapesAndErrorActionsAreNative(string style)
    {
        var children = "<table:help-message table:title=\"_x0041_ 🧮\" table:display=\"true\"><text:p> Enter <text:span>a</text:span><text:s text:c=\"2\"/>number<text:tab/>now </text:p><text:p>next<text:line-break/>line</text:p></table:help-message>"
            + "<table:error-message table:title=\"Invalid\" table:display=\"1\" table:message-type=\"" + style + "\"><text:p>Try again.</text:p></table:error-message>";
        using var input = Source(Rule("of:cell-content-text-length() > 0", "", children), Row(Cell));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var validation = Single(zip); Assert.Equal(style, (string?)validation.Attribute("errorStyle"));
            Assert.Equal("1", (string?)validation.Attribute("showInputMessage")); Assert.Equal("1", (string?)validation.Attribute("showErrorMessage"));
            Assert.Equal("_x005F_x0041_ 🧮", (string?)validation.Attribute("promptTitle"));
            Assert.Equal("Enter a  number_x0009_now_x000A_next_x000A_line", (string?)validation.Attribute("prompt"));
            Assert.Equal("Try again.", (string?)validation.Attribute("error"));
        });
    }

    [Fact]
    public async Task AbsentConditionPreservesPromptAndSuppressedMessages()
    {
        using var input = Source("<table:content-validation table:name=\"Rule\"><table:help-message table:title=\"Hint\"><text:p>Prompt</text:p></table:help-message><table:error-message><text:p>Error</text:p></table:error-message></table:content-validation>", Row(Cell));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var validation = Single(zip); Assert.Equal("none", (string?)validation.Attribute("type")); Assert.Null(validation.Element(S + "formula1"));
            Assert.Equal("0", (string?)validation.Attribute("showInputMessage")); Assert.Equal("0", (string?)validation.Attribute("showErrorMessage"));
            Assert.Equal("stop", (string?)validation.Attribute("errorStyle")); Assert.Equal("Prompt", (string?)validation.Attribute("prompt"));
        });
    }

    [Fact]
    public async Task RepeatedBlankBindingsCoalesceWithoutExpandingTheEntireGrid()
    {
        var row = "<table:table-row table:number-rows-repeated=\"1048576\"><table:table-cell table:content-validation-name=\"Rule\" table:number-columns-repeated=\"16384\"/></table:table-row>";
        using var input = Source(Rule("cell-content-text-length() < 10", "", ""), row);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            Assert.Equal("A1:XFD1048576", (string?)Single(zip).Attribute("sqref"));
            Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "row"));
        });
    }

    [Fact]
    public async Task AdjacentRowsJoinButGapsAndDifferentColumnSpansRemainDistinct()
    {
        using var input = Source(Rule("cell-content-text-length() < 10", "", ""), Row(Cell) + Row(Cell) + Row("") + Row(Cell)
            + Row(Cell.Replace("/>", " table:number-columns-repeated=\"2\"/>", StringComparison.Ordinal)));
        await SpreadsheetCommentTests.Check(input, zip => Assert.Equal(["A1:A2", "A4", "A5:B5"],
            SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").Select(v => (string?)v.Attribute("sqref"))));
    }

    [Fact]
    public async Task MergedAnchorAndCoveredCellBindingsKeepTheirAuthoredCoordinates()
    {
        using var input = Source(Rule("cell-content-text-length() < 10", "", ""), Row(
            "<table:table-cell table:number-columns-spanned=\"2\" table:content-validation-name=\"Rule\"/><table:covered-table-cell table:content-validation-name=\"Rule\"/>"));
        await SpreadsheetCommentTests.Check(input, zip => Assert.Equal(["A1", "B1"],
            SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").Select(v => (string?)v.Attribute("sqref"))));
    }

    [Theory]
    [InlineData("of:cell-content-is-in-list(\"Red\";\"Blue\")")]
    [InlineData("of:cell-content-is-date() and cell-content() > 0")]
    [InlineData("of:cell-content-is-time() and cell-content() < 1")]
    [InlineData("of:is-true-formula([.A1]>0)")]
    [InlineData("of:cell-content-is-whole-number() and cell-content() > [.A1]")]
    [InlineData("other:cell-content-text-length() < 10")]
    [InlineData("of:cell-content-is-whole-number() andcell-content() > 0")]
    [InlineData("of:cell-content-is-decimal-number() and cell-content() > 1e2")]
    [InlineData("of:cell-content-is-whole-number() and cell-content() > 0 or is-true-formula(TRUE())")]
    [InlineData("of:cell-content-text-length-is-between(1;5)")]
    public async Task UnsupportedConditionsRequireLossPermissionAndOmitBothRuleAndBinding(string condition)
    {
        var rule = Rule(condition, "xmlns:other=\"urn:other\"", "");
        using var strict = Source(rule, Row(Cell)); using var target = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(strict, target, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        using var lossy = Source(rule, Row(Cell)); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(2, sink.Diagnostics.Count); Assert.Equal("A1", sink.Diagnostics[1].Cell);
        output.Position = 0; using var zip = new ZipArchive(output); Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
    }

    [Theory]
    [InlineData("<table:content-validation/>")]
    [InlineData("<table:content-validation table:name=\"Rule\" table:allow-empty-cell=\"maybe\"/>")]
    [InlineData("<table:content-validation table:name=\"Rule\" table:display-list=\"descending\"/>")]
    [InlineData("<table:content-validation table:name=\"Rule\"><table:error-message table:message-type=\"macro\"/></table:content-validation>")]
    [InlineData("<table:content-validation table:name=\"Rule\"><table:help-message table:display=\"maybe\"/></table:content-validation>")]
    [InlineData("<table:content-validation table:name=\"Rule\"><table:help-message/><table:help-message/></table:content-validation>")]
    [InlineData("<table:content-validation table:name=\"Rule\"/><table:content-validation table:name=\"Rule\"/>")]
    [InlineData("<table:content-validation table:name=\"Other\"/>")]
    public async Task InvalidDefinitionsAndDanglingBindingsFailWithRefund(string rule)
    {
        using var input = Source(rule, Row(Cell)); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false, 255, true)]
    [InlineData(false, 256, false)]
    [InlineData(true, 224, true)]
    [InlineData(true, 225, false)]
    public async Task MessageBoundsFailWithoutTruncatingEvenWithLossPermission(bool error, int length, bool supported)
    {
        var element = error ? "error-message" : "help-message";
        using var input = Source(Rule("", "", "<table:" + element + "><text:p>" + new string('A', length) + "</text:p></table:" + element + ">"), Row(Cell));
        if (supported) { await SpreadsheetCommentTests.Check(input, zip => Assert.Equal(length, ((string?)Single(zip).Attribute(error ? "error" : "prompt"))?.Length)); }
        else
        {
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionDiagnosticCode.FormatLimit, failure.Diagnostic.Code); Assert.Equal(0, budget.Current);
        }
    }

    internal static XElement Single(ZipArchive zip) => SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").Single();

    [Theory]
    [InlineData(32, true)]
    [InlineData(33, false)]
    public async Task TitleCompatibilityBoundsPreserveExactTextOrFail(int length, bool supported)
    {
        using var input = Source(Rule("", "", "<table:help-message table:title=\"" + new string('T', length) + "\"/>"), Row(Cell));
        if (supported) { await SpreadsheetCommentTests.Check(input, zip => Assert.Equal(length, ((string?)Single(zip).Attribute("promptTitle"))?.Length)); }
        else
        {
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task MessageStylingRequiresLossPermissionAndRetainsItsPlainCharacters()
    {
        var rule = Rule("", "", "<table:help-message><text:p><text:span text:style-name=\"Rich\">plain</text:span></text:p></table:help-message>");
        using var strict = Source(rule, Row(Cell)); using var target = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(strict, target, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        using var lossy = Source(rule, Row(Cell)); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); output.Position = 0; using var zip = new ZipArchive(output);
        Assert.Equal("plain", (string?)Single(zip).Attribute("prompt")); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task InvalidMessageWhitespaceCannotBeSilentlyAccepted(string count)
    {
        using var input = Source(Rule("", "", "<table:help-message><text:p><text:s text:c=\"" + count + "\"/></text:p></table:help-message>"), Row(Cell));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("<table:content-validations/>")]
    [InlineData("<table:content-validations><table:content-validation table:name=\"A\"/></table:content-validations><table:content-validations><table:content-validation table:name=\"B\"/></table:content-validations>")]
    [InlineData("<table:table table:name=\"First\"/><table:content-validations><table:content-validation table:name=\"A\"/></table:content-validations>")]
    public async Task ValidationCollectionsRequireOneNonemptyCollectionBeforeTables(string body)
    {
        using var input = SpreadsheetStyleTests.Package("", "", body + Table(Row("<table:table-cell/>")));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ValidationsCoexistWithLiveHyperlinksAndCellNotesInSchemaOrder()
    {
        using var input = Source(Rule("cell-content-text-length() < 10", "", ""), Row("<table:table-cell table:content-validation-name=\"Rule\" office:value-type=\"string\"><office:annotation><text:p>note</text:p></office:annotation><text:p><text:a xlink:href=\"https://example.invalid/\">linked</text:a></text:p></table:table-cell>"));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var sheet = SpreadsheetPrintTests.Sheet(zip);
            Assert.Equal("A1", (string?)Single(zip).Attribute("sqref"));
            Assert.Single(sheet.Descendants(S + "hyperlink")); Assert.Single(sheet.Descendants(S + "legacyDrawing"));
            Assert.Equal("note", SpreadsheetCommentTests.Notes(zip).Descendants(S + "t").Single().Value);
        });
    }
}

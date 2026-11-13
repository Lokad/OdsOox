using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFilterTests
{
    internal static readonly XNamespace S = SpreadsheetPrintTests.S;
    internal const string Header = "<table:table-row><table:table-cell office:value-type=\"string\"><text:p>Name</text:p></table:table-cell><table:table-cell office:value-type=\"string\"><text:p>Amount</text:p></table:table-cell></table:table-row>";
    internal static string Term(int field, string op, string value, string type) => "<table:filter-condition table:field-number=\"" + field + "\" table:operator=\"" + System.Security.SecurityElement.Escape(op)
        + "\" table:value=\"" + System.Security.SecurityElement.Escape(value) + "\" table:data-type=\"" + type + "\"/>";
    internal static string Data(string value, string number, string attributes) => "<table:table-row " + attributes + "><table:table-cell office:value-type=\"string\"><text:p>" + value
        + "</text:p></table:table-cell><table:table-cell office:value-type=\"float\" office:value=\"" + number + "\"/></table:table-row>";
    internal static string Range(string condition, string attributes, string target) => "<table:database-range table:name=\"Data\" table:target-range-address=\"" + target + "\" " + attributes + ">"
        + (condition.Length == 0 ? "" : "<table:filter>" + condition + "</table:filter>") + "</table:database-range>";
    internal static MemoryStream Source(string rows, string condition, string attributes, string target) => SpreadsheetStyleTests.Package("", "",
        "<table:table table:name=\"Entry\"><table:table-column table:number-columns-repeated=\"2\"/>" + rows + "</table:table><table:database-ranges>" + Range(condition, attributes, target) + "</table:database-ranges>");
    internal static XElement Auto(ZipArchive zip) => SpreadsheetPrintTests.Sheet(zip).Elements(S + "autoFilter").Single();
    private static string Compare(ZipArchive zip) => Auto(zip).Descendants(S + "customFilter").Single().Attribute("val")?.Value ?? "";

    [Theory]
    [InlineData("=", "equal")]
    [InlineData("!=", "notEqual")]
    [InlineData(">", "greaterThan")]
    [InlineData("<", "lessThan")]
    [InlineData(">=", "greaterThanOrEqual")]
    [InlineData("<=", "lessThanOrEqual")]
    public async Task NumericCriteriaAndSavedVisibilityRemainIndependent(string op, string native)
    {
        using var input = Source(Header + Data("Red", "99", "") + Data("Blue", "2", "table:visibility=\"filter\""), Term(1, op, "+12.50", "number"),
            "table:display-filter-buttons=\"true\"", "$Entry.$A$1:.$B$3");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var sheet = SpreadsheetPrintTests.Sheet(zip); var filter = Auto(zip);
            Assert.Equal("A1:B3", (string?)filter.Attribute("ref")); Assert.Equal("1", (string?)sheet.Element(S + "sheetPr")?.Attribute("filterMode"));
            var column = filter.Element(S + "filterColumn"); Assert.Equal("1", (string?)column?.Attribute("colId"));
            Assert.Equal(native, (string?)column?.Descendants(S + "customFilter").Single().Attribute("operator")); Assert.Equal("+12.50", Compare(zip));
            Assert.Equal("1", (string?)sheet.Descendants(S + "row").Single(e => (string?)e.Attribute("r") == "3").Attribute("hidden"));
            Assert.Null(sheet.Descendants(S + "row").Single(e => (string?)e.Attribute("r") == "2").Attribute("hidden"));
            Assert.Equal("99", sheet.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "B2").Element(S + "v")?.Value);
            var name = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "definedName").Single();
            Assert.Equal("Data", (string?)name.Attribute("name")); Assert.Equal("'Entry'!$A$1:$B$3", name.Value);
        });
    }

    [Theory]
    [InlineData("=", "a~*b~?~~c", "equal")]
    [InlineData("!=", "a~*b~?~~c", "notEqual")]
    [InlineData("begins", "a~*b~?~~c*", "equal")]
    [InlineData("!begins", "a~*b~?~~c*", "notEqual")]
    [InlineData("ends", "*a~*b~?~~c", "equal")]
    [InlineData("!ends", "*a~*b~?~~c", "notEqual")]
    [InlineData("contains", "*a~*b~?~~c*", "equal")]
    [InlineData("!contains", "*a~*b~?~~c*", "notEqual")]
    public async Task TextOperatorsEscapeLiteralWildcardsBeforeAddingNativePatterns(string op, string value, string native)
    {
        using var input = Source(Header + Data("a*b?~c", "2", ""), Term(0, op, "a*b?~c", "text"), "table:display-filter-buttons=\"true\"", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip =>
        { Assert.Equal(value, Compare(zip)); Assert.Equal(native, (string?)Auto(zip).Descendants(S + "customFilter").Single().Attribute("operator")); });
    }

    [Theory]
    [InlineData("filter-and", "1")]
    [InlineData("filter-or", "0")]
    public async Task TwoNumericComparisonsPreserveTheirLogicalJoin(string group, string join)
    {
        var condition = "<table:" + group + ">" + Term(1, ">=", "1", "number") + Term(1, "<=", "10", "number") + "</table:" + group + ">";
        using var input = Source(Header + Data("Red", "5", ""), condition, "table:display-filter-buttons=\"true\"", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip =>
        { var filters = Auto(zip).Descendants(S + "customFilters").Single(); Assert.Equal(join, (string?)filters.Attribute("and")); Assert.Equal(2, filters.Elements().Count()); });
    }

    [Fact]
    public async Task NestedColumnConjunctionsAndSelectionDisjunctionsBecomeIndependentNativeFields()
    {
        var condition = "<table:filter-and><table:filter-or>" + Term(0, "=", "Red", "text") + Term(0, "=", "Blue", "text") + Term(0, "=", "Red", "text")
            + "</table:filter-or><table:filter-or><table:filter-and>" + Term(1, ">=", "1", "number") + Term(1, "<=", "10", "number")
            + "</table:filter-and></table:filter-or></table:filter-and>";
        using var input = Source(Header + Data("Red", "5", ""), condition, "table:display-filter-buttons=\"true\"", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var columns = Auto(zip).Elements(S + "filterColumn").ToArray(); Assert.Equal(2, columns.Length);
            Assert.Equal(["Blue", "Red"], columns[0].Descendants(S + "filter").Select(e => (string?)e.Attribute("val")));
            Assert.Equal("1", (string?)columns[1].Element(S + "customFilters")?.Attribute("and"));
        });
    }

    [Fact]
    public async Task SetItemsOverrideIgnoredOperatorAndValueAndKeepLiteralCharacters()
    {
        var condition = "<table:filter-condition table:field-number=\"0\" table:operator=\"match\" table:value=\"NaN\" table:data-type=\"number\"><table:filter-set-item table:value=\"Red\"/><table:filter-set-item table:value=\"_x0041_*?~\"/></table:filter-condition>";
        using var input = Source(Header + Data("Red", "5", ""), condition, "table:display-filter-buttons=\"true\"", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip => Assert.Equal(["Red", "_x005F_x0041_*?~"],
            Auto(zip).Descendants(S + "filter").Select(e => (string?)e.Attribute("val"))));
    }

    [Theory]
    [InlineData("empty", "equal")]
    [InlineData("!empty", "notEqual")]
    public async Task EmptyCellCriteriaIgnoreTheirAuthoredValue(string op, string native)
    {
        using var input = Source(Header + "<table:table-row><table:table-cell/></table:table-row>", Term(0, op, "ignored", "text"), "table:display-filter-buttons=\"true\"", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip =>
        { Assert.Equal("", Compare(zip)); Assert.Equal(native, (string?)Auto(zip).Descendants(S + "customFilter").Single().Attribute("operator")); });
    }

    [Fact]
    public async Task BlankOrTextSelectionsHaveAnExplicitNativeBlankFlag()
    {
        using var input = Source(Header + Data("Red", "5", ""), "<table:filter-or>" + Term(0, "empty", "", "text") + Term(0, "=", "Red", "text")
            + "</table:filter-or>", "table:display-filter-buttons=\"true\"", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip => Assert.Equal("1", (string?)Auto(zip).Element(S + "filterColumn")?.Element(S + "filters")?.Attribute("blank")));
    }

    [Fact]
    public async Task TextEqualityOrPatternUsesTwoCustomFiltersWithoutLosingTheEquality()
    {
        using var input = Source(Header + Data("Red", "5", ""), "<table:filter-or>" + Term(0, "=", "Red", "text") + Term(0, "begins", "Blue", "text")
            + "</table:filter-or>", "table:display-filter-buttons=\"true\"", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip => Assert.Equal(["Red", "Blue*"], Auto(zip).Descendants(S + "customFilter").Select(e => (string?)e.Attribute("val"))));
    }

    [Fact]
    public async Task AButtonOnlyFilterIsNotAnAppliedFilterAndAPlainDatabaseRangeIsAName()
    {
        using var input = Source(Header + Data("Red", "5", ""), "", "table:display-filter-buttons=\"true\"", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip =>
        { Assert.Empty(Auto(zip).Elements()); Assert.Null(SpreadsheetPrintTests.Sheet(zip).Element(S + "sheetPr")); });
        using var plain = Source(Header, "", "", "Entry.A1:B1");
        await SpreadsheetCommentTests.Check(plain, zip =>
        { Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Elements(S + "autoFilter")); Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "definedName")); });
    }

    [Fact]
    public async Task HiddenButtonsCoverUnfilteredFieldsToo()
    {
        using var input = Source(Header + Data("Red", "5", ""), Term(1, ">", "1", "number"), "", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip =>
        { var columns = Auto(zip).Elements(S + "filterColumn").ToArray(); Assert.Equal(2, columns.Length); Assert.All(columns, c => Assert.Equal("1", (string?)c.Attribute("hiddenButton"))); Assert.Empty(columns[0].Elements()); });
    }

    [Theory]
    [InlineData("match")]
    [InlineData("!match")]
    [InlineData("top values")]
    [InlineData("bottom percent")]
    public async Task UnsupportedPredicatesKeepOnlyRequestedButtonsWithLossDiagnostics(string op)
    {
        await Lossy(Source(Header + Data("Red", "5", ""), Term(0, op, "3", "text"), "table:display-filter-buttons=\"true\"", "Entry.A1:B2"),
            zip => { Assert.Empty(Auto(zip).Elements()); Assert.Null(SpreadsheetPrintTests.Sheet(zip).Element(S + "sheetPr")); });
    }

    [Theory]
    [InlineData("table:contains-header=\"false\"")]
    [InlineData("table:orientation=\"column\"")]
    public async Task UnsupportedRangeGeometryNeverTreatsADataRowAsAHeader(string attributes)
    {
        await Lossy(Source(Header, Term(1, ">", "1", "number"), attributes + " table:display-filter-buttons=\"true\"", "Entry.A1:B1"),
            zip => Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Elements(S + "autoFilter")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CrossColumnOrAndThreeNumericTestsDoNotProduceAWeakenedPredicate(bool cross)
    {
        var condition = cross ? "<table:filter-or>" + Term(0, "=", "Red", "text") + Term(1, ">", "1", "number") + "</table:filter-or>"
            : "<table:filter-and>" + Term(1, ">", "1", "number") + Term(1, "<", "10", "number") + Term(1, "!=", "5", "number") + "</table:filter-and>";
        await Lossy(Source(Header + Data("Red", "5", ""), condition, "table:display-filter-buttons=\"true\"", "Entry.A1:B2"), zip => Assert.Empty(Auto(zip).Elements()));
    }

    [Fact]
    public async Task CaseSensitiveTextRequiresLossButNumericCaseFlagsAreInert()
    {
        var text = Term(0, "=", "Red", "text").Replace("/>", " table:case-sensitive=\"true\"/>", StringComparison.Ordinal);
        await Lossy(Source(Header, text, "table:display-filter-buttons=\"true\"", "Entry.A1:B1"), zip => Assert.Empty(Auto(zip).Elements()));
        var number = Term(1, ">", "1", "number").Replace("/>", " table:case-sensitive=\"true\"/>", StringComparison.Ordinal);
        using var input = Source(Header + Data("Red", "5", ""), number, "table:display-filter-buttons=\"true\"", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip => Assert.Equal("1", Compare(zip)));
    }

    [Fact]
    public async Task SavedFilterRowsOutsideTheActiveDataAreaRequireLoss()
    {
        await Lossy(Source(Header + Data("Red", "5", "table:visibility=\"filter\""), "", "table:display-filter-buttons=\"true\"", "Entry.A1:B2"),
            zip => Assert.Equal("1", (string?)SpreadsheetPrintTests.Sheet(zip).Descendants(S + "row").Last().Attribute("hidden")));
    }

    [Fact]
    public async Task MixedComparisonTypesAreDiagnosedWithoutChangingTheStoredCell()
    {
        await Lossy(Source(Header + Data("Red", "5", ""), Term(0, ">", "1", "number"), "table:display-filter-buttons=\"true\"", "Entry.A1:B2"),
            zip => { Assert.Equal("1", Compare(zip)); Assert.Equal("Red", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "A2").Descendants(S + "t").Single().Value); });
    }

    [Theory]
    [InlineData("-1", "=", "1", "number")]
    [InlineData("2", "=", "1", "number")]
    [InlineData("0", ">", "one", "number")]
    [InlineData("0", ">", "1", "date")]
    public async Task InvalidFieldsAndNumbersFailWithRefund(string field, string op, string value, string type)
    {
        var condition = Term(0, op, value, type).Replace("field-number=\"0\"", "field-number=\"" + field + "\"", StringComparison.Ordinal);
        using var input = Source(Header, condition, "", "Entry.A1:B1"); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("INF")]
    [InlineData("-INF")]
    [InlineData("NaN")]
    [InlineData("1e99999")]
    public async Task NonfiniteFilterOperandsAreFormatLimitsUnderEitherPolicy(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(Header, Term(1, ">", value, "number"), "", "Entry.A1:B1");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task UndefinedTargetSheetAndDuplicateRangeNamesAreInvalid()
    {
        foreach (var body in new[]
        {
            "<table:database-ranges>" + Range("", "", "Missing.A1:B2") + "</table:database-ranges>",
            "<table:database-ranges>" + Range("", "", "Entry.A1:B2") + Range("", "", "Entry.A1:B2") + "</table:database-ranges>"
        })
        {
            using var input = SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Entry\"/>" + body);
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task DeepAlternatingSingleChildGroupsUseIterativeState()
    {
        var groups = Enumerable.Range(0, 2000).Select(i => i % 2 == 0 ? "filter-and" : "filter-or").ToArray();
        var condition = string.Concat(groups.Select(g => "<table:" + g + ">")) + Term(1, ">", "1", "number") + string.Concat(groups.Reverse().Select(g => "</table:" + g + ">"));
        using var input = Source(Header + Data("Red", "5", ""), condition, "table:display-filter-buttons=\"true\"", "Entry.A1:B2");
        await SpreadsheetCommentTests.Check(input, zip => Assert.Equal("1", Compare(zip)));
    }

    internal static async Task Lossy(MemoryStream input, Action<ZipArchive> inspect)
    {
        using var original = input; var bytes = input.ToArray(); using var target = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, target, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        using var lossy = new MemoryStream(bytes); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current); output.Position = 0; using var zip = new ZipArchive(output); inspect(zip);
    }
}

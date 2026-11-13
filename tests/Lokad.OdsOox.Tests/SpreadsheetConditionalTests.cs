using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetConditionalTests
{
    internal static readonly XNamespace S = SpreadsheetPrintTests.S;
    internal static string Map(string condition, string target) => "<style:map style:condition=\"" + System.Security.SecurityElement.Escape(condition) + "\" style:apply-style-name=\"" + target + "\"/>";
    internal static string Style(string name, string maps) => "<style:style style:name=\"" + name + "\" style:family=\"table-cell\">" + maps + "</style:style>";
    internal const string Common = "<office:styles><style:style style:name=\"Red\" style:family=\"table-cell\"><style:text-properties fo:color=\"#ff0000\"/></style:style><style:style style:name=\"Green\" style:family=\"table-cell\"><style:table-cell-properties fo:background-color=\"#00ff00\"/></style:style></office:styles>";
    internal static MemoryStream Source(string styles, string table) => SpreadsheetStyleTests.Package(Common, "<office:automatic-styles>" + styles + "</office:automatic-styles>", table);
    internal static string Table(string columns, string rows) => "<table:table table:name=\"Conditions\">" + columns + rows + "</table:table>";
    internal static string Row(string attributes, string cells) => "<table:table-row " + attributes + ">" + cells + "</table:table-row>";
    internal static string Cell(string attributes) => "<table:table-cell " + attributes + "/>";
    internal static XElement[] Bindings(ZipArchive zip) => SpreadsheetPrintTests.Sheet(zip).Descendants(S + "conditionalFormatting").ToArray();

    [Theory]
    [InlineData("<", "lessThan")]
    [InlineData(">", "greaterThan")]
    [InlineData("<=", "lessThanOrEqual")]
    [InlineData(">=", "greaterThanOrEqual")]
    [InlineData("=", "equal")]
    [InlineData("!=", "notEqual")]
    public async Task OrderedNativeRulesKeepExactOperandsAndOriginalValues(string op, string native)
    {
        var styles = Style("Guard", Map("of:cell-content() " + op + " +12.500000000000000001", "Red") + Map("cell-content()>0", "Green"));
        using var source = Source(styles, Table("<table:table-column/>", Row("", Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"99\""))));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var rules = Assert.Single(Bindings(zip)).Elements(S + "cfRule").ToArray();
            Assert.Equal([native, "greaterThan"], rules.Select(x => (string?)x.Attribute("operator")));
            Assert.Equal(["1", "2"], rules.Select(x => (string?)x.Attribute("priority")));
            Assert.All(rules, x => Assert.Equal("1", (string?)x.Attribute("stopIfTrue")));
            Assert.Equal("+12.500000000000000001", rules[0].Element(S + "formula")?.Value);
            Assert.Equal("99", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "v").Single().Value);
            var dxf = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "dxf").ToArray();
            Assert.Equal("FFFF0000", (string?)dxf[0].Descendants(S + "color").Single().Attribute("rgb"));
            Assert.Equal("FF00FF00", (string?)dxf[1].Descendants(S + "fgColor").Single().Attribute("rgb"));
        });
    }

    [Theory]
    [InlineData("cell-content-is-between(-.5, +12.50)", "between")]
    [InlineData("cell-content-is-not-between(-.5, +12.50)", "notBetween")]
    public async Task BlankWholeGridBindingDoesNotExpandCells(string condition, string op)
    {
        using var source = Source(Style("Guard", Map(condition, "Red")), Table("<table:table-column table:number-columns-repeated=\"16384\"/>",
            Row("table:number-rows-repeated=\"1048576\"", Cell("table:style-name=\"Guard\" table:number-columns-repeated=\"16384\""))));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var binding = Assert.Single(Bindings(zip)); Assert.Equal("A1:XFD1048576", (string?)binding.Attribute("sqref"));
            var rule = binding.Element(S + "cfRule"); Assert.Equal(op, (string?)rule?.Attribute("operator"));
            Assert.Equal(["-.5", "+12.50"], rule?.Elements(S + "formula").Select(x => x.Value));
            Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "row"));
        });
    }

    [Fact]
    public async Task EqualFixedFormatsRetainDifferentConditionalIdentities()
    {
        var styles = Style("First", Map("cell-content()>0", "Red")) + Style("Second", Map("cell-content()>0", "Green"));
        using var source = Source(styles, Table("<table:table-column table:number-columns-repeated=\"2\"/>", Row("", Cell("table:style-name=\"First\"") + Cell("table:style-name=\"Second\""))));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var bindings = Bindings(zip); Assert.Equal(["A1", "B1"], bindings.Select(x => (string?)x.Attribute("sqref")));
            Assert.Equal(["0", "1"], bindings.Select(x => (string?)x.Element(S + "cfRule")?.Attribute("dxfId")));
            Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
        });
    }

    [Fact]
    public async Task ExplicitCellsAndRowDefaultsMaskLowerColumnRulesWithoutEvaluatingValues()
    {
        var styles = Style("Column", Map("cell-content()>0", "Red")) + Style("Row", Map("cell-content()<0", "Green")) + Style("Plain", "");
        var columns = "<table:table-column table:default-cell-style-name=\"Column\" table:number-columns-repeated=\"2\"/>";
        var rows = Row("table:default-cell-style-name=\"Row\"", Cell("table:style-name=\"Plain\" office:value-type=\"float\" office:value=\"7\""))
            + Row("", Cell("office:value-type=\"float\" office:value=\"9\""));
        using var source = Source(styles, Table(columns, rows));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var bindings = Bindings(zip); Assert.Equal(["A1", "A1:XFD1", "A1:B1048576"], bindings.Select(x => (string?)x.Attribute("sqref")));
            var rules = bindings.SelectMany(x => x.Elements(S + "cfRule")).ToArray();
            Assert.Equal(["expression", "cellIs", "expression", "cellIs"], rules.Select(x => (string?)x.Attribute("type")));
            Assert.Equal(["TRUE", "0", "TRUE", "0"], rules.Select(x => x.Element(S + "formula")?.Value));
            Assert.Null(rules[0].Attribute("dxfId")); Assert.Equal(["7", "9"], SpreadsheetPrintTests.Sheet(zip).Descendants(S + "v").Select(x => x.Value));
        });
    }

    [Theory]
    [InlineData("is-true-formula([.A1]>0)")]
    [InlineData("cell-content()>1e2")]
    [InlineData("cell-content()=\"red\"")]
    public async Task UnsupportedMapOmitsTheWholeOrderedGroupInLossyMode(string condition)
    {
        var styles = Style("Guard", Map("cell-content()>0", "Red") + Map(condition, "Green"));
        using var input = Source(styles, Table("<table:table-column/>", Row("", Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"2\""))));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        input.Position = 0; using var lossy = new MemoryStream(); sink = new();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current); lossy.Position = 0; using var zip = new ZipArchive(lossy);
        Assert.Empty(Bindings(zip)); Assert.Equal("2", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "v").Single().Value);
    }

    [Fact]
    public async Task CommonTargetInheritanceResetsAndNumberFormatUseTheDeclaringScope()
    {
        var common = """
            <office:styles><number:number-style style:name="Amount"><number:number number:decimal-places="2"/></number:number-style>
            <style:style style:name="Parent" style:family="table-cell"><style:text-properties fo:font-weight="bold" fo:color="#112233"/>
            <style:table-cell-properties fo:border="0.75pt solid #123456" fo:background-color="#aabbcc"/></style:style>
            <style:style style:name="Target" style:family="table-cell" style:parent-style-name="Parent" style:data-style-name="Amount">
            <style:text-properties fo:font-weight="normal" style:text-underline-style="solid" style:text-underline-type="double"/></style:style></office:styles>
            """;
        var automatic = "<office:automatic-styles>" + Style("Guard", Map("alt:cell-content()>0", "Target").Replace("<style:map ", "<style:map xmlns:alt=\"urn:oasis:names:tc:opendocument:xmlns:of:1.2\" style:base-cell-address=\"$Conditions.$D$5\" ", StringComparison.Ordinal))
            + Style("Target", "<style:text-properties fo:color=\"#ff0000\"/>") + "<number:number-style style:name=\"Amount\"><number:number number:decimal-places=\"0\"/></number:number-style></office:automatic-styles>";
        using var input = SpreadsheetStyleTests.Package(common, automatic, Table("<table:table-column/>", Row("", Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"2\""))));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var format = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "dxf"));
            Assert.Equal("0", (string?)format.Descendants(S + "b").Single().Attribute("val"));
            Assert.Equal("double", (string?)format.Descendants(S + "u").Single().Attribute("val"));
            Assert.Equal("FF112233", (string?)format.Descendants(S + "color").First().Attribute("rgb"));
            Assert.Equal("FFAABBCC", (string?)format.Descendants(S + "fgColor").Single().Attribute("rgb"));
            Assert.Equal("0.00", (string?)format.Element(S + "numFmt")?.Attribute("formatCode"));
            Assert.All(format.Element(S + "border")?.Elements() ?? [], x => Assert.Equal("thin", (string?)x.Attribute("style")));
        });
    }

    [Theory]
    [InlineData("<style:map style:condition=\"cell-content()>0\"/>")]
    [InlineData("<style:map style:apply-style-name=\"Red\"/>")]
    [InlineData("<style:map style:condition=\"cell-content()>0\" style:apply-style-name=\"Missing\"/>")]
    [InlineData("<style:map style:condition=\"cell-content()>0\" style:apply-style-name=\"Automatic\"/>")]
    [InlineData("<style:map style:condition=\"cell-content()>0\" style:apply-style-name=\"Red\"><text:p>bad</text:p></style:map>")]
    public async Task MalformedMapsAndInvalidTargetsFailWithoutApparentSuccess(string map)
    {
        using var input = Source(Style("Guard", map) + Style("Automatic", ""), Table("<table:table-column/>", Row("", Cell("table:style-name=\"Guard\""))));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("<style:text-properties fo:font-size=\"20pt\"/>")]
    [InlineData("<style:text-properties fo:font-family=\"Courier New\"/>")]
    [InlineData("<style:paragraph-properties fo:text-align=\"center\"/>")]
    [InlineData("<style:table-cell-properties fo:border=\"2pt double #123456\"/>")]
    public async Task UnqualifiedConditionalFormattingNeedsExplicitLossPermission(string properties)
    {
        var targetProperties = properties.StartsWith("<style:text-properties ", StringComparison.Ordinal)
            ? properties.Replace("<style:text-properties ", "<style:text-properties fo:color=\"#ff0000\" ", StringComparison.Ordinal)
            : properties + "<style:text-properties fo:color=\"#ff0000\"/>";
        using var input = SpreadsheetStyleTests.Package("<office:styles>" + Style("Target", targetProperties) + "</office:styles>",
            "<office:automatic-styles>" + Style("Guard", Map("cell-content()>0", "Target")) + "</office:automatic-styles>",
            Table("<table:table-column/>", Row("", Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"5\""))));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); using var lossy = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current); lossy.Position = 0; using var zip = new ZipArchive(lossy);
        Assert.Single(Bindings(zip)); Assert.Equal("5", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "v").Single().Value);
    }

    [Fact]
    public async Task RowAndColumnConditionalDefaultsKeepSparseBlankBindings()
    {
        var styles = Style("Guard", Map("cell-content()>0", "Red"));
        using var input = Source(styles, Table("<table:table-column table:number-columns-repeated=\"16384\" table:default-cell-style-name=\"Guard\"/>",
            Row("table:number-rows-repeated=\"1048576\" table:default-cell-style-name=\"Guard\"", "")));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var bindings = Bindings(zip); Assert.Equal(2, bindings.Length);
            Assert.All(bindings, x => Assert.Equal("A1:XFD1048576", (string?)x.Attribute("sqref")));
            Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "row"));
        });
    }

    [Theory]
    [InlineData("+12.50", "-.5", "-.5", "+12.50")]
    [InlineData("-1", "-2.0", "-2.0", "-1")]
    [InlineData("1.000000000000000001", "1", "1", "1.000000000000000001")]
    [InlineData("-0.00", "+0", "-0.00", "+0")]
    public async Task ReversedBetweenEndpointsAreOrderedWithoutRoundingDecimalPrecision(string first, string second, string lower, string upper)
    {
        using var input = Source(Style("Guard", Map("cell-content-is-not-between(" + first + "," + second + ")", "Red")),
            Table("<table:table-column/>", Row("", Cell("table:style-name=\"Guard\""))));
        await SpreadsheetCommentTests.Check(input, zip => Assert.Equal([lower, upper], Assert.Single(Bindings(zip)).Descendants(S + "formula").Select(x => x.Value)));
    }
}

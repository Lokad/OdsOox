using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPageBreakTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("row", "before")] [InlineData("row", "after")]
    [InlineData("column", "before")] [InlineData("column", "after")]
    public async Task RepeatedBlankOccurrencesKeepEachInteriorBoundaryWithoutManufacturedCells(string axis, string side)
    {
        var rows = axis == "row" ? "<table:table-row/><table:table-row table:style-name=\"B\" table:number-rows-repeated=\"3\"/>" : "<table:table-row/>";
        var columns = axis == "column" ? "<table:table-column/><table:table-column table:style-name=\"B\" table:number-columns-repeated=\"3\"/>" : "";
        using var input = Source(Style("B", axis, "fo:break-" + side + "=\"page\"", ""), rows, columns);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Check(path, axis, side == "before" ? [2, 3, 4] : [3, 4, 5]);
            using var zip = ZipFile.OpenRead(path); var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            Assert.Empty(sheet.Descendants(S + "c")); Assert.Empty(sheet.Descendants(S + "row"));
        });
    }

    [Theory]
    [InlineData("row")] [InlineData("column")]
    public async Task NamedParentsDefaultsAndExplicitAutoKeepIndependentBeforeAfterPolicies(string axis)
    {
        var common = "<office:styles><style:default-style style:family=\"table-" + axis + "\"><style:table-" + axis + "-properties fo:break-after=\"page\"/></style:default-style>"
            + Style("Parent", axis, "fo:break-before=\"page\"", "")
            + Style("Child", axis, "fo:break-before=\"auto\"", "Parent") + "</office:styles>";
        var occurrences = "<table:table-" + axis + "/><table:table-" + axis + " table:style-name=\"Child\"/><table:table-" + axis + " table:style-name=\"Local\"/>";
        using var input = SpreadsheetStyleTests.Package(common, "<office:automatic-styles>" + Style("Local", axis, "fo:break-after=\"auto\"", "Parent") + "</office:automatic-styles>", Table(axis == "row" ? occurrences : "<table:table-row/>", axis == "column" ? occurrences : ""));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Check(path, axis, [2, 3]));
    }

    [Theory]
    [InlineData("row")] [InlineData("column")]
    public async Task AdjacentAfterAndBeforeDeclarationsShareOneBoundary(string axis)
    {
        var styles = Style("After", axis, "fo:break-after=\"page\"", "") + Style("Before", axis, "fo:break-before=\"page\"", "");
        var occurrences = "<table:table-" + axis + " table:style-name=\"After\"/><table:table-" + axis + " table:style-name=\"Before\"/>";
        using var input = Source(styles, axis == "row" ? occurrences : "<table:table-row/>", axis == "column" ? occurrences : "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Check(path, axis, [2]));
    }

    [Theory]
    [InlineData("row", 1023, true)] [InlineData("column", 1023, true)]
    [InlineData("row", 1025, true)] [InlineData("column", 1025, true)]
    [InlineData("row", 1026, false)] [InlineData("column", 1026, false)]
    public async Task TheNativeAxisBoundCountsDistinctBreaksBeforeExpandingBlankRepetitions(string axis, int count, bool supported)
    {
        var occurrences = "<table:table-" + axis + " table:style-name=\"B\" table:number-" + (axis == "row" ? "rows" : "columns") + "-repeated=\"" + count + "\"/>";
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(Style("B", axis, "fo:break-before=\"page\"", ""), axis == "row" ? occurrences : "<table:table-row/>", axis == "column" ? occurrences : "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var conversion = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            if (supported)
            {
                await conversion;
                var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
                try
                {
                    await File.WriteAllBytesAsync(path, output.ToArray()); Check(path, axis, Enumerable.Range(2, count - 1).ToArray());
                    var schema = TargetValidation.Validate(path);
                    // Published/SDK count bounds are 1022 rows / 1023 columns; pinned Excel
                    // retains 1024 live breaks on either axis. The standard XSD permits it.
                    if (count == 1025)
                    {
                        Assert.Equal(2, schema.Count);
                        Assert.All(schema, message => { Assert.Contains("MaxInclusive", message); Assert.Contains(axis == "row" ? "1022" : "1023", message); });
                    }
                    else { Assert.Empty(schema); }
                }
                finally { File.Delete(path); }
            }
            else { Assert.Equal(ConversionFailure.UnsupportedInput, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("row", "1048576")] [InlineData("column", "16384")]
    public async Task OuterGridEdgesDoNotCreateEmptyPagesOrExpandAnEmptyGrid(string axis, string limit)
    {
        var occurrences = "<table:table-" + axis + " table:style-name=\"Before\"/><table:table-" + axis + " table:number-" + (axis == "row" ? "rows" : "columns") + "-repeated=\"" + (int.Parse(limit, System.Globalization.CultureInfo.InvariantCulture) - 2) + "\"/><table:table-" + axis + " table:style-name=\"After\"/>";
        using var input = Source(Style("Before", axis, "fo:break-before=\"page\"", "") + Style("After", axis, "fo:break-after=\"page\"", ""), axis == "row" ? occurrences : "<table:table-row/>", axis == "column" ? occurrences : "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Check(path, axis, []));
    }

    [Theory]
    [InlineData("row", "always")] [InlineData("column", "PAGE")]
    [InlineData("row", "")] [InlineData("column", "page auto")]
    public async Task MalformedUnusedBreaksFailUnderEitherPolicy(string axis, string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(Style("Unused", axis, "fo:break-before=\"" + value + "\"", ""), "<table:table-row/>", "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("row")] [InlineData("column")]
    public async Task OnePropertyGroupCannotDeclareBothSidesEvenWhenBothAreAuto(string axis)
    {
        using var input = Source(Style("Unused", axis, "fo:break-before=\"auto\" fo:break-after=\"auto\"", ""), "<table:table-row/>", "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("row")] [InlineData("column")]
    public async Task ColumnFlowBreaksRemainDiagnosedAndOtherGeometrySurvives(string axis)
    {
        var dimension = axis == "row" ? "style:row-height=\"18pt\"" : "style:column-width=\"1in\"";
        var occurrence = "<table:table-" + axis + " table:style-name=\"B\"/>";
        using var input = Source(Style("B", axis, "fo:break-before=\"column\" " + dimension, ""), axis == "row" ? occurrence : "<table:table-row/>", axis == "column" ? occurrence : "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("Column-flow breaks", Assert.Single(sink.Diagnostics).Message); Assert.Equal(0, budget.Current);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Check(path, axis, []); using var zip = ZipFile.OpenRead(path); var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            Assert.Single(sheet.Descendants(S + (axis == "row" ? "row" : "col")));
        });
    }

    [Fact]
    public async Task NamespaceAliasesXmlWhitespaceAndEquivalentBeforeAfterGiveTheSameNativeBytes()
    {
        using var first = Source(Style("B", "row", "fo:break-before=\"page\"", ""), "<table:table-row/><table:table-row table:style-name=\"B\"/>", "");
        using var second = Source(Style("B", "row", "xmlns:f=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" f:break-after=\" page \"", ""), "<table:table-row table:style-name=\"B\"/><table:table-row/>", "");
        using var a = await SpreadsheetFormulaTests.Convert(first); using var b = await SpreadsheetFormulaTests.Convert(second); Assert.Equal(a.ToArray(), b.ToArray());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task BreakStorageRefundsEveryAdmissionAndCancellation(bool cancel)
    {
        var source = await FeatureFixtureSource.CreateAsync("manual-page-breaks.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }

    private static string Style(string name, string axis, string attributes, string parent) => "<style:style style:name=\"" + name + "\" style:family=\"table-" + axis + "\"" + (parent.Length == 0 ? "" : " style:parent-style-name=\"" + parent + "\"") + "><style:table-" + axis + "-properties " + attributes + "/></style:style>";
    private static string Table(string rows, string columns) => "<table:table table:name=\"Breaks\">" + columns + rows + "</table:table>";
    private static MemoryStream Source(string styles, string rows, string columns) => SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + styles + "</office:automatic-styles>", Table(rows, columns));
    private static void Check(string path, string axis, int[] boundaries)
    {
        var intent = JsonSerializer.SerializeToElement(new { sheet = "Breaks", pageBreaks = new { rows = axis == "row" ? boundaries : [], columns = axis == "column" ? boundaries : [] } });
        Assert.Empty(PageBreakExpectations.Check(path, intent));
    }
}

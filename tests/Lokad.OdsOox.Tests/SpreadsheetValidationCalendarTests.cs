using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetValidationCalendarTests
{
    [Theory]
    [InlineData("area", true)]
    [InlineData("area", false)]
    [InlineData("name", true)]
    [InlineData("name", false)]
    [InlineData("whole", true)]
    [InlineData("whole", false)]
    [InlineData("decimal", true)]
    [InlineData("decimal", false)]
    [InlineData("date", true)]
    [InlineData("date", false)]
    [InlineData("time", true)]
    [InlineData("time", false)]
    [InlineData("literal", true)]
    [InlineData("literal", false)]
    [InlineData("textLength", true)]
    [InlineData("textLength", false)]
    [InlineData("custom", true)]
    [InlineData("custom", false)]
    public async Task UsedNativeValueCriteriaRejectEarlyCalendarDomainsInEitherInputOrder(string kind, bool dateFirst)
    {
        foreach (var date in new[] { "1900-01-01", "1900-01-31", "1900-02-28" })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(kind, date, dateFirst, true); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
                var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
                Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, error.Diagnostic.Code);
                Assert.Equal(ConversionDiagnosticSeverity.Error, Assert.Single(sink.Diagnostics).Severity); Assert.Contains("date-system-aware", error.Message, StringComparison.Ordinal);
                Assert.Equal(0, budget.Current); Assert.False(budget.Disposed); Assert.True(input.CanRead); Assert.True(output.CanWrite);
                using var later = Source(kind, "1900-03-01", dateFirst, true); using var reusedOutput = new MemoryStream();
                await SpreadsheetConverter.ConvertAsync(later, reusedOutput, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
                Assert.True(reusedOutput.Length > 0); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData("area")]
    [InlineData("name")]
    [InlineData("whole")]
    [InlineData("decimal")]
    [InlineData("date")]
    [InlineData("time")]
    [InlineData("literal")]
    [InlineData("textLength")]
    [InlineData("custom")]
    public async Task MarchCalendarValuesRetainTheCommonNumericDomain(string kind)
    {
        using var input = Source(kind, "1900-03-01", true, true); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "c").ToDictionary(n => (string?)n.Attribute("r") ?? "");
        Assert.Equal("61", cells["A1"].Element(SpreadsheetPrintTests.S + "v")?.Value); Assert.Equal("61", cells["D1"].Element(SpreadsheetPrintTests.S + "v")?.Value);
        Assert.NotEmpty(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "dataValidation"));
    }

    [Theory]
    [InlineData("area")]
    [InlineData("name")]
    [InlineData("whole")]
    [InlineData("decimal")]
    [InlineData("date")]
    [InlineData("time")]
    [InlineData("literal")]
    [InlineData("prompt")]
    [InlineData("textLength")]
    [InlineData("custom")]
    public async Task UnusedCriteriaAndPromptsDoNotInventCalendarDependencies(string kind)
    {
        var bound = kind == "prompt";
        using var input = Source(kind, "1900-01-01", true, bound); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("1", SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "c").Single(n => (string?)n.Attribute("r") == "A1").Element(SpreadsheetPrintTests.S + "v")?.Value);
        Assert.Equal(bound ? 1 : 0, SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "dataValidation").Count());
    }

    private static MemoryStream Source(string kind, string date, bool dateFirst, bool bound)
    {
        var serial = (DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture).DayNumber - new DateOnly(1899, 12, 30).DayNumber).ToString(CultureInfo.InvariantCulture);
        var address = dateFirst ? "$Entry.$A$1" : "$Entry.$A$2";
        var condition = kind switch
        {
            "area" => "cell-content-is-in-list([" + address + "])",
            "name" => "cell-content-is-in-list(Choices)",
            "whole" => "cell-content-is-whole-number() and cell-content() = " + serial,
            "decimal" => "cell-content-is-decimal-number() and cell-content() = " + serial,
            "date" => "cell-content-is-date() and cell-content() = 61",
            "time" => "cell-content-is-time() and cell-content() < 1",
            "literal" => "cell-content-is-in-list(\"One\";\"Two\")",
            "textLength" => "cell-content-text-length() = 2",
            "custom" => "is-true-formula(TRUE())",
            "prompt" => "",
            _ => throw new ArgumentException(kind)
        };
        var binding = bound ? " table:content-validation-name=\"Rule\"" : "";
        var dateBinding = bound && kind is "whole" or "decimal" or "date" or "time" ? binding : "";
        var dateCell = "<table:table-cell office:value-type=\"date\" office:date-value=\"" + date + "\"" + dateBinding + "/>";
        var numeric = "<table:table-cell office:value-type=\"float\" office:value=\"" + serial + "\"" + binding + "/>";
        var rows = "<table:table-row>" + (dateFirst ? dateCell : "<table:table-cell/>") + "<table:table-cell table:number-columns-repeated=\"2\"/>" + numeric + "</table:table-row>"
            + (dateFirst ? "" : "<table:table-row>" + dateCell + "</table:table-row>");
        var names = kind == "name" ? "<table:named-expressions><table:named-range table:name=\"Choices\" table:cell-range-address=\"" + address + "\"/></table:named-expressions>" : "";
        return SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + SpreadsheetValidationTests.Rule(condition, "", "") + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + names);
    }
}

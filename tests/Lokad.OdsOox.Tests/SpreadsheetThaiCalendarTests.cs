using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ThaiCalendarFixture() : SemanticFeatureFixture("thai-calendar-dates.ods.xml",
    "features/thai-calendar-dates-expectations.json", ["content", "formats"]) { }

public sealed class SpreadsheetThaiCalendarTests(ThaiCalendarFixture fixture) : IClassFixture<ThaiCalendarFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("D01041E")]
    [InlineData("107041E")]
    public Task CalendarAndNumeralSystemAreCheckedIndependentlyOfDateValues(string locale) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml";
            const string date = "yyyy\"/\"mm\"/\"dd";
            var styles = SpreadsheetConversionTests.ReadXml(zip, part);
            var format = styles.Descendants(S + "numFmt").Single(node => (string?)node.Attribute("formatCode") == "[$-D07041E]" + date);
            format.SetAttributeValue("formatCode", $"[$-{locale}]{date}");
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/selected-styles.xml", "styles", styles);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Equal(["D1: date number format differs.", "D2: date number format differs.", "D3: date number format differs."],
            ContentExpectations.Check(path, expected, "formats"));
    });

    [Theory]
    [InlineData(null, "gregorian", "101041E", "combines Buddhist and Gregorian years")]
    [InlineData(null, "", "101041E", "combines Buddhist and Gregorian years")]
    [InlineData("\u0967", null, "107041E", "numeral transliteration")]
    public async Task UnsupportedCombinationsRequireLossPermission(string? numeral, string? secondCalendar, string locale, string diagnostic)
    {
        var transliteration = numeral is null ? "" : $" number:transliteration-format=\"{numeral}\"";
        var calendar = string.IsNullOrEmpty(secondCalendar) ? "" : $" number:calendar=\"{secondCalendar}\"";
        var secondYear = secondCalendar is null ? "" : $"<number:text> / </number:text><number:year{calendar} number:style=\"long\"/>";
        var styles = $"""
            <office:automatic-styles>
              <number:date-style style:name="N" number:language="th" number:country="TH"{transliteration}>
                <number:year number:calendar="buddhist" number:style="long"/>{secondYear}
              </number:date-style>
              <style:style style:name="D" style:family="table-cell" style:data-style-name="N"/>
            </office:automatic-styles>
            """;
        const string table = """
            <table:table table:name="Dates"><table:table-row>
              <table:table-cell table:style-name="D" office:value-type="date" office:date-value="2024-02-29"/>
            </table:table-row></table:table>
            """;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using (var input = SpreadsheetStyleTests.Package("", styles, table))
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        }

        output.SetLength(0);
        sink.Diagnostics.Clear();
        using (var input = SpreadsheetStyleTests.Package("", styles, table))
        {
            await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var nativeStyles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        var date = secondCalendar is null ? "yyyy" : "yyyy\" / \"yyyy";
        Assert.Equal($"[$-{locale}]{date}", (string?)Assert.Single(nativeStyles.Descendants(S + "numFmt")).Attribute("formatCode"));
        Assert.Equal("45351", Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v")).Value);
        Assert.Contains(sink.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.Ordinal));
    }
}

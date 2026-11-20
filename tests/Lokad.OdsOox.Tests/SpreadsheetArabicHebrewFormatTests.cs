using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ArabicHebrewFormatsFixture() : SemanticFeatureFixture("arabic-hebrew-formats.ods.xml",
    "features/arabic-hebrew-formats-expectations.json", ["content", "dates", "locales", "fractions"]) { }

public sealed class SpreadsheetArabicHebrewFormatTests(ArabicHebrewFormatsFixture fixture) : IClassFixture<ArabicHebrewFormatsFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("1013801")]
    [InlineData("2063801")]
    public Task ChangingNumeralsOrCalendarFailsOnlyTheDatePicture(string replacement) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml";
            const string picture = "yyyy\"/\"mm\"/\"dd";
            var styles = SpreadsheetConversionTests.ReadXml(zip, part);
            var format = styles.Descendants(S + "numFmt").Single(node => (string?)node.Attribute("formatCode") == "[$-2013801]" + picture);
            format.SetAttributeValue("formatCode", $"[$-{replacement}]{picture}");
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/selected-styles.xml", "styles", styles);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Equal("C1: date number format differs.", Assert.Single(ContentExpectations.Check(path, expected, "dates")));
        foreach (var intent in new[] { "content", "locales", "fractions" })
        { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    [Theory]
    [InlineData("ar-SA", "hijri", "\u0661", "2010401", "calendar")]
    [InlineData("he-IL", "jewish", null, "101040D", "calendar")]
    [InlineData("ar-SA", "gregorian", "\u06f1", "1010401", "numeral transliteration")]
    public async Task UnsupportedCalendarOrNumeralsRetainQualifiedFieldsOnlyWithLossPermission(
        string tag, string calendar, string? digit, string locale, string diagnostic)
    {
        var transliteration = digit is null ? "" : $" number:transliteration-format=\"{digit}\"";
        var styles = $"""
            <office:automatic-styles>
              <number:date-style style:name="N" number:rfc-language-tag="{tag}"{transliteration}>
                <number:year number:calendar="{calendar}" number:style="long"/>
              </number:date-style>
              <style:style style:name="D" style:family="table-cell" style:data-style-name="N"/>
            </office:automatic-styles>
            """;
        const string table = """
            <table:table table:name="Dates"><table:table-row>
              <table:table-cell table:style-name="D" office:value-type="date" office:date-value="2024-02-29"/>
            </table:table-row></table:table>
            """;
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using (var input = SpreadsheetStyleTests.Package("", styles, table))
        using (var output = new MemoryStream())
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, budget.Current);
        }

        sink.Diagnostics.Clear();
        using var lossyInput = SpreadsheetStyleTests.Package("", styles, table);
        using var lossyOutput = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(lossyInput, lossyOutput, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(lossyOutput, ZipArchiveMode.Read);
        var native = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        Assert.Equal($"[$-{locale}]yyyy", (string?)Assert.Single(native.Descendants(S + "numFmt")).Attribute("formatCode"));
        Assert.Equal("45351", Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v")).Value);
    }
}

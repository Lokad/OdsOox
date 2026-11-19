using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class JapaneseEraFixture() : SemanticFeatureFixture("japanese-era-dates.ods.xml",
    "features/japanese-era-dates-expectations.json", ["content", "formats"]) { }

public sealed class SpreadsheetJapaneseEraTests(JapaneseEraFixture fixture) : IClassFixture<JapaneseEraFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("[$-411]ge\" / \"mm\"-\"dd")]
    [InlineData("[$-411]gggee\" / \"mm\"-\"dd")]
    [InlineData("[$-411]ggg\"e\"\" / \"mm\"-\"dd")]
    [InlineData("[$-409]ggge\" / \"mm\"-\"dd")]
    public Task EraPicturesAreCheckedIndependentlyOfDateValues(string picture) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string canonical = "xl/styles.xml";
            var styles = SpreadsheetConversionTests.ReadXml(zip, canonical);
            var format = styles.Descendants(S + "numFmt").Single(node => (string?)node.Attribute("formatCode") == "[$-411]ggge\" / \"mm\"-\"dd");
            format.SetAttributeValue("formatCode", picture);
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", canonical, "xl/selected-styles.xml", "styles", styles);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Contains("A1: date number format differs.", ContentExpectations.Check(path, expected, "formats"));
    });

    [Fact]
    public Task DateSerialChangesLeaveEraPicturesIntact() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml";
            var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            var cell = sheet.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "A1");
            cell.SetElementValue(S + "v", "9856");
            zip.GetEntry(part)?.Delete();
            using var stream = zip.CreateEntry(part).Open();
            sheet.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Equal(["A1: numeric/cached value differs."], ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "formats"));
    });

    [Theory]
    [InlineData("ja", "JP", null, "411")]
    [InlineData("en", "US", "gengou", "409")]
    [InlineData("ja", "JP", "buddhist", "411")]
    [InlineData("zh", "CN", "ROC", "804")]
    [InlineData("zh", "TW", null, "404")]
    public async Task AnEraWithoutTheQualifiedCalendarAndLocaleRequiresLossPermission(string language, string country, string? calendar, string locale)
    {
        var calendarAttribute = calendar is null ? "" : $" number:calendar=\"{calendar}\"";
        var styles = $"""
            <office:automatic-styles>
              <number:date-style style:name="N" number:language="{language}" number:country="{country}">
                <number:era{calendarAttribute}/><number:year number:style="long"/>
              </number:date-style>
              <style:style style:name="D" style:family="table-cell" style:data-style-name="N"/>
            </office:automatic-styles>
            """;
        const string table = """
            <table:table table:name="Eras"><table:table-row>
              <table:table-cell table:style-name="D" office:value-type="date" office:date-value="1926-12-25"/>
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
        var expectedPicture = $"[$-{locale}]yyyy";
        var nativeStyles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        Assert.Equal(expectedPicture, (string?)Assert.Single(nativeStyles.Descendants(S + "numFmt")).Attribute("formatCode"));
        Assert.Equal("9856", Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v")).Value);
        Assert.Contains(sink.Diagnostics, item => item.Message.Contains("era field", StringComparison.Ordinal));
    }
}

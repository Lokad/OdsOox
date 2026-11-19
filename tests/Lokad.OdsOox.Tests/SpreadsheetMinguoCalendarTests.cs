using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class MinguoCalendarFixture() : SemanticFeatureFixture("minguo-calendar-dates.ods.xml",
    "features/minguo-calendar-dates-expectations.json", ["content", "formats"]) { }

public sealed class SpreadsheetMinguoCalendarTests(MinguoCalendarFixture fixture) : IClassFixture<MinguoCalendarFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public Task ReplacingMinguoYearsWithGregorianYearsOnlyFailsTheFormatIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml";
            var styles = SpreadsheetConversionTests.ReadXml(zip, part);
            var format = styles.Descendants(S + "numFmt").Single(node => (string?)node.Attribute("formatCode") == "[$-404]ee\" | \"yyyy\"/\"mm\"/\"dd");
            format.SetAttributeValue("formatCode", "[$-404]yyyy\" | \"yyyy\"/\"mm\"/\"dd");
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/selected-styles.xml", "styles", styles);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Equal(["F1: date number format differs.", "F2: date number format differs.", "F3: date number format differs.", "F4: date number format differs."],
            ContentExpectations.Check(path, expected, "formats"));
    });

    [Theory]
    [InlineData("year", "date", "date-value", "1911-12-31", "4383", "e")]
    [InlineData("era", "float", "value", "4383.5", "4383.5", "g")]
    public async Task EarlyMinguoValuesWithAnInheritedEraFieldRequireLossPermission(string field,
        string type, string attribute, string source, string serial, string token)
    {
        var automaticStyles = $"""
            <office:automatic-styles>
              <number:date-style style:name="N" number:language="zh" number:country="TW">
                <number:{field} number:calendar="ROC"/>
              </number:date-style>
              <style:style style:name="D" style:family="table-cell" style:data-style-name="N"/>
            </office:automatic-styles>
            """;
        var table = $"""
            <table:table table:name="Dates"><table:table-row table:default-cell-style-name="D">
              <table:table-cell office:value-type="{type}" office:{attribute}="{source}"/>
            </table:table-row></table:table>
            """;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using (var input = SpreadsheetStyleTests.Package("", automaticStyles, table))
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        }

        output.SetLength(0);
        sink.Diagnostics.Clear();
        using (var input = SpreadsheetStyleTests.Package("", automaticStyles, table))
        {
            await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var nativeStyles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        Assert.Equal($"[$-404]{token}", (string?)Assert.Single(nativeStyles.Descendants(S + "numFmt")).Attribute("formatCode"));
        Assert.Equal(serial, Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v")).Value);
        Assert.Contains(sink.Diagnostics, item => item.Cell == "A1" && item.Message.Contains("before 1912-01-01", StringComparison.Ordinal));
    }
}

using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPersianCalendarTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(" number:calendar=\"persian\"", "1160429", false)]
    [InlineData(" number:calendar=\"gregorian\"", "429", true)]
    [InlineData("", "429", true)]
    public async Task PersianDatesRequireOneCalendarAcrossDateFields(string monthCalendar, string locale, bool mixed)
    {
        var styles = $"""
            <office:automatic-styles>
              <number:date-style style:name="N" number:language="fa" number:country="IR">
                <number:year number:calendar="persian" number:style="long"/><number:text>-</number:text>
                <number:month{monthCalendar} number:style="long"/><number:text>-</number:text>
                <number:day number:calendar="persian" number:style="long"/>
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
        if (mixed)
        {
            using var strict = SpreadsheetStyleTests.Package("", styles, table);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(strict, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            output.SetLength(0);
            sink.Diagnostics.Clear();
        }

        using var input = SpreadsheetStyleTests.Package("", styles, table);
        var handling = mixed ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict;
        await SpreadsheetConverter.ConvertAsync(input, output, new(handling), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var nativeStyles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        Assert.Equal($"[$-{locale}]yyyy\"-\"mm\"-\"dd",
            (string?)Assert.Single(nativeStyles.Descendants(S + "numFmt")).Attribute("formatCode"));
        Assert.Equal("45351", Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v")).Value);
        if (mixed)
        {
            Assert.Contains(sink.Diagnostics, item => item.Message.Contains("combines Persian and Gregorian fields", StringComparison.Ordinal));
        }
        else { Assert.Empty(sink.Diagnostics); }
    }
}

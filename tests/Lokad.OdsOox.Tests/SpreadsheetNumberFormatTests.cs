using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetNumberFormatTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace SourceData = "urn:lokad:odsoox:source-data:1";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";

    [Theory]
    [InlineData("1900-01-01", "1")]
    [InlineData("1900-02-28", "59")]
    [InlineData("1900-03-01", "61")]
    [InlineData("1904-01-01", "1462")]
    [InlineData("2000-02-29", "36585")]
    [InlineData("2024-02-29", "45351")]
    [InlineData("2024-02-29T12:00:00", "45351.5")]
    [InlineData("2024-02-29T24:00:00", "45352")]
    [InlineData("2024-02-29T00:00:00.00000000000", "45351")]
    [InlineData("9999-12-31", "2958465")]
    public async Task CalendarDatesUseExplicit1900SystemWithoutInventingALeapDay(string date, string expected)
    {
        await WithOutput("", "", Table("<table:table-cell office:value-type=\"date\" office:date-value=\"" + date + "\"/>"), zip =>
        {
            var cell = Cell(zip);
            Assert.Equal("n", cell.Attribute("t")?.Value);
            Assert.Equal(expected, cell.Element(Main + "v")?.Value);
            Assert.Equal("0", Read(zip, "xl/workbook.xml").Root?.Element(Main + "workbookPr")?.Attribute("date1904")?.Value);
            Assert.Equal(date.Contains('T') ? "yyyy-mm-dd\"T\"hh:mm:ss.000" : "yyyy-mm-dd", Code(zip, cell));
        });
    }

    [Theory]
    [InlineData("PT0S", "0")]
    [InlineData("PT12H", "0.5")]
    [InlineData("PT90M", "0.0625")]
    [InlineData("PT36H", "1.5")]
    [InlineData("P1DT12H", "1.5")]
    [InlineData("-PT0S", "0")]
    [InlineData("PT000000000000000000000000000000000000000000000000000000000000000000012H", "0.5")]
    public async Task DurationsRetainElapsedDaysAndReceiveAnElapsedFormat(string duration, string expected)
    {
        await WithOutput("", "", Table("<table:table-cell office:value-type=\"time\" office:time-value=\"" + duration + "\"/>"), zip =>
        {
            var cell = Cell(zip);
            Assert.Equal(expected, cell.Element(Main + "v")?.Value);
            Assert.Equal("[h]:mm:ss.000", Code(zip, cell));
        });
    }

    [Fact]
    public async Task PercentagesAndCurrenciesKeepOriginalNumericPrecisionAndCurrencyUnits()
    {
        await WithOutput("", """
            <office:automatic-styles><number:currency-style style:name="Euro"><number:currency-symbol>€</number:currency-symbol><number:text> </number:text><number:number number:decimal-places="2" number:grouping="true"/></number:currency-style>
            <style:style style:name="Money" style:family="table-cell" style:data-style-name="Euro"/></office:automatic-styles>
            """, Table("""
            <table:table-cell office:value-type="percentage" office:value="1e-4"/>
            <table:table-cell office:value-type="currency" office:value="1234.5600" office:currency="USD"/>
            <table:table-cell table:style-name="Money" office:value-type="currency" office:value="42.125" office:currency="EUR" table:number-columns-repeated="2"/>
            """), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal(new[] { "1e-4", "1234.5600", "42.125", "42.125" }, cells.Select(c => c.Element(Main + "v")?.Value));
            Assert.Equal("0.00%", Code(zip, cells[0]));
            Assert.Equal("0.00 \"USD\"", Code(zip, cells[1]));
            Assert.Equal("\"€\"\" \"#,##0.00", Code(zip, cells[2]));
            Assert.Equal(new[] { null, "USD", "EUR", "EUR" }, cells.Select(c => c.Descendants(SourceData + "scalar").Single().Attribute(Office + "currency")?.Value));
            Assert.All(cells, cell => Assert.Equal("urn:lokad:odsoox:source-scalar:1", cell.Descendants(Main + "ext").Single().Attribute("uri")?.Value));
        });
    }

    [Theory]
    [InlineData("number-style", "<number:number number:decimal-places=\"2\" number:grouping=\"true\"/>", "#,##0.00")]
    [InlineData("number-style", "<number:number number:decimal-places=\"4\" number:min-decimal-places=\"2\" number:decimal-replacement=\"\" number:grouping=\"true\"/>", "#,##0.00##")]
    [InlineData("number-style", "<number:number number:decimal-places=\"2\"/><number:text> kg</number:text>", "0.00\" kg\"")]
    [InlineData("percentage-style", "<number:number number:decimal-places=\"2\"/><number:text>%</number:text>", "0.00%")]
    [InlineData("currency-style", "<number:currency-symbol number:language=\"th\" number:country=\"TH\">฿</number:currency-symbol><number:number number:decimal-places=\"2\"/>", "[$฿-41E]0.00")]
    [InlineData("number-style", "<number:fraction number:min-integer-digits=\"0\" number:min-numerator-digits=\"2\" number:min-denominator-digits=\"2\" number:max-denominator-value=\"99\"/>", "# ??/??")]
    [InlineData("number-style", """<number:number number:decimal-places="0" number:min-decimal-places="0" number:min-integer-digits="1"/>""", "0")]
    [InlineData("number-style", """<number:number number:decimal-places="0" number:min-decimal-places="0" number:min-integer-digits="1" number:grouping="true"/>""", "#,##0")]
    public async Task ThaiNumericPicturesRetainDigitsAndTypedValues(string family, string fields, string expected)
    {
        await WithOutput("", ThaiNumberStyles(family, fields, "th-TH", "๑"), Table(ThaiNumericCell), zip =>
        {
            var cell = Cell(zip);
            Assert.Equal("n", cell.Attribute("t")?.Value);
            Assert.Equal("-1234.125", cell.Element(Main + "v")?.Value);
            Assert.Equal("[$-D00041E]" + expected, Code(zip, cell));
        });
    }

    [Theory]
    [InlineData("number-style", "<number:scientific-number number:decimal-places=\"2\"/>", "th-TH", "๑", "[$-41E]0.00E+0")]
    [InlineData("number-style", "<number:number/>", "th-TH", "๑", "[$-41E]General")]
    [InlineData("number-style", "<number:number number:decimal-places=\"2\"/>", "en-GB", "๑", "[$-809]0.00")]
    [InlineData("number-style", "<number:number number:decimal-places=\"2\"/>", "th-TH", "1", "[$-41E]0.00")]
    [InlineData("number-style", "<number:fraction number:min-integer-digits=\"0\" number:min-numerator-digits=\"2\" number:min-denominator-digits=\"2\" number:max-denominator-value=\"99\" number:grouping=\"true\"/>", "th-TH", "๑", "[$-41E]#,### ??/??")]
    [InlineData("currency-style", "<number:currency-symbol number:language=\"en\" number:country=\"US\">$</number:currency-symbol><number:number number:decimal-places=\"2\"/>", "th-TH", "๑", "[$-41E]\"$\"0.00")]
    [InlineData("number-style", "<number:number number:decimal-places=\"0\"/><number:text> kg</number:text>", "th-TH", "๑", "[$-41E]0\" kg\"")]
    [InlineData("number-style", """<number:number number:decimal-places="0" number:min-integer-digits="5" number:grouping="true"/>""", "th-TH", "๑", "[$-41E]#,00,000")]
    public async Task ThaiNumericPicturesKeepDiagnosticsOutsideTheQualifiedProfile(string family, string fields,
        string language, string digit, string expected)
    {
        const string unsupported = "This numeral transliteration has no qualified mapping; Western digits are used.";
        var styles = ThaiNumberStyles(family, fields, language, digit);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var strict = SpreadsheetStyleTests.Package("", styles, Table(ThaiNumericCell));
        using var strictOutput = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            strict, strictOutput, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(unsupported, error.Diagnostic.Message);

        using var input = SpreadsheetStyleTests.Package("", styles, Table(ThaiNumericCell));
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message == unsupported);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Cell(zip);
        Assert.Equal("-1234.125", cell.Element(Main + "v")?.Value);
        Assert.Equal(expected, Code(zip, cell));
    }

    [Theory]
    [InlineData(false, false, "–", " กก.", true, true, "[$-D00041E]0.00\" กก.\";[RED][$-D00041E]\\(0.00\" กก.)\";\"– กก.\"")]
    [InlineData(true, true, "–", " กก.", true, true, "[$-D00041E]#,##0.00\" กก.\";[RED][$-D00041E]\\(#,##0.00\" กก.)\";\"– กก.\"")]
    [InlineData(true, true, "number", " กก.", true, true, "[$-D00041E]#,##0.00\" กก.\";[RED][$-D00041E]\\(#,##0.00\" กก.)\";[$-D00041E]#,##0.00\" กก.\"")]
    [InlineData(true, false, "–", " กก.", true, true, null)]
    [InlineData(false, false, "–", " กก.", false, true, null)]
    [InlineData(false, false, "–", " kg", true, true, null)]
    [InlineData(false, false, "—", " กก.", true, true, null)]
    [InlineData(false, false, "–", " กก.", true, false, null)]
    public async Task NamedThaiKilogramSectionsRequireMatchingMasksDigitsAndExactZero(bool grouped,
        bool negativeGrouped, string zero, string unit, bool negativeDigits, bool red, string? expected)
    {
        const string digits = """ number:transliteration-format="๑" number:transliteration-language="th" number:transliteration-country="TH" number:transliteration-style="short" """;
        static string Number(bool grouping) => $"""<number:number number:decimal-places="2" number:grouping="{(grouping ? "true" : "false")}"/>""";
        var sample = $"""
            <office:styles>
              <number:number-style style:name="ThPositive" style:volatile="true" number:language="th" number:country="TH"{digits}>
                {Number(grouped)}<number:text>{unit}</number:text>
              </number:number-style>
              <number:number-style style:name="ThNegative" style:volatile="true" number:language="th" number:country="TH"{(negativeDigits ? digits : "")}>
                {(red ? """<style:text-properties fo:color="#ff0000"/>""" : "")}
                <number:text>(</number:text>{Number(negativeGrouped)}<number:text>{unit})</number:text>
              </number:number-style>
              <number:number-style style:name="ThAmount" number:language="th" number:country="TH"{(zero == "number" ? digits : "")}>
                {(zero == "number" ? Number(grouped) + $"<number:text>{unit}</number:text>" : $"<number:text>{zero}{unit}</number:text>")}
                <style:map style:condition="value()&gt;0" style:apply-style-name="ThPositive"/>
                <style:map style:condition="value()&lt;0" style:apply-style-name="ThNegative"/>
              </number:number-style>
            </office:styles>
            """;
        const string styles = """
            <office:automatic-styles>
              <style:style style:name="Weight" style:family="table-cell" style:data-style-name="ThAmount"/>
            </office:automatic-styles>
            """;
        const string cellsXml = """
            <table:table-cell table:style-name="Weight" office:value-type="float" office:value="0.125"/>
            <table:table-cell table:style-name="Weight" office:value-type="float" office:value="-0.00390625" table:formula="of:=-[.A1]/32"/>
            <table:table-cell table:style-name="Weight" office:value-type="float" office:value="0" table:formula="of:=[.B1]*0"/>
            """;
        using var source = SpreadsheetStyleTests.Package(sample, styles, Table(cellsXml));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (expected is null)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
                source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output, new(expected is null ? UnsupportedContentHandling.AllowLossy
            : UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "0.125", "-0.00390625", "0" }, cells.Select(c => (string?)c.Element(Main + "v")));
        Assert.Equal("-A1/32", (string?)cells[1].Element(Main + "f"));
        Assert.Equal("B1*0", (string?)cells[2].Element(Main + "f"));
        Assert.All(cells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            if (expected is null) { Assert.DoesNotContain(';', Code(zip, cell)); }
            else { Assert.Equal(expected, Code(zip, cell)); }
        });
        if (expected is null) { Assert.NotEmpty(sink.Diagnostics); }
        else { Assert.Empty(sink.Diagnostics); }
    }

    [Theory]
    [InlineData(true, "long", "0", "TH", "short", """[$-D00041E]hh\:mm\:ss""", true)]
    [InlineData(true, "long", "3", "TH", "short", """[$-D00041E]hh\:mm\:ss.000""", true)]
    [InlineData(true, "long", "2", "TH", "short", """[$-41E]hh":"mm":"ss.00""", false)]
    [InlineData(false, "long", "0", "TH", "short", """[$-D00041E][hh]\:mm\:ss""", true)]
    [InlineData(false, "long", "3", "TH", "short", """[$-D00041E][hh]\:mm\:ss.000""", true)]
    [InlineData(false, "long", "2", "TH", "short", """[$-41E][hh]":"mm":"ss.00""", false)]
    [InlineData(false, "short", "0", "TH", "short", """[$-41E][h]":"mm":"ss""", false)]
    [InlineData(false, "long", "0", "GB", "short", """[$-41E][hh]":"mm":"ss""", false)]
    [InlineData(false, "long", "0", "TH", "long", """[$-41E][hh]":"mm":"ss""", false)]
    public Task ThaiTimePicturesRetainQualifiedClockAndElapsedDigits(bool truncate, string hourWidth, string precision,
        string transliterationCountry, string transliterationStyle, string expected, bool qualified)
        => AssertThaiTimePicture(truncate, $"""
            <number:hours number:style="{hourWidth}"/><number:text>:</number:text>
            <number:minutes number:style="long"/><number:text>:</number:text>
            <number:seconds number:style="long" number:decimal-places="{precision}"/>
            """, transliterationCountry, transliterationStyle, expected, qualified);

    [Theory]
    [InlineData(false, "long", "0", """[$-D00041E][mm]\:ss""", true)]
    [InlineData(false, "long", "3", """[$-D00041E][mm]\:ss.000""", true)]
    [InlineData(false, null, "3", """[$-D00041E][ss].000""", true)]
    [InlineData(true, "long", "3", """[$-41E]mm":"ss.000""", false)]
    [InlineData(false, "short", "3", """[$-41E][m]":"ss.000""", false)]
    [InlineData(false, "long", "2", """[$-41E][mm]":"ss.00""", false)]
    [InlineData(false, null, "0", """[$-41E][ss]""", false)]
    public Task ThaiElapsedPicturesRetainQualifiedTotalMinutesAndSeconds(bool truncate, string? minuteWidth, string precision,
        string expected, bool qualified)
    {
        var minutes = minuteWidth is null ? "" : $"""<number:minutes number:style="{minuteWidth}"/><number:text>:</number:text>""";
        var seconds = $"""<number:seconds number:style="long" number:decimal-places="{precision}"/>""";
        return AssertThaiTimePicture(truncate, minutes + seconds, "TH", "short", expected, qualified);
    }

    [Theory]
    [InlineData(false, """[$-41E]hh":"mm""")]
    [InlineData(true, """[$-41E]AM/PM" "h":"mm":"ss""")]
    public Task ThaiWallClockMinutesAndAmPmKeepDiagnosedFallback(bool amPm, string expected)
    {
        const string clock = """
            <number:hours number:style="long"/><number:text>:</number:text><number:minutes number:style="long"/>
            """;
        const string period = """<number:am-pm/><number:text> </number:text>""";
        const string seconds = """<number:text>:</number:text><number:seconds number:style="long"/>""";
        const string shortClock = """
            <number:hours/><number:text>:</number:text><number:minutes number:style="long"/>
            """;
        return AssertThaiTimePicture(true, amPm ? period + shortClock + seconds : clock, "TH", "short", expected, false);
    }

    [Theory]
    [InlineData(true, "0", "TH", """[$-D00041E]AM/PM\ hh\:mm\:ss""", true)]
    [InlineData(false, "0", "TH", """[$-D00041E]hh\:mm\:ss\ AM/PM""", true)]
    [InlineData(true, "3", "TH", """[$-D00041E]AM/PM\ hh\:mm\:ss.000""", true)]
    [InlineData(false, "3", "TH", """[$-D00041E]hh\:mm\:ss.000\ AM/PM""", true)]
    [InlineData(false, "2", "TH", """[$-D00041E]hh:mm:ss.00\ AM/PM""", true)]
    [InlineData(true, "2", "TH", """[$-41E]AM/PM" "hh":"mm":"ss.00""", false)]
    [InlineData(true, "0", "GB", """[$-41E]AM/PM" "hh":"mm":"ss""", false)]
    public Task ThaiMeridiemClocksRequirePaddedWrappedSecondsAndExactPrecision(bool leadingPeriod, string precision,
        string transliterationCountry, string expected, bool qualified)
    {
        var clock = $"""
            <number:hours number:style="long"/><number:text>:</number:text><number:minutes number:style="long"/>
            <number:text>:</number:text><number:seconds number:style="long" number:decimal-places="{precision}"/>
            """;
        const string period = "<number:am-pm/>";
        const string space = "<number:text> </number:text>";
        var roundingLoss = qualified && precision == "2"
            ? "Excel and Calc can round hundredth-second displays differently in this Thai clock picture."
            : null;
        return AssertExplicitTimePicture(("th", "TH", "๑"), true,
            leadingPeriod ? period + space + clock : clock + space + period,
            transliterationCountry, "short", expected, qualified, roundingLoss);
    }

    [Theory]
    [InlineData(false, 0, false, "0%")]
    [InlineData(true, 1, false, "0.0%")]
    [InlineData(false, 2, false, "0.00%")]
    [InlineData(true, 2, true, "#,##0.00%")]
    public Task BurmesePercentagesKeepTheNumericPictureAndFormula(bool named, int precision, bool grouping, string expected)
    {
        var picture = $"""
            <number:percentage-style style:name="BurmesePercent" number:language="my" number:country="MM"
                number:transliteration-format="၁" number:transliteration-language="my"
                number:transliteration-country="MM" number:transliteration-style="short">
              <number:number number:decimal-places="{precision}" number:grouping="{(grouping ? "true" : "false")}"/><number:text>%</number:text>
            </number:percentage-style>
            """;
        const string style = """<style:style style:name="Percent" style:family="table-cell" style:data-style-name="BurmesePercent"/>""";
        const string cells = """
            <table:table-cell table:style-name="Percent" office:value-type="percentage" office:value="0.125"/>
            <table:table-cell table:style-name="Percent" office:value-type="percentage" office:value="-0.125" table:formula="of:=-[.A1]"/>
            """;
        return WithOutput(named ? "<office:styles>" + picture + "</office:styles>" : "",
            "<office:automatic-styles>" + (named ? "" : picture) + style + "</office:automatic-styles>", Table(cells), zip =>
            {
                var output = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
                Assert.Equal(new[] { "0.125", "-0.125" }, output.Select(cell => cell.Element(Main + "v")?.Value));
                Assert.Equal("-A1", output[1].Element(Main + "f")?.Value);
                Assert.All(output, cell =>
                {
                    Assert.Equal("n", cell.Attribute("t")?.Value);
                    Assert.Equal("[$-10000455]" + expected, Code(zip, cell));
                });
            });
    }

    [Theory]
    [InlineData("MM", true, 2, "[$-455]%0.00")]
    [InlineData("MM", false, 3, "[$-455]0.000%")]
    [InlineData("IN", false, 2, "[$-455]0.00%")]
    public async Task BurmesePercentagesDiagnoseUnqualifiedPicturesAndTransliterationLocales(string region,
        bool prefix, int precision, string expected)
    {
        const string diagnostic = "This numeral transliteration has no qualified mapping; Western digits are used.";
        const string percent = "<number:text>%</number:text>";
        var styles = $"""
            <office:automatic-styles>
              <number:percentage-style style:name="BurmesePercent" number:rfc-language-tag="my-MM"
                  number:transliteration-format="၁" number:transliteration-language="my"
                  number:transliteration-country="{region}" number:transliteration-style="short">
                {(prefix ? percent : "")}<number:number number:decimal-places="{precision}"/>{(prefix ? "" : percent)}
              </number:percentage-style>
              <style:style style:name="Percent" style:family="table-cell" style:data-style-name="BurmesePercent"/>
            </office:automatic-styles>
            """;
        var cells = Table("""<table:table-cell table:style-name="Percent" office:value-type="percentage" office:value="-0.125"/>""");
        using var source = SpreadsheetStyleTests.Package("", styles, cells);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(diagnostic, Assert.Single(sink.Diagnostics).Message);

        source.Position = 0;
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(diagnostic, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Cell(zip);
        Assert.Equal("-0.125", cell.Element(Main + "v")?.Value);
        Assert.Equal(expected, Code(zip, cell));
    }

    [Theory]
    [InlineData(true, "0", "MM", """[$-10000455]hh\:mm\:ss""", true)]
    [InlineData(true, "3", "MM", """[$-10000455]hh\:mm\:ss.000""", true)]
    [InlineData(false, "0", "MM", """[$-10000455][hh]\:mm\:ss""", true)]
    [InlineData(false, "3", "MM", """[$-10000455][hh]\:mm\:ss.000""", true)]
    [InlineData(true, "2", "MM", """[$-455]hh":"mm":"ss.00""", false)]
    [InlineData(true, "0", "TH", """[$-455]hh":"mm":"ss""", false)]
    public Task BurmeseTimePicturesRequireExplicitDigitsAndQualifiedSeconds(bool truncate, string? precision,
        string transliterationCountry, string expected, bool qualified)
    {
        const string clock = """
            <number:hours number:style="long"/><number:text>:</number:text>
            <number:minutes number:style="long"/>
            """;
        var seconds = precision is null ? "" : $"""
            <number:text>:</number:text><number:seconds number:style="long" number:decimal-places="{precision}"/>
            """;
        return AssertExplicitTimePicture(("my", "MM", "၁"), truncate, clock + seconds, transliterationCountry, "short", expected, qualified);
    }

    [Theory]
    [InlineData(true, "long", null, null, """[$-10000455]hh\:mm""", true)]
    [InlineData(false, "long", null, null, """[$-10000455][hh]\:mm""", true)]
    [InlineData(true, "long", null, false, """[$-10000455]hh\:mm\ AM/PM""", true)]
    [InlineData(true, "long", "0", false, """[$-10000455]hh\:mm\:ss\ AM/PM""", true)]
    [InlineData(true, "long", "3", false, """[$-10000455]hh\:mm\:ss.000\ AM/PM""", true)]
    [InlineData(true, "long", "2", false, """[$-10000455]hh:mm:ss.00\ AM/PM""", true)]
    [InlineData(true, "long", "0", true, """[$-455]AM/PM" "hh":"mm":"ss""", false)]
    [InlineData(true, "short", null, null, """[$-455]h":"mm""", false)]
    [InlineData(true, "short", "0", false, """[$-455]h":"mm":"ss" "AM/PM""", false)]
    public Task BurmeseTimePicturesRetainPaddedMinutesAndTrailingMeridiem(bool truncate, string hourWidth,
        string? precision, bool? leadingPeriod, string expected, bool qualified)
    {
        var clock = $"""
            <number:hours number:style="{hourWidth}"/><number:text>:</number:text>
            <number:minutes number:style="long"/>
            """;
        var seconds = precision is null ? "" : $"""
            <number:text>:</number:text><number:seconds number:style="long" number:decimal-places="{precision}"/>
            """;
        const string period = "<number:am-pm/>";
        const string space = "<number:text> </number:text>";
        var fields = leadingPeriod switch
        {
            true => period + space + clock + seconds,
            false => clock + seconds + space + period,
            null => clock + seconds
        };
        var roundingLoss = qualified && precision == "2"
            ? "Excel and Calc can round hundredth-second displays differently in this Burmese clock picture."
            : null;
        return AssertExplicitTimePicture(("my", "MM", "၁"), truncate, fields, "MM", "short", expected, qualified, roundingLoss);
    }

    [Fact]
    public async Task NamedBurmeseTrailingMeridiemHundredthsKeepEditablePictureWithRoundingDiagnostic()
    {
        const string diagnostic = "Excel and Calc can round hundredth-second displays differently in this Burmese clock picture.";
        const string namedStyles = """
            <office:styles>
              <number:time-style style:name="BurmeseHundredths" number:language="my" number:country="MM"
                number:transliteration-format="၁" number:transliteration-language="my"
                number:transliteration-country="MM" number:transliteration-style="short">
                <number:hours number:style="long"/><number:text>:</number:text>
                <number:minutes number:style="long"/><number:text>:</number:text>
                <number:seconds number:style="long" number:decimal-places="2"/>
                <number:text> </number:text><number:am-pm/>
              </number:time-style>
            </office:styles>
            """;
        const string styles = """
            <office:automatic-styles>
              <style:style style:name="Clock" style:family="table-cell" style:data-style-name="BurmeseHundredths"/>
            </office:automatic-styles>
            """;
        const string cells = """
            <table:table-cell table:style-name="Clock" office:value-type="time" office:time-value="PT00H01M24.375S"/>
            <table:table-cell table:style-name="Clock" office:value-type="time" office:time-value="PT00H01M24.375S"
                table:formula="of:=[.A1]*1"/>
            """;
        using var source = SpreadsheetStyleTests.Package(namedStyles, styles, Table(cells));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(diagnostic, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, output.Length);

        source.Position = 0;
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(diagnostic, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var written = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(2, written.Length);
        Assert.All(written, cell =>
        {
            Assert.Equal("n", cell.Attribute("t")?.Value);
            Assert.Equal("0.0009765625", cell.Element(Main + "v")?.Value);
            Assert.Equal("""[$-10000455]hh:mm:ss.00\ AM/PM""", Code(zip, cell));
        });
        Assert.Equal("A1*1", written[1].Element(Main + "f")?.Value);
        Assert.Equal(0, budget.Current);
    }

    private static Task AssertThaiTimePicture(bool truncate, string fields, string transliterationCountry,
        string transliterationStyle, string expected, bool qualified)
        => AssertExplicitTimePicture(("th", "TH", "๑"), truncate, fields, transliterationCountry, transliterationStyle, expected, qualified);

    private static async Task AssertExplicitTimePicture((string Language, string Country, string Digit) locale,
        bool truncate, string fields, string transliterationCountry, string transliterationStyle, string expected, bool qualified,
        string? displayLoss = null)
    {
        const string unsupported = "This numeral transliteration has no qualified mapping; Western digits are used.";
        var diagnostic = qualified ? displayLoss : unsupported;
        var styles = $"""
            <office:automatic-styles>
              <number:time-style style:name="N" number:language="{locale.Language}" number:country="{locale.Country}"
                  number:truncate-on-overflow="{(truncate ? "true" : "false")}" number:transliteration-format="{locale.Digit}"
                  number:transliteration-language="{locale.Language}" number:transliteration-country="{transliterationCountry}"
                  number:transliteration-style="{transliterationStyle}">
                {fields}
              </number:time-style>
              <style:style style:name="ThaiTime" style:family="table-cell" style:data-style-name="N"/>
            </office:automatic-styles>
            """;
        const string time = """
            <table:table-cell table:style-name="ThaiTime" office:value-type="time" office:time-value="PT108H00M00S"/>
            """;
        using var source = SpreadsheetStyleTests.Package("", styles, Table(time));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (diagnostic is not null)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            Assert.Equal(diagnostic, Assert.Single(sink.Diagnostics).Message);
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output,
            new(diagnostic is null ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Cell(zip);
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("4.5", cell.Element(Main + "v")?.Value);
        Assert.Equal(expected, Code(zip, cell));
        if (diagnostic is null) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Equal(diagnostic, Assert.Single(sink.Diagnostics).Message); }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(true, true, true, true, "buddhist", """[$-D07041E]"พุทธศักราช"\ yyyy\-mm\-dd\ hh\:mm\:ss""")]
    [InlineData(true, false, true, true, "buddhist", """[$-D07041E]"พ.ศ."\ yyyy\-mm\-dd\ hh\:mm\:ss""")]
    [InlineData(false, true, true, true, "buddhist", """[$-107041E]"พุทธศักราช"\ yyyy\-mm\-dd\ hh\:mm\:ss""")]
    [InlineData(true, true, false, true, "buddhist", """[$-D07041E]"พุทธศักราช"\ yyyy\-mm\-dd""")]
    [InlineData(true, true, true, true, "gregorian", null)]
    [InlineData(true, true, true, false, "buddhist", null)]
    [InlineData(false, false, true, true, "buddhist", null)]
    public async Task ThaiBuddhistEraPicturesKeepQualifiedLiteralCaptionsAndTypedDates(bool thaiDigits, bool longEra,
        bool showClock, bool leading, string monthCalendar, string? expected)
    {
        const string unsupported = "An era field requires an explicit Japanese calendar in ja-JP or a Minguo calendar in zh-TW. The field is omitted.";
        const string clock = """
            <number:text> </number:text><number:hours number:style="long"/><number:text>:</number:text>
            <number:minutes number:style="long"/><number:text>:</number:text><number:seconds number:style="long"/>
            """;
        const string digits = """number:transliteration-format="๑" number:transliteration-language="th" number:transliteration-country="TH" number:transliteration-style="short" """;
        var era = $"""<number:era number:calendar="buddhist" number:style="{(longEra ? "long" : "short")}"/>""";
        var styles = $"""
            <office:automatic-styles>
              <number:date-style style:name="N" number:language="th" number:country="TH" {(thaiDigits ? digits : "")}>
                {(leading ? era + "<number:text> </number:text>" : "")}
                <number:year number:style="long" number:calendar="buddhist"/><number:text>-</number:text>
                <number:month number:style="long" number:calendar="{monthCalendar}"/><number:text>-</number:text>
                <number:day number:style="long" number:calendar="buddhist"/>
                {(showClock ? clock : "")}{(leading ? "" : era)}
              </number:date-style>
              <style:style style:name="ThaiDate" style:family="table-cell" style:data-style-name="N"/>
            </office:automatic-styles>
            """;
        const string date = """
            <table:table-cell table:style-name="ThaiDate" office:value-type="date" office:date-value="2024-02-29T12:00:00"/>
            """;
        using var source = SpreadsheetStyleTests.Package("", styles, Table(date));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (expected is null)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            Assert.Equal(unsupported, Assert.Single(sink.Diagnostics).Message);
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output,
            new(expected is null ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Cell(zip);
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("45351.5", cell.Element(Main + "v")?.Value);
        if (expected is null)
        {
            var locale = thaiDigits ? "[$-D07041E]" : "[$-107041E]";
            var prefix = leading ? "\" \"" : "";
            Assert.Equal(locale + prefix + "yyyy\"-\"mm\"-\"dd\" \"hh\":\"mm\":\"ss", Code(zip, cell));
            Assert.Equal(unsupported, Assert.Single(sink.Diagnostics).Message);
        }
        else
        {
            Assert.Equal(expected, Code(zip, cell));
            Assert.Empty(sink.Diagnostics);
        }
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task NativeThaiBahtTokenKeepsTheMixedScriptFontDiagnostic()
    {
        const string fields = """
            <number:currency-symbol number:language="th" number:country="TH">฿</number:currency-symbol>
            <number:number number:decimal-places="2"/>
            """;
        var styles = ThaiNumberStyles("currency-style", fields, "th-TH", "๑").Replace(
            """style:data-style-name="N"/>""", """
            style:data-style-name="N"><style:text-properties fo:font-family="Arial"
              style:font-family-complex="Loma"/></style:style>
            """, StringComparison.Ordinal);
        using var source = SpreadsheetStyleTests.Package("", styles, Table(ThaiNumericCell));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal("Different script fonts within a native number/text picture require one cell font; Latin formatting is retained.",
            Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal("[$-D00041E][$฿-41E]0.00", Code(zip, Cell(zip)));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public Task ThaiWholeNumberDigitsKeepTheSplitFontLossDiagnostic() => AssertThaiWholeNumberSplitFontAsync(false, "0");

    [Fact]
    public Task ThaiGroupedWholeNumberDigitsKeepTheSplitFontLossDiagnostic() => AssertThaiWholeNumberSplitFontAsync(true, "#,##0");

    private static async Task AssertThaiWholeNumberSplitFontAsync(bool grouped, string mask)
    {
        var fields = $"""
            <number:number number:decimal-places="0" number:min-decimal-places="0" number:min-integer-digits="1" number:grouping="{(grouped ? "true" : "false")}"/>
            """;
        const string message = "Different script fonts within a native number/text picture require one cell font; Latin formatting is retained.";
        var styles = ThaiNumberStyles("number-style", fields, "th-TH", "๑").Replace(
            """style:data-style-name="N"/>""", """
            style:data-style-name="N"><style:text-properties fo:font-family="FreeSerif"
              style:font-family-complex="Loma"/></style:style>
            """, StringComparison.Ordinal);
        using var source = SpreadsheetStyleTests.Package("", styles, Table(ThaiNumericCell));
        using var refused = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, refused, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);

        source.Position = 0;
        using var target = new MemoryStream();
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read);
        var cell = Cell(zip);
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("-1234.125", cell.Element(Main + "v")?.Value);
        Assert.Equal("[$-D00041E]" + mask, Code(zip, cell));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("hi", "IN", "१", "4000439")]
    [InlineData("mr", "IN", "१", "400044E")]
    [InlineData("ne", "NP", "१", "4000461")]
    [InlineData("bn", "IN", "১", "5000445")]
    [InlineData("bn", "BD", "১", "5000845")]
    public async Task IndicDigitsPreserveNumericDecimalPercentageAndClockCells(string language, string country, string digit, string lcid)
    {
        const string number = """<number:number number:decimal-places="2"/>""";
        const string clock = """
            <number:hours number:style="long"/><number:text>:</number:text>
            <number:minutes number:style="long"/><number:text>:</number:text>
            <number:seconds number:style="long"/>
            """;
        var styles = "<office:automatic-styles>"
            + IndicStyle("N", "number", number, language, country, digit, "short")
            + IndicStyle("P", "percentage", number + "<number:text>%</number:text>", language, country, digit, "short")
            + IndicStyle("T", "time", clock, language, country, digit, "short")
            + "</office:automatic-styles>";
        await WithOutput("", styles, Table("""
            <table:table-cell table:style-name="CellN" office:value-type="float" office:value="-269.75"/>
            <table:table-cell table:style-name="CellP" office:value-type="percentage" office:value="0.8125"/>
            <table:table-cell table:style-name="CellT" office:value-type="time" office:time-value="PT21H45M35S"/>
            """), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal(new[] { $"[$-{lcid}]0.00", $"[$-{lcid}]0.00%", $"[$-{lcid}]hh:mm:ss" }, cells.Select(c => Code(zip, c)));
            Assert.All(cells, cell => Assert.Equal("n", cell.Attribute("t")?.Value));
            Assert.Equal("-269.75", cells[0].Element(Main + "v")?.Value);
            Assert.Equal("0.8125", cells[1].Element(Main + "v")?.Value);
            Assert.Equal(78335d / 86400, double.Parse(Assert.IsType<XElement>(cells[2].Element(Main + "v")).Value, CultureInfo.InvariantCulture), 12);
        });
    }

    [Theory]
    [InlineData("hi", "IN", "\u0967", "4000439")]
    [InlineData("mr", "IN", "\u0967", "400044E")]
    [InlineData("ne", "NP", "\u0967", "4000461")]
    [InlineData("bn", "IN", "\u09e7", "5000445")]
    [InlineData("bn", "BD", "\u09e7", "5000845")]
    [InlineData("gu", "IN", "\u0ae7", "7000447")]
    public Task IndicMillisecondClocksKeepTypedTimesAndFormula(string language, string country, string digit, string lcid)
    {
        const string clock = """
            <number:hours number:style="long"/><number:text>:</number:text>
            <number:minutes number:style="long"/><number:text>:</number:text>
            <number:seconds number:style="long" number:decimal-places="3"/>
            """;
        var styles = "<office:automatic-styles>" + IndicStyle("N", "time", clock, language, country, digit, "short")
            + "</office:automatic-styles>";
        return WithOutput("", styles, Table("""
            <table:table-cell table:style-name="CellN" office:value-type="time" office:time-value="PT42.1875S"/>
            <table:table-cell table:style-name="CellN" table:formula="of:=[.A1]+(0.0001220703125)"
              office:value-type="time" office:time-value="PT52.734375S"/>
            """), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal(new[] { "0.00048828125", "0.0006103515625" }, cells.Select(cell => cell.Element(Main + "v")?.Value));
            Assert.All(cells, cell =>
            {
                Assert.Equal("n", cell.Attribute("t")?.Value);
                Assert.Equal($"[$-{lcid}]" + @"hh\:mm\:ss.000", Code(zip, cell));
            });
            Assert.Equal("A1+(0.0001220703125)", cells[1].Element(Main + "f")?.Value);
        });
    }

    [Theory]
    [InlineData("hi", "IN", "१", "trailing", false, """[$-4000439]hh:mm\ AM/PM""", true)]
    [InlineData("hi", "IN", "१", "leading", false, """[$-4000439]AM/PM\ hh:mm""", true)]
    [InlineData("bn", "BD", "১", "trailing", false, """[$-5000845]hh:mm\ AM/PM""", true)]
    [InlineData("hi", "IN", "१", "none", false, """[$-439]hh":"mm""", false)]
    [InlineData("hi", "IN", "१", "trailing", true, """[$-439]hh":"mm":"ss" "AM/PM""", false)]
    [InlineData("bn", "BD", "১", "trailing", true, """[$-845]hh":"mm":"ss" "AM/PM""", false)]
    [InlineData("bn", "BD", "১", "leading", false, """[$-845]AM/PM" "hh":"mm""", false)]
    [InlineData("bn", "IN", "১", "trailing", false, """[$-445]hh":"mm" "AM/PM""", false)]
    public Task IndicMinuteMeridiemClocksKeepEditableNativeDigitsWithEditorLabelLoss(string language, string country,
        string digit, string meridiem, bool seconds, string expected, bool qualified)
    {
        const string clock = """<number:hours number:style="long"/><number:text>:</number:text><number:minutes number:style="long"/>""";
        const string second = """<number:text>:</number:text><number:seconds number:style="long"/>""";
        const string period = "<number:am-pm/>";
        const string space = "<number:text> </number:text>";
        const string labelLoss = "Excel and Calc use different AM/PM labels in this localized clock picture.";
        var amount = seconds ? clock + second : clock;
        var fields = meridiem switch
        {
            "leading" => period + space + amount,
            "trailing" => amount + space + period,
            _ => amount
        };
        return AssertExplicitTimePicture((language, country, digit), true, fields, country, "short", expected, qualified,
            qualified ? labelLoss : null);
    }

    [Theory]
    [InlineData("hi", "IN", "१", true, 0, "[$-4000439][hh]:mm:ss", true)]
    [InlineData("bn", "BD", "১", true, 0, "[$-5000845][hh]:mm:ss", true)]
    [InlineData("gu", "IN", "૧", true, 0, "[$-7000447][hh]:mm:ss", true)]
    [InlineData("hi", "IN", "१", true, 3, "[$-4000439][hh]:mm:ss.000", true)]
    [InlineData("bn", "IN", "১", true, 3, "[$-5000445][hh]:mm:ss.000", true)]
    [InlineData("bn", "BD", "১", false, 3, "[$-5000845][mm]:ss.000", true)]
    [InlineData("hi", "IN", "१", true, null, """[$-439][hh]":"mm""", false)]
    public Task IndicElapsedPicturesKeepTotalHoursOrMinutes(string language, string country, string digit,
        bool hours, int? precision, string expected, bool qualified)
    {
        const string hour = """<number:hours number:style="long"/><number:text>:</number:text>""";
        const string minute = """<number:minutes number:style="long"/>""";
        var seconds = precision is null ? "" : $"""
            <number:text>:</number:text><number:seconds number:style="long" number:decimal-places="{precision}"/>
            """;
        return AssertExplicitTimePicture((language, country, digit), false, (hours ? hour : "") + minute + seconds,
            country, "short", expected, qualified);
    }

    [Theory]
    [InlineData("number", "float", "")]
    [InlineData("percentage", "percentage", "%")]
    public Task BengaliBangladeshGroupedNumeralsKeepNumericValuesAndFormula(string family, string valueType, string suffix)
    {
        const string quantity = """<number:number number:decimal-places="2" number:grouping="true"/>""";
        var fields = suffix.Length == 0 ? quantity : quantity + "<number:text>%</number:text>";
        var styles = "<office:automatic-styles>" + IndicStyle("N", family, fields, "bn", "BD", "১", "short")
            + "</office:automatic-styles>";
        return WithOutput("", styles, Table($"""
            <table:table-cell table:style-name="CellN" office:value-type="{valueType}" office:value="12345.671875"/>
            <table:table-cell table:style-name="CellN" office:value-type="{valueType}" office:value="12345.703125"
              table:formula="of:=[.A1]+0.03125"/>
            """), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal(new[] { "12345.671875", "12345.703125" }, cells.Select(cell => cell.Element(Main + "v")?.Value));
            Assert.Equal("A1+0.03125", cells[1].Element(Main + "f")?.Value);
            Assert.All(cells, cell =>
            {
                Assert.Equal("n", cell.Attribute("t")?.Value);
                Assert.Equal("[$-5000845]#,##0.00" + suffix, Code(zip, cell));
            });
        });
    }

    [Theory]
    [InlineData("number", "<number:scientific-number number:decimal-places=\"2\"/>", "hi", "IN", "१", "short")]
    [InlineData("number", "<number:number number:decimal-places=\"2\" number:grouping=\"true\"/>", "ne", "NP", "१", "short")]
    [InlineData("number", "<number:number number:decimal-places=\"2\"/>", "bn", "BD", "१", "short")]
    [InlineData("number", "<number:number number:decimal-places=\"2\"/>", "mr", "IN", "१", "long")]
    [InlineData("time", "<number:hours number:style=\"long\"/>", "bn", "IN", "১", "short")]
    [InlineData("time", """<number:hours number:style="long"/><number:text>:</number:text><number:minutes number:style="long"/>""", "hi", "IN", "\u0967", "short")]
    [InlineData("time", """<number:hours number:style="long"/><number:text>:</number:text><number:minutes number:style="long"/><number:text>:</number:text><number:seconds number:style="long"/>""", "gu", "IN", "\u0ae7", "short")]
    [InlineData("time", """<number:hours number:style="long"/><number:text>:</number:text><number:minutes number:style="long"/><number:text>:</number:text><number:seconds number:style="long" number:decimal-places="2"/>""", "bn", "BD", "\u09e7", "short")]
    [InlineData("currency", "<number:currency-symbol number:language=\"hi\" number:country=\"IN\">₹</number:currency-symbol><number:number number:decimal-places=\"2\" number:grouping=\"true\"/>", "hi", "IN", "१", "short")]
    [InlineData("currency", "<number:currency-symbol number:language=\"en\" number:country=\"US\">$</number:currency-symbol><number:number number:decimal-places=\"2\"/>", "bn", "BD", "১", "short")]
    [InlineData("number", """<number:number number:decimal-places="2" number:grouping="true"/>""", "bn", "IN", "১", "short")]
    [InlineData("percentage", """<number:number number:decimal-places="2" number:grouping="true"/><number:text>%</number:text>""", "bn", "IN", "১", "short")]
    [InlineData("number", """<number:number number:decimal-places="3" number:grouping="true"/>""", "bn", "BD", "১", "short")]
    public async Task IndicDigitsRetainUnsupportedPictureAndSelectorDiagnostics(string family, string fields,
        string language, string country, string digit, string style)
    {
        var styles = "<office:automatic-styles>" + IndicStyle("N", family, fields, language, country, digit, style)
            + "</office:automatic-styles>";
        using var source = SpreadsheetStyleTests.Package("", styles, Table("""
            <table:table-cell table:style-name="CellN" office:value-type="float" office:value="123.45"/>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("This numeral transliteration has no qualified mapping; Western digits are used.", error.Diagnostic.Message);
        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData("hi", "IN", "१", "4000439", "439", "₹", "INR")]
    [InlineData("mr", "IN", "१", "400044E", "44E", "₹", "INR")]
    [InlineData("bn", "IN", "১", "5000445", "445", "₹", "INR")]
    [InlineData("bn", "BD", "১", "5000845", "845", "৳", "BDT")]
    public async Task IndicCurrencyDigitsKeepTheExplicitSymbolAndNumericValue(string language, string country, string digit,
        string lcid, string currencyLcid, string symbol, string currency)
    {
        const string number = """<number:number number:decimal-places="2" number:min-decimal-places="2" number:min-integer-digits="1"/>""";
        const string space = "<number:text> </number:text>";
        var field = $"""<number:currency-symbol number:language="{language}" number:country="{country}">{symbol}</number:currency-symbol>""";
        var styles = "<office:automatic-styles>"
            + IndicStyle("A", "currency", field + number, language, country, digit, "short")
            + IndicStyle("B", "currency", field + space + number, language, country, digit, "short")
            + IndicStyle("C", "currency", number + space + field, language, country, digit, "short")
            + "</office:automatic-styles>";
        await WithOutput("", styles, Table($"""
            <table:table-cell table:style-name="CellA" office:value-type="currency" office:currency="{currency}" office:value="1745.25"/>
            <table:table-cell table:style-name="CellB" office:value-type="currency" office:currency="{currency}" office:value="0"/>
            <table:table-cell table:style-name="CellC" office:value-type="currency" office:currency="{currency}" office:value="-269.75"/>
            """), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            var currencyCode = $"[${symbol}-{currencyLcid}]";
            var prefix = $"[$-{lcid}]";
            Assert.Equal(new[] { prefix + currencyCode + "0.00", prefix + currencyCode + "\\ 0.00", prefix + "0.00\\ " + currencyCode },
                cells.Select(cell => Code(zip, cell)));
            Assert.All(cells, cell => Assert.Equal("n", cell.Attribute("t")?.Value));
            Assert.Equal(new[] { "1745.25", "0", "-269.75" }, cells.Select(cell => cell.Element(Main + "v")?.Value));
        });
    }

    private static string IndicStyle(string name, string family, string fields, string language, string country, string digit,
        string style) => $"""
        <number:{family}-style style:name="{name}" number:language="{language}" number:country="{country}"
          number:transliteration-format="{digit}" number:transliteration-language="{language}"
          number:transliteration-country="{country}" number:transliteration-style="{style}">{fields}</number:{family}-style>
        <style:style style:name="Cell{name}" style:family="table-cell" style:data-style-name="{name}"/>
        """;

    private const string ThaiNumericCell = """
        <table:table-cell table:style-name="S" office:value-type="float" office:value="-1234.125"/>
        """;

    private static string ThaiNumberStyles(string family, string fields, string language, string digit) => $"""
        <office:automatic-styles>
          <number:{family} style:name="N" number:rfc-language-tag="{language}" number:transliteration-format="{digit}"
            number:transliteration-language="th" number:transliteration-country="TH" number:transliteration-style="short">{fields}</number:{family}>
          <style:style style:name="S" style:family="table-cell" style:data-style-name="N"/>
        </office:automatic-styles>
        """;

    private const string DecimalSignField = "<number:number number:decimal-places=\"2\"/>";
    private const string ClosingSignText = "<number:text>)</number:text>";
    private const string FeetSignText = "<number:text> ft</number:text>";
    private const string MixedFractionSignField = """
        <number:fraction number:min-integer-digits="0" number:min-numerator-digits="2" number:min-denominator-digits="2"
            number:max-denominator-value="99" xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"
            loext:max-numerator-digits="2"/>
        """;
    private const string ImproperFractionSignField = """
        <number:fraction number:min-numerator-digits="2" number:min-denominator-digits="2" number:max-denominator-value="99"/>
        """;
    private const string GroupedFractionSignField = """
        <number:fraction number:min-integer-digits="1" number:grouping="true" number:min-numerator-digits="2"
            number:min-denominator-digits="2" number:max-denominator-value="99"/>
        """;
    private const string ThreeDigitMixedFractionSignField = """
        <number:fraction number:min-integer-digits="0" number:min-numerator-digits="3" number:min-denominator-digits="3"
            number:max-denominator-value="999"/>
        """;
    private const string ThreeDigitImproperFractionSignField = """
        <number:fraction number:min-numerator-digits="3" number:min-denominator-digits="3" number:max-denominator-value="999"/>
        """;
    private const string ThreeDigitGroupedFractionSignField = """
        <number:fraction number:min-integer-digits="1" number:grouping="true" number:min-numerator-digits="3"
            number:min-denominator-digits="3" number:max-denominator-value="999"/>
        """;
    private const string FixedFractionSignField = """
        <number:fraction number:min-integer-digits="0" number:min-numerator-digits="1" number:denominator-value="16"/>
        """;

    [Theory]
    [InlineData("number", "", "", true, "[$-409]0.00;[RED]\\(0.00\\)")]
    [InlineData("number", "", "", false, "[$-409]0.00;\\(0.00\\)")]
    [InlineData("currency", "<number:currency-symbol number:language=\"en\" number:country=\"US\">$</number:currency-symbol>", "", true,
        "[$$-409]0.00;[RED]\\([$$-409]0.00\\)")]
    [InlineData("percentage", "", "<number:text>%</number:text>", true, "[$-409]0.00%;[RED]\\(0.00%\\)")]
    public Task NonnegativeMapKeepsEditableSignSectionsAndIndependentCellFont(string family, string prefix, string suffix,
        bool red, string expected) => AssertEditableSignSections(family, prefix, DecimalSignField, suffix, suffix + ClosingSignText, "en", "US", red, expected);

    [Fact]
    public Task BritishDecimalSignSectionsKeepFixedPrecisionAndFont() =>
        AssertEditableSignSections("number", "", DecimalSignField, "", ClosingSignText, "en", "GB", false, "[$-809]0.00;\\(0.00\\)");

    [Theory]
    [InlineData("0", false, "GB", "£", "GB", "£", true, true)]
    [InlineData("3", false, "GB", "£", "GB", "£", true, false)]
    [InlineData("0", true, "GB", "£", "GB", "£", true, false)]
    [InlineData("0", false, "GB", "£", "US", "$", true, false)]
    [InlineData("0", false, "US", "$", "US", "$", true, false)]
    [InlineData("0", false, "GB", "£", "GB", "£", false, false)]
    public Task NamedBritishPoundSignPairRequiresMatchingWholeUnitsAndRedNegatives(string precision, bool grouped,
        string positiveCountry, string positiveSymbol, string negativeCountry, string negativeSymbol, bool red, bool qualified) =>
        AssertNamedCurrencySignPair("en", "GB", "GBP", precision, grouped, grouped, positiveCountry, positiveSymbol,
            "en", negativeCountry, negativeSymbol, red, qualified ? """[$£-809]0;[RED]\([$£-809]0\)""" : null, default, false, null);

    [Theory]
    [InlineData(false, false, "GB", "£", """[$£-809]0.00;[RED]\([$£-809]0.00\)""")]
    [InlineData(true, true, "GB", "£", """[$£-809]#,##0.00;[RED]\([$£-809]#,##0.00\)""")]
    [InlineData(false, true, "GB", "£", null)]
    [InlineData(false, false, "US", "$", null)]
    public Task NamedBritishPenceSignPairRequiresMatchingMasksAndPoundSigns(bool positiveGrouped, bool negativeGrouped,
        string negativeCountry, string negativeSymbol, string? expected) =>
        AssertNamedCurrencySignPair("en", "GB", "GBP", "2", positiveGrouped, negativeGrouped, "GB", "£",
            "en", negativeCountry, negativeSymbol, true, expected, default, false, null);

    [Theory]
    [InlineData("2", false, false, "CA", true, """[$$-1009]0.00;[RED]\([$$-1009]0.00\)""")]
    [InlineData("2", true, true, "CA", true, """[$$-1009]#,##0.00;[RED]\([$$-1009]#,##0.00\)""")]
    [InlineData("2", false, true, "CA", true, null)]
    [InlineData("3", false, false, "CA", true, null)]
    [InlineData("2", false, false, "US", true, null)]
    [InlineData("2", false, false, "CA", false, null)]
    public Task NamedCanadianDollarSignPairRequiresMatchingCentsAndRedNegatives(string precision, bool positiveGrouped,
        bool negativeGrouped, string symbolCountry, bool red, string? expected) =>
        AssertNamedCurrencySignPair("en", "CA", "CAD", precision, positiveGrouped, negativeGrouped, symbolCountry, "$",
            "en", symbolCountry, "$", red, expected, default, false, null);

    [Theory]
    [InlineData("0", false, false, "￥", true, """[$￥-411]0;[RED]\([$￥-411]0\)""")]
    [InlineData("0", true, true, "￥", true, """[$￥-411]#,##0;[RED]\([$￥-411]#,##0\)""")]
    [InlineData("0", false, true, "￥", true, null)]
    [InlineData("2", false, false, "￥", true, null)]
    [InlineData("0", false, false, "¥", true, null)]
    [InlineData("0", false, false, "￥", false, null)]
    public Task NamedJapaneseYenSignPairRequiresMatchingWholeUnitsAndYenSigns(string precision, bool positiveGrouped,
        bool negativeGrouped, string symbol, bool red, string? expected) =>
        AssertNamedCurrencySignPair("ja", "JP", "JPY", precision, positiveGrouped, negativeGrouped, "JP", symbol,
            "ja", "JP", symbol, red, expected, default, false, null);

    [Theory]
    [InlineData("2", false, false, "es", "MX", true, """[$$-80A]0.00;[RED]\([$$-80A]0.00\)""")]
    [InlineData("2", true, true, "es", "MX", true, """[$$-80A]#,##0.00;[RED]\([$$-80A]#,##0.00\)""")]
    [InlineData("2", false, true, "es", "MX", true, null)]
    [InlineData("3", false, false, "es", "MX", true, null)]
    [InlineData("2", false, false, "en", "US", true, null)]
    [InlineData("2", false, false, "es", "MX", false, null)]
    public Task NamedMexicanPesoSignPairRequiresMatchingCentsAndCurrencyTags(string precision, bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, bool red, string? expected) =>
        AssertNamedCurrencySignPair("es", "MX", "MXN", precision, positiveGrouped, negativeGrouped, "MX", "$",
            negativeLanguage, negativeCountry, "$", red, expected, default, false, null);

    [Theory]
    [InlineData("2", false, false, "en", "IE", "€", true, """[$€-1809]0.00;[RED]\([$€-1809]0.00\)""")]
    [InlineData("2", true, true, "en", "IE", "€", true, """[$€-1809]#,##0.00;[RED]\([$€-1809]#,##0.00\)""")]
    [InlineData("2", false, true, "en", "IE", "€", true, null)]
    [InlineData("2", false, false, "fr", "FR", "€", true, null)]
    [InlineData("2", false, false, "en", "GB", "£", true, null)]
    [InlineData("0", false, false, "en", "IE", "€", true, null)]
    [InlineData("2", false, false, "en", "IE", "€", false, null)]
    public Task NamedIrishEuroSignPairRequiresMatchingCentsAndCurrencyTags(string precision, bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, string negativeSymbol, bool red, string? expected) =>
        AssertNamedCurrencySignPair("en", "IE", "EUR", precision, positiveGrouped, negativeGrouped, "IE", "€",
            negativeLanguage, negativeCountry, negativeSymbol, red, expected, default, false, null);

    [Theory]
    [InlineData("2", false, false, " ", "de", "DE", "€", true, """0.00\ [$€-407];[RED]\(0.00\ [$€-407]\)""")]
    [InlineData("2", true, true, " ", "de", "DE", "€", true, """#,##0.00\ [$€-407];[RED]\(#,##0.00\ [$€-407]\)""")]
    [InlineData("2", true, false, " ", "de", "DE", "€", true, null)]
    [InlineData("3", true, true, " ", "de", "DE", "€", true, null)]
    [InlineData("2", true, true, "\u00a0", "de", "DE", "€", true, null)]
    [InlineData("2", true, true, " ", "en", "US", "$", true, null)]
    [InlineData("2", true, true, " ", "de", "DE", "€", false, null)]
    public Task NamedGermanEuroSignPairRequiresMatchingCentsAndTrailingCurrency(string precision, bool positiveGrouped,
        bool negativeGrouped, string separator, string negativeLanguage, string negativeCountry, string negativeCurrency,
        bool red, string? expected) =>
        AssertNamedCurrencySignPair("de", "DE", "EUR", precision, positiveGrouped, negativeGrouped, "DE", "€",
            negativeLanguage, negativeCountry, negativeCurrency, red, expected, (separator, separator, null), true,
            "Excel uses its configured decimal and grouping separators in this regional sign picture.");

    [Theory]
    [InlineData("2", false, false, " ", "CHF", true, """[$CHF-807]\ 0.00;[RED]\([$CHF-807]\ 0.00\)""")]
    [InlineData("2", true, true, " ", "CHF", true, """[$CHF-807]\ #,##0.00;[RED]\([$CHF-807]\ #,##0.00\)""")]
    [InlineData("2", true, false, " ", "CHF", true, null)]
    [InlineData("2", false, false, " ", "EUR", true, null)]
    [InlineData("3", false, false, " ", "CHF", true, null)]
    [InlineData("2", false, false, "\u00a0", "CHF", true, null)]
    [InlineData("2", false, false, " ", "CHF", false, null)]
    public Task NamedSwissFrancSignPairRequiresMatchingCentsAndOrdinarySpace(string precision, bool positiveGrouped,
        bool negativeGrouped, string separator, string negativeSymbol, bool red, string? expected) =>
        AssertNamedCurrencySignPair("de", "CH", "CHF", precision, positiveGrouped, negativeGrouped, "CH", "CHF",
            "de", "CH", negativeSymbol, red, expected, (separator, separator, null), false,
            positiveGrouped ? "Excel uses its configured grouping separator in this Swiss franc sign picture." : null);

    [Theory]
    [InlineData(false, false, " ", " ", "R$", true, """[$R$-416]\ 0.00;[RED]\([$R$-416]\ 0.00\)""")]
    [InlineData(true, true, " ", " ", "R$", true, """[$R$-416]\ #,##0.00;[RED]\([$R$-416]\ #,##0.00\)""")]
    [InlineData(false, false, "\u00a0", "\u00a0", "R$", true, "[$R$-416]\\\u00a00.00;[RED]\\([$R$-416]\\\u00a00.00\\)")]
    [InlineData(true, true, "\u00a0", "\u00a0", "R$", true, "[$R$-416]\\\u00a0#,##0.00;[RED]\\([$R$-416]\\\u00a0#,##0.00\\)")]
    [InlineData(false, false, " ", "\u00a0", "R$", true, null)]
    [InlineData(false, false, " ", " ", "US$", true, null)]
    [InlineData(true, false, " ", " ", "R$", true, null)]
    [InlineData(false, false, "\u202f", "\u202f", "R$", true, null)]
    [InlineData(false, false, " ", " ", "R$", false, null)]
    public Task NamedBrazilianRealSignPairRequiresMatchingAmountAndExplicitSpace(bool positiveGrouped, bool negativeGrouped,
        string positiveSpace, string negativeSpace, string negativeSymbol, bool red, string? expected) =>
        AssertNamedCurrencySignPair("pt", "BR", "BRL", "2", positiveGrouped, negativeGrouped, "BR", "R$",
            "pt", "BR", negativeSymbol, red, expected, (positiveSpace, negativeSpace, null), false,
            "Excel uses its configured decimal and grouping separators in this regional sign picture.");

    [Theory]
    [InlineData("US", false, false, ")", true, """[$$-409]0.00_);[RED]\([$$-409]0.00\)""")]
    [InlineData("US", true, true, ")", true, """[$$-409]#,##0.00_);[RED]\([$$-409]#,##0.00\)""")]
    [InlineData("GB", false, false, ")", true, """[$£-809]0.00_);[RED]\([$£-809]0.00\)""")]
    [InlineData("GB", true, true, ")", true, """[$£-809]#,##0.00_);[RED]\([$£-809]#,##0.00\)""")]
    [InlineData("GB", true, false, ")", true, null)]
    [InlineData("GB", true, true, "W", true, null)]
    [InlineData("CA", false, false, ")", true, null)]
    [InlineData("US", false, false, ")", false, null)]
    public Task NamedCurrencyAccountingReservesOnlyTheClosingParenthesisOfMatchingRedNegatives(string country,
        bool positiveGrouped, bool negativeGrouped, string glyph, bool red, string? expected)
    {
        var (unit, symbol) = country switch { "GB" => ("GBP", "£"), "CA" => ("CAD", "$"), _ => ("USD", "$") };
        var reserve = $"""
            <number:text xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"
                loext:blank-width-char="{glyph}">{(glyph == "W" ? "   " : " ")}</number:text>
            """;
        return AssertNamedCurrencySignPair("en", country, unit, "2", positiveGrouped, negativeGrouped, country, symbol,
            "en", country, symbol, red, expected, (null, null, reserve), false, null);
    }

    [Theory]
    [InlineData(true, ")1", true)]
    [InlineData(false, ")1", false)]
    [InlineData(true, "W1", false)]
    public async Task NamedSterlingAccountingKeepsBareReservedZeroDash(bool negativeGrouped, string zeroReserve, bool qualified)
    {
        var named = $$"""
            <office:styles xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0">
              <number:currency-style style:name="Positive" style:volatile="true" number:language="en" number:country="GB">
                <number:currency-symbol number:language="en" number:country="GB">£</number:currency-symbol>
                <number:number number:decimal-places="2" number:grouping="true"/>
                <number:text loext:blank-width-char=")"> </number:text>
              </number:currency-style>
              <number:currency-style style:name="Negative" style:volatile="true" number:language="en" number:country="GB">
                <style:text-properties fo:color="#ff0000"/><number:text>(</number:text>
                <number:currency-symbol number:language="en" number:country="GB">£</number:currency-symbol>
                <number:number number:decimal-places="2" number:grouping="{{(negativeGrouped ? "true" : "false")}}"/>
                <number:text>)</number:text>
              </number:currency-style>
              <number:number-style style:name="Sterling" number:language="en" number:country="GB">
                <number:text loext:blank-width-char="{{zeroReserve}}">– </number:text>
                <style:map style:condition="value()&gt;0" style:apply-style-name="Positive"/>
                <style:map style:condition="value()&lt;0" style:apply-style-name="Negative"/>
              </number:number-style>
            </office:styles>
            """;
        const string automatic = """
            <office:automatic-styles>
              <style:style style:name="Cell" style:family="table-cell" style:data-style-name="Sterling"/>
            </office:automatic-styles>
            """;
        using var source = SpreadsheetStyleTests.Package(named, automatic, Table("""
            <table:table-cell table:style-name="Cell" office:value-type="currency" office:currency="GBP" office:value="1234.125"/>
            <table:table-cell table:style-name="Cell" office:value-type="currency" office:currency="GBP" office:value="-0.125"
                table:formula="of:=1/8-1/4"/>
            <table:table-cell table:style-name="Cell" office:value-type="currency" office:currency="GBP" office:value="0"/>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        if (qualified)
        {
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, diagnostics, CancellationToken.None);
            Assert.Empty(diagnostics.Diagnostics);
        }
        else
        {
            var refusal = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                source, output, new(UnsupportedContentHandling.Strict), budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, refusal.Failure);
            Assert.Equal(0, output.Length);
            source.Position = 0;
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget,
                new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "1234.125", "-0.125", "0" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
        Assert.Equal("1/8-1/4", (string?)cells[1].Element(Main + "f"));
        var expected = qualified ? """[$£-809]#,##0.00_);[RED]\([$£-809]#,##0.00\);\–_)""" : "[$-809]\"– \"";
        Assert.All(cells, cell => Assert.Equal(expected, Code(zip, cell)));
    }

    [Theory]
    [InlineData(true, true, "SE", " ", true, true)]
    [InlineData(true, true, "NO", " ", true, false)]
    [InlineData(true, true, "SE", "\u00a0", true, false)]
    [InlineData(true, true, "SE", " ", false, false)]
    public Task NamedSwedishKronaTwoSectionSignsRequireMatchingGroupedRedPictures(bool positiveGrouped,
        bool negativeGrouped, string negativeCountry, string space, bool red, bool qualified)
    {
        const string displayLoss =
            "Spreadsheet editors can use their configured grouping and decimal separators in this Swedish krona sign picture.";
        const string code = """#,##0.00\ [$kr-41D];[RED]\(#,##0.00\ [$kr-41D]\)""";
        return AssertNamedCurrencySignPair("sv", "SE", "SEK", "2", positiveGrouped, negativeGrouped, "SE", "kr",
            negativeCountry == "SE" ? "sv" : "nb", negativeCountry, "kr", red, qualified ? code : null,
            (space, space, null), true, displayLoss);
    }

    [Theory]
    [InlineData(false, "SE", "2", true)]
    [InlineData(false, "NO", "2", false)]
    [InlineData(false, "SE", "1", false)]
    public Task NamedSwedishKronaUngroupedTwoSectionSignsUseMatchingCents(bool positiveGrouped,
        string negativeCountry, string precision, bool qualified)
    {
        const string displayLoss =
            "Spreadsheet editors can use their configured decimal separator in this ungrouped Swedish krona sign picture.";
        const string code = """0.00\ [$kr-41D];[RED]\(0.00\ [$kr-41D]\)""";
        return AssertNamedCurrencySignPair("sv", "SE", "SEK", precision, positiveGrouped, false, "SE", "kr",
            negativeCountry == "SE" ? "sv" : "nb", negativeCountry, "kr", true, qualified ? code : null,
            (" ", " ", null), true, displayLoss);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task NamedSwedishKronaTwoSectionSignsKeepGroupingOnTheAuthoredBranch(bool positiveGrouped)
    {
        const string displayLoss =
            "Spreadsheet editors can use their configured grouping and decimal separators in this Swedish krona sign picture.";
        const string grouped = """#,##0.00\ [$kr-41D]""";
        const string plain = """0.00\ [$kr-41D]""";
        var (nonnegative, negative) = positiveGrouped ? (grouped, plain) : (plain, grouped);
        var code = $"""{nonnegative};[RED]\({negative}\)""";
        return AssertNamedCurrencySignPair("sv", "SE", "SEK", "2", positiveGrouped, !positiveGrouped, "SE", "kr",
            "sv", "SE", "kr", true, code, (" ", " ", null), true, displayLoss);
    }

    private static Task AssertNamedCurrencySignPair(string language, string country, string unit, string precision, bool positiveGrouped,
        bool negativeGrouped, string positiveCountry, string positiveSymbol, string negativeLanguage, string negativeCountry, string negativeSymbol, bool red,
        string? expected, (string? Positive, string? Negative, string? PositiveTail) spacing, bool trailingCurrency, string? displayLoss)
        => AssertCurrencySignPair(language, country, unit, precision, positiveGrouped, negativeGrouped,
            positiveCountry, positiveSymbol, negativeLanguage, negativeCountry, negativeSymbol, red,
            expected, spacing, trailingCurrency, displayLoss, (true, true), ("(", ")"));

    private static async Task AssertCurrencySignPair(string language, string country, string unit, string precision, bool positiveGrouped,
        bool negativeGrouped, string positiveCountry, string positiveSymbol, string negativeLanguage, string negativeCountry, string negativeSymbol, bool red,
        string? expected, (string? Positive, string? Negative, string? PositiveTail) spacing, bool trailingCurrency, string? displayLoss,
        (bool PositiveNamed, bool NegativeNamed) scopes, (string? Prefix, string? Suffix) negativeAffixes)
    {
        const string unsupported = "Conditional, colored or extended number-format properties are not implemented.";
        string Number(bool grouped) => $"""<number:number number:decimal-places="{precision}" number:grouping="{(grouped ? "true" : "false")}"/>""";
        string Amount(bool grouped, string symbolLanguage, string symbolCountry, string symbolText, string? separator)
        {
            var symbol = $"""<number:currency-symbol number:language="{symbolLanguage}" number:country="{symbolCountry}">{symbolText}</number:currency-symbol>""";
            var number = Number(grouped);
            var space = separator is null ? "" : $"<number:text>{separator}</number:text>";
            return trailingCurrency ? number + space + symbol : symbol + space + number;
        }
        var paint = red ? """<style:text-properties fo:color="#ff0000"/>""" : "";
        var positive = $"""
            <number:currency-style style:name="Nonnegative" style:volatile="true" number:language="{language}" number:country="{country}">
              {Amount(positiveGrouped, language, positiveCountry, positiveSymbol, spacing.Positive)}{spacing.PositiveTail}
            </number:currency-style>
            """;
        static string Affix(string? text) => text is null ? "" : $"<number:text>{text}</number:text>";
        var negative = $"""
            <number:currency-style style:name="Negative" number:language="{language}" number:country="{country}">
              {paint}{Affix(negativeAffixes.Prefix)}
              {Amount(negativeGrouped, negativeLanguage, negativeCountry, negativeSymbol, spacing.Negative)}
              {Affix(negativeAffixes.Suffix)}
              <style:map style:condition="value()&gt;=0" style:apply-style-name="Nonnegative"/>
            </number:currency-style>
            """;
        var named = $"""
            <office:styles>{(scopes.PositiveNamed ? positive : "")}{(scopes.NegativeNamed ? negative : "")}</office:styles>
            """;
        var automatic = $"""
            <office:automatic-styles>
              {(scopes.PositiveNamed ? "" : positive)}
              {(scopes.NegativeNamed ? "" : negative)}
              <style:style style:name="Money" style:family="table-cell" style:data-style-name="Negative"/>
            </office:automatic-styles>
            """;
        using var source = SpreadsheetStyleTests.Package(named, automatic, Table($"""
            <table:table-cell table:style-name="Money" office:value-type="currency" office:currency="{unit}" office:value="0.5"/>
            <table:table-cell table:style-name="Money" office:value-type="currency" office:currency="{unit}" office:value="-0.5" table:formula="of:=-[.A1]"/>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (expected is null || displayLoss is not null)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
                source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            if (expected is not null) { Assert.Equal(displayLoss, Assert.Single(sink.Diagnostics).Message); }
            else { Assert.NotEmpty(sink.Diagnostics); }
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output, new(expected is not null && displayLoss is null ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy),
            budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "0.5", "-0.5" }, cells.Select(c => (string?)c.Element(Main + "v")));
        Assert.Equal("-A1", (string?)cells[1].Element(Main + "f"));
        Assert.All(cells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            Assert.Equal(unit, (string?)cell.Descendants(SourceData + "scalar").Single().Attribute(Office + "currency"));
            if (expected is not null) { Assert.Equal(expected, Code(zip, cell)); }
            else { Assert.DoesNotContain(';', Code(zip, cell)); }
        });
        if (expected is null)
        {
            Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message == unsupported);
            Assert.DoesNotContain(sink.Diagnostics, diagnostic => diagnostic.Message == displayLoss);
        }
        else if (displayLoss is null) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Equal(displayLoss, Assert.Single(sink.Diagnostics).Message); }
    }

    [Theory]
    [InlineData(true, true, "es", "AR", "$", "0", false, null, "(", ")", false, false, true)]
    [InlineData(true, true, "es", "AR", "$", "2", false, null, "(", ")", false, false, true)]
    [InlineData(true, true, "es", "AR", "$", "0", true, null, "(", ")", false, false, true)]
    [InlineData(true, true, "es", "AR", "$", "2", true, null, "(", ")", false, false, true)]
    [InlineData(true, true, "es", "UY", "$", "2", true, null, "(", ")", false, false, false)]
    [InlineData(true, true, "en", "US", "$", "2", true, null, "(", ")", false, false, false)]
    [InlineData(true, true, "es", "AR", "USD", "2", true, null, "(", ")", false, false, false)]
    [InlineData(true, true, "es", "AR", "$", "2", true, " ", "(", ")", false, false, false)]
    [InlineData(true, true, "es", "AR", "$", "2", true, null, "-", null, false, false, false)]
    [InlineData(true, false, "es", "AR", "$", "2", true, null, "(", ")", false, false, false)]
    [InlineData(false, false, "es", "AR", "$", "2", true, null, "(", ")", false, false, false)]
    [InlineData(true, true, "es", "AR", "$", "3", true, null, "(", ")", false, false, false)]
    [InlineData(true, true, "es", "AR", "$", "2", true, null, "(", ")", true, false, false)]
    [InlineData(true, true, "es", "AR", "$", "2", true, null, "(", ")", true, true, false)]
    public Task AutomaticArgentinePesosKeepGroupedParenthesesAndExplicitCurrency(bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, string negativeSymbol, string precision,
        bool red, string? space, string negativePrefix, string? negativeSuffix, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string unit = "[$$-2C0A]";
        var amount = unit + (precision == "0" ? "#,##0" : "#,##0.00");
        var separator = precision == "0" ? "grouping separator" : "grouping and decimal separators";
        return AssertCurrencySignPair("es", "AR", "ARS", precision, positiveGrouped, negativeGrouped, "AR", "$",
            negativeLanguage, negativeCountry, negativeSymbol, red, qualified ? $"{amount};{(red ? "[RED]" : "")}\\({amount}\\)" : null,
            (space, space, null), false,
            qualified ? $"Spreadsheet editors can use their configured {separator} in this Argentine peso sign picture." : null,
            (positiveNamed, negativeNamed), (negativePrefix, negativeSuffix));
    }

    [Theory]
    [InlineData(true, true, "fr", "CA", "$", "0", false, " ", "-", null, false, false, true)]
    [InlineData(true, true, "fr", "CA", "$", "2", false, " ", "-", null, false, false, true)]
    [InlineData(true, true, "fr", "CA", "$", "0", true, " ", "-", null, false, false, true)]
    [InlineData(true, true, "fr", "CA", "$", "2", true, " ", "-", null, false, false, true)]
    [InlineData(true, true, "pt", "PT", "$", "2", true, " ", "-", null, false, false, false)]
    [InlineData(true, true, "en", "CA", "$", "2", true, " ", "-", null, false, false, false)]
    [InlineData(true, true, "en", "US", "$", "2", true, " ", "-", null, false, false, false)]
    [InlineData(true, true, "fr", "CA", "USD", "2", true, " ", "-", null, false, false, false)]
    [InlineData(true, true, "fr", "CA", "$", "2", true, "\u00a0", "-", null, false, false, false)]
    [InlineData(true, true, "fr", "CA", "$", "2", true, null, "-", null, false, false, false)]
    [InlineData(true, true, "fr", "CA", "$", "2", true, " ", "(", ")", false, false, false)]
    [InlineData(true, false, "fr", "CA", "$", "2", true, " ", "-", null, false, false, false)]
    [InlineData(false, false, "fr", "CA", "$", "2", true, " ", "-", null, false, false, false)]
    [InlineData(true, true, "fr", "CA", "$", "3", true, " ", "-", null, false, false, false)]
    [InlineData(true, true, "fr", "CA", "$", "2", true, " ", "-", null, true, false, false)]
    [InlineData(true, true, "fr", "CA", "$", "2", true, " ", "-", null, true, true, false)]
    public Task AutomaticFrenchCanadianDollarsKeepGroupedLeadingMinusAndExplicitCurrency(bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, string negativeSymbol, string precision,
        bool red, string? space, string negativePrefix, string? negativeSuffix, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string suffix = @"\ [$$-C0C]";
        var amount = (precision == "0" ? "#,##0" : "#,##0.00") + suffix;
        var separator = precision == "0" ? "grouping separator" : "grouping and decimal separators";
        return AssertCurrencySignPair("fr", "CA", "CAD", precision, positiveGrouped, negativeGrouped, "CA", "$",
            negativeLanguage, negativeCountry, negativeSymbol, red, qualified ? $"{amount};{(red ? "[RED]" : "")}\\-{amount}" : null,
            (space, space, null), true,
            qualified ? $"Spreadsheet editors can use their configured {separator} in this French-Canadian dollar sign picture." : null,
            (positiveNamed, negativeNamed), (negativePrefix, negativeSuffix));
    }

    [Theory]
    [InlineData("fr", "CA", "CAD", "$", "C0C", "French-Canadian dollar", "0", false)]
    [InlineData("fr", "CA", "CAD", "$", "C0C", "French-Canadian dollar", "0", true)]
    [InlineData("fr", "CA", "CAD", "$", "C0C", "French-Canadian dollar", "2", false)]
    [InlineData("fr", "CA", "CAD", "$", "C0C", "French-Canadian dollar", "2", true)]
    [InlineData("pl", "PL", "PLN", "zł", "415", "Polish zloty", "0", false)]
    [InlineData("pl", "PL", "PLN", "zł", "415", "Polish zloty", "0", true)]
    [InlineData("pl", "PL", "PLN", "zł", "415", "Polish zloty", "2", false)]
    [InlineData("pl", "PL", "PLN", "zł", "415", "Polish zloty", "2", true)]
    [InlineData("es", "AR", "ARS", "$", "2C0A", "Argentine peso", "0", false)]
    [InlineData("es", "AR", "ARS", "$", "2C0A", "Argentine peso", "0", true)]
    [InlineData("es", "AR", "ARS", "$", "2C0A", "Argentine peso", "2", false)]
    [InlineData("es", "AR", "ARS", "$", "2C0A", "Argentine peso", "2", true)]
    public Task NamedUngroupedCurrencySignPairsKeepBothEditableSections(string language, string country, string currency,
        string symbol, string locale, string description, string scale, bool red)
    {
        var prefixCurrency = country == "AR";
        var mask = scale == "0" ? "0" : "0.00";
        var unit = "[$" + $"{symbol}-{locale}]";
        var amount = prefixCurrency ? unit + mask : $@"{mask}\ {unit}";
        var negative = prefixCurrency ? $@"\({amount}\)" : $@"\-{amount}";
        var space = prefixCurrency ? null : " ";
        return AssertCurrencySignPair(language, country, currency, scale, false, false, country, symbol,
            language, country, symbol, red, $"{amount};{(red ? "[RED]" : "")}{negative}",
            (space, space, null), !prefixCurrency,
            scale == "0" ? null : $"Spreadsheet editors can use their configured decimal separator in this {description} sign picture.",
            (true, true), prefixCurrency ? ("(", ")") : ("-", null));
    }

    [Theory]
    [InlineData("NZ", "NZD", "$", "1409", "New Zealand dollar", "0", false)]
    [InlineData("NZ", "NZD", "$", "1409", "New Zealand dollar", "2", false)]
    [InlineData("NZ", "NZD", "$", "1409", "New Zealand dollar", "0", true)]
    [InlineData("NZ", "NZD", "$", "1409", "New Zealand dollar", "2", true)]
    [InlineData("HK", "HKD", "HK$", "3C09", "Hong Kong dollar", "0", false)]
    [InlineData("HK", "HKD", "HK$", "3C09", "Hong Kong dollar", "2", false)]
    [InlineData("HK", "HKD", "HK$", "3C09", "Hong Kong dollar", "0", true)]
    [InlineData("HK", "HKD", "HK$", "3C09", "Hong Kong dollar", "2", true)]
    [InlineData("JM", "JMD", "J$", "2009", "Jamaican dollar", "0", false)]
    [InlineData("JM", "JMD", "J$", "2009", "Jamaican dollar", "2", false)]
    [InlineData("JM", "JMD", "J$", "2009", "Jamaican dollar", "0", true)]
    [InlineData("JM", "JMD", "J$", "2009", "Jamaican dollar", "2", true)]
    [InlineData("TT", "TTD", "TT$", "2C09", "Trinidad and Tobago dollar", "0", false)]
    [InlineData("TT", "TTD", "TT$", "2C09", "Trinidad and Tobago dollar", "2", false)]
    [InlineData("TT", "TTD", "TT$", "2C09", "Trinidad and Tobago dollar", "0", true)]
    [InlineData("TT", "TTD", "TT$", "2C09", "Trinidad and Tobago dollar", "2", true)]
    [InlineData("CA", "CAD", "$", "1009", "English Canadian dollar", "0", false)]
    [InlineData("CA", "CAD", "$", "1009", "English Canadian dollar", "2", false)]
    [InlineData("CA", "CAD", "$", "1009", "English Canadian dollar", "0", true)]
    [InlineData("CA", "CAD", "$", "1009", "English Canadian dollar", "2", true)]
    public Task AutomaticRegionalDollarSignsKeepTheExplicitTightPrefix(string country, string currency,
        string symbol, string locale, string description, string scale, bool red)
        => AssertAutomaticCurrencyWithLeadingMinus(country, currency, symbol, locale, description, scale, red);

    [Theory]
    [InlineData("0", false)]
    [InlineData("2", false)]
    [InlineData("0", true)]
    [InlineData("2", true)]
    public Task AutomaticPhilippinePesoSignsKeepTheExplicitPhpPrefix(string scale, bool red)
        => AssertAutomaticCurrencyWithLeadingMinus("PH", "PHP", "Php", "3409", "Philippine peso", scale, red);

    private static Task AssertAutomaticCurrencyWithLeadingMinus(string country, string currency,
        string symbol, string locale, string description, string scale, bool red)
    {
        var mask = scale == "0" ? "#,##0" : "#,##0.00";
        var unit = "[$" + $"{symbol}-{locale}]";
        var amount = unit + mask;
        var separator = scale == "0" ? "grouping separator" : "grouping and decimal separators";
        return AssertCurrencySignPair("en", country, currency, scale, true, true, country, symbol,
            "en", country, symbol, red, $@"{amount};{(red ? "[RED]" : "")}\-{amount}",
            (null, null, null), false,
            $"Spreadsheet editors can use their configured {separator} in this {description} sign picture.",
            (false, false), ("-", null));
    }

    [Theory]
    [InlineData("AE", "AED", "د.إ\u200f", "3801", "United Arab Emirates dirham", "0", false)]
    [InlineData("AE", "AED", "د.إ\u200f", "3801", "United Arab Emirates dirham", "2", false)]
    [InlineData("AE", "AED", "د.إ\u200f", "3801", "United Arab Emirates dirham", "0", true)]
    [InlineData("AE", "AED", "د.إ\u200f", "3801", "United Arab Emirates dirham", "2", true)]
    [InlineData("EG", "EGP", "ج.م.\u200f", "C01", "Egyptian pound", "0", false)]
    [InlineData("EG", "EGP", "ج.م.\u200f", "C01", "Egyptian pound", "2", false)]
    [InlineData("EG", "EGP", "ج.م.\u200f", "C01", "Egyptian pound", "0", true)]
    [InlineData("EG", "EGP", "ج.م.\u200f", "C01", "Egyptian pound", "2", true)]
    [InlineData("MA", "MAD", "د.م.\u200f", "1801", "Moroccan dirham", "0", false)]
    [InlineData("MA", "MAD", "د.م.\u200f", "1801", "Moroccan dirham", "2", false)]
    [InlineData("MA", "MAD", "د.م.\u200f", "1801", "Moroccan dirham", "0", true)]
    [InlineData("MA", "MAD", "د.م.\u200f", "1801", "Moroccan dirham", "2", true)]
    public Task AutomaticArabicCurrencySignsKeepTheExplicitMarkedPrefixAndTrailingMinus(string country, string currency,
        string symbol, string locale, string description, string scale, bool red) =>
        AssertArabicCurrencySignPair(country, currency, symbol, locale, description, scale, red, (false, false));

    [Theory]
    [InlineData("AE", "AED", "د.إ\u200f", "3801", "United Arab Emirates dirham", "0", false)]
    [InlineData("EG", "EGP", "ج.م.\u200f", "C01", "Egyptian pound", "2", true)]
    [InlineData("MA", "MAD", "د.م.\u200f", "1801", "Moroccan dirham", "2", false)]
    public Task NamedArabicCurrencySignsKeepTheMarkedPrefixAndTrailingMinus(string country, string currency,
        string symbol, string locale, string description, string scale, bool red) =>
        AssertArabicCurrencySignPair(country, currency, symbol, locale, description, scale, red, (true, true));

    [Theory]
    [InlineData("د.إ", true, true, true)]
    [InlineData("د.إ\u200f", false, true, true)]
    [InlineData("د.إ\u200f", true, true, false)]
    public Task NamedArabicCurrencySignsRequireTheMarkedSymbolAndMatchedSameScopeSections(string positiveSymbol,
        bool negativeGrouped, bool positiveNamed, bool negativeNamed) =>
        AssertCurrencySignPair("ar", "AE", "AED", "2", true, negativeGrouped, "AE", positiveSymbol,
            "ar", "AE", "د.إ\u200f", true, null, (" ", " ", null), false, null,
            (positiveNamed, negativeNamed), (null, " -"));

    private static Task AssertArabicCurrencySignPair(string country, string currency, string symbol, string locale,
        string description, string scale, bool red, (bool PositiveNamed, bool NegativeNamed) scopes)
    {
        var mask = scale == "0" ? "#,##0" : "#,##0.00";
        var amount = "[$" + $"{symbol}-{locale}]" + @"\ " + mask;
        var separator = scale == "0" ? "grouping separator" : "grouping and decimal separators";
        return AssertCurrencySignPair("ar", country, currency, scale, true, true, country, symbol,
            "ar", country, symbol, red, $"{amount};{(red ? "[RED]" : "")}{amount}\" -\"",
            (" ", " ", null), false,
            $"Spreadsheet editors can use their configured {separator} in this {description} sign picture. Saving and reopening the XLSX in Calc with Arabic separators can misplace grouping or change the displayed precision.",
            scopes, (null, " -"));
    }

    [Theory]
    [InlineData("es", "CO", "COP", "$", "240A", "Colombian peso", "parentheses")]
    [InlineData("es", "PE", "PEN", "S/", "280A", "Peruvian sol", "interior minus")]
    [InlineData("es", "UY", "UYU", "$", "380A", "Uruguayan peso", "parentheses")]
    [InlineData("es", "BO", "BOB", "Bs", "400A", "Bolivian boliviano", "spaced prefix")]
    [InlineData("es", "CR", "CRC", "₡", "140A", "Costa Rican colón", "spaced prefix")]
    [InlineData("es", "HN", "HNL", "L", "480A", "Honduran lempira", "tight prefix")]
    [InlineData("es", "PY", "PYG", "₲", "3C0A", "Paraguayan guaraní", "parentheses")]
    [InlineData("es", "GT", "GTQ", "Q", "100A", "Guatemalan quetzal", "parentheses")]
    [InlineData("uk", "UA", "UAH", "грн.", "422", "Ukrainian hryvnia", "spaced suffix")]
    [InlineData("en", "BZ", "BZD", "BZ$", "2809", "Belize dollar", "tight prefix")]
    [InlineData("zh", "SG", "SGD", "S$", "1004", "Singapore dollar", "tight prefix")]
    public async Task AutomaticRegionalCurrenciesPreserveTheAuthoredSignPlacement(string language, string country,
        string currency, string symbol, string locale, string description, string layout)
    {
        var unit = "[$" + $"{symbol}-{locale}]";
        foreach (var precision in new[] { "0", "2" })
        {
            var mask = precision == "0" ? "#,##0" : "#,##0.00";
            (string Positive, string Negative, string? Space, string? NegativeSpace, string? Prefix, string? Suffix) picture = layout switch
            {
                "parentheses" => (unit + mask, $@"\({unit}{mask}\)", null, null, "(", ")"),
                "interior minus" => (unit + mask, $@"{unit}\-{mask}", null, "-", null, null),
                "spaced prefix" => ($@"{unit}\ {mask}", $@"\-{unit}\ {mask}", " ", " ", "-", null),
                "spaced suffix" => ($@"{mask}\ {unit}", $@"\-{mask}\ {unit}", " ", " ", "-", null),
                "tight prefix" => (unit + mask, $@"\-{unit}{mask}", null, null, "-", null),
                _ => throw new ArgumentOutOfRangeException(nameof(layout))
            };
            var separator = precision == "0" ? "grouping separator" : "grouping and decimal separators";
            foreach (var paint in new[] { "", "[RED]" })
            {
                await AssertCurrencySignPair(language, country, currency, precision, true, true, country, symbol,
                    language, country, symbol, paint.Length != 0, $"{picture.Positive};{paint}{picture.Negative}",
                    (picture.Space, picture.NegativeSpace, null), layout == "spaced suffix",
                    $"Spreadsheet editors can use their configured {separator} in this {description} sign picture.",
                    (false, false), (picture.Prefix, picture.Suffix));
            }
        }
    }

    [Theory]
    [InlineData("es", "ES", "C0A")]
    [InlineData("el", "GR", "408")]
    [InlineData("fi", "FI", "40B")]
    [InlineData("hr", "HR", "41A")]
    [InlineData("sk", "SK", "41B")]
    [InlineData("sl", "SI", "424")]
    [InlineData("et", "EE", "425")]
    [InlineData("lt", "LT", "427")]
    [InlineData("fr", "BE", "80C")]
    [InlineData("pt", "PT", "816")]
    [InlineData("de", "LU", "1007")]
    public Task RegionalEuroPictureKeepsGroupedCentsAndRedLeadingMinus(string language, string country, string locale)
    {
        const string separatorLoss = "Spreadsheet editors can use their configured grouping and decimal separators in this regional euro sign picture.";
        var amount = $@"#,##0.00\ [$€-{locale}]";
        return AssertCurrencySignPair(language, country, "EUR", "2", true, true, country, "€", language, country, "€",
            true, $@"{amount};[RED]\-{amount}", (" ", " ", null), true, separatorLoss, (true, true), ("-", null));
    }

    [Theory]
    [InlineData("0", true, true, "ES", "€", true, true)]
    [InlineData("2", false, true, "ES", "€", true, true)]
    [InlineData("2", true, false, "ES", "€", true, true)]
    [InlineData("2", true, true, "ES", "€", false, false)]
    [InlineData("2", true, true, "ES", "€", true, false)]
    [InlineData("2", true, true, "AR", "€", true, true)]
    [InlineData("2", true, true, "ES", "$", true, true)]
    public Task RegionalEuroPictureRequiresMatchedNamedRedGroupedCentSections(string precision, bool grouped, bool red,
        string positiveCountry, string positiveSymbol, bool positiveNamed, bool negativeNamed) =>
        AssertCurrencySignPair("es", "ES", "EUR", precision, grouped, true, positiveCountry, positiveSymbol, "es", "ES", "€",
            red, null, (" ", " ", null), true, null, (positiveNamed, negativeNamed), ("-", null));

    [Theory]
    [InlineData("it", "IT", "410", false)]
    [InlineData("lv", "LV", "426", true)]
    [InlineData("nl", "BE", "813", true)]
    public Task RegionalEuroPrefixKeepsTheAuthoredRedMinus(string language, string country, string locale, bool minusAfterPrefix)
    {
        const string separatorLoss = "Spreadsheet editors can use their configured grouping and decimal separators in this regional euro sign picture.";
        var unit = $"[$€-{locale}]";
        var positive = $@"{unit}\ #,##0.00";
        var negative = minusAfterPrefix ? $"{unit}\" -\"#,##0.00" : $@"\-{positive}";
        return AssertCurrencySignPair(language, country, "EUR", "2", true, true, country, "€", language, country, "€",
            true, $"{positive};[RED]{negative}", (" ", minusAfterPrefix ? " -" : " ", null), false, separatorLoss,
            (true, true), (minusAfterPrefix ? null : "-", null));
    }

    private const string RupiahGroupingLoss = "Spreadsheet editors can use their configured grouping separator in this Indonesian rupiah sign picture.";

    [Theory]
    [InlineData(false, false, "id", "ID", "0", true)]
    [InlineData(true, true, "id", "ID", "0", true)]
    [InlineData(true, false, "id", "ID", "0", false)]
    [InlineData(false, false, "ms", "MY", "0", false)]
    [InlineData(true, true, "id", "ID", "2", false)]
    public Task NamedWholeRupiahSignsRequireMatchingGroupingAndExplicitIdr(bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, string precision, bool qualified)
    {
        var amount = "[$Rp-421]" + (positiveGrouped ? "#,##0" : "0");
        var expected = $"{amount};[RED]\\({amount}\\)";
        return AssertNamedCurrencySignPair("id", "ID", "IDR", precision, positiveGrouped, negativeGrouped, "ID", "Rp",
            negativeLanguage, negativeCountry, "Rp", true, qualified ? expected : null, (null, null, null),
            false, qualified && positiveGrouped ? RupiahGroupingLoss : null);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public Task CalcAutomaticRupiahSignsRequireBothOwnersInTheSameScope(bool grouped, bool sameScope)
    {
        var amount = "[$Rp-421]" + (grouped ? "#,##0" : "0");
        var expected = $"{amount};[RED]\\({amount}\\)";
        return AssertCurrencySignPair("id", "ID", "IDR", "0", grouped, grouped, "ID", "Rp", "id", "ID", "Rp", true,
            sameScope ? expected : null, (null, null, null), false, sameScope && grouped ? RupiahGroupingLoss : null, (!sameScope, false), ("(", ")"));
    }

    [Theory]
    [InlineData(false, false, "es", "CL", "0", true, " -", true, true, true)]
    [InlineData(true, true, "es", "CL", "0", true, " -", false, false, true)]
    [InlineData(true, false, "es", "CL", "0", true, " -", true, true, false)]
    [InlineData(false, false, "en", "US", "0", true, " -", true, true, false)]
    [InlineData(true, true, "es", "CL", "2", true, " -", true, true, false)]
    [InlineData(false, false, "es", "CL", "0", false, " -", true, true, false)]
    [InlineData(false, false, "es", "CL", "0", true, "-", true, true, false)]
    [InlineData(true, true, "es", "CL", "0", true, " -", true, false, false)]
    public Task WholeChileanPesoUsesItsSignedPictureAndSameScopePartner(bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, string precision,
        bool red, string negativeText, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string groupingLoss = "Spreadsheet editors can use their configured grouping separator in this Chilean peso sign picture.";
        const string unit = "[$$-340A]";
        var mask = positiveGrouped ? "#,##0" : "0";
        return AssertCurrencySignPair("es", "CL", "CLP", precision, positiveGrouped, negativeGrouped, "CL", "$",
            negativeLanguage, negativeCountry, "$", red, qualified ? $"{unit}{mask};[RED]{unit}\" -\"{mask}" : null,
            (null, negativeText, null), false, qualified && positiveGrouped ? groupingLoss : null,
            (positiveNamed, negativeNamed), (null, null));
    }

    [Theory]
    [InlineData(false, false, "tr", "TR", "0", true, "-", true, true, true)]
    [InlineData(true, true, "tr", "TR", "0", true, "-", false, false, true)]
    [InlineData(false, false, "tr", "TR", "2", true, "-", true, true, true)]
    [InlineData(true, true, "tr", "TR", "2", true, "-", false, false, true)]
    [InlineData(true, false, "tr", "TR", "2", true, "-", true, true, false)]
    [InlineData(false, false, "en", "US", "0", true, "-", true, true, false)]
    [InlineData(false, false, "tr", "TR", "3", true, "-", true, true, false)]
    [InlineData(true, true, "tr", "TR", "2", false, "-", false, false, false)]
    [InlineData(false, false, "tr", "TR", "0", true, " - ", true, true, false)]
    [InlineData(true, true, "tr", "TR", "0", true, "-", true, false, false)]
    public Task TurkishLiraKeepsMatchedSignsAndDiagnosesEditorSeparators(bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, string precision,
        bool red, string negativePrefix, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string unit = "[$₺-41F]";
        var mask = (positiveGrouped ? "#,##0" : "0") + (precision == "2" ? ".00" : "");
        var separator = qualified ? (positiveGrouped, precision) switch
        {
            (true, "0") => "grouping separator",
            (false, "2") => "decimal separator",
            (true, "2") => "grouping and decimal separators",
            _ => null
        } : null;
        return AssertCurrencySignPair("tr", "TR", "TRY", precision, positiveGrouped, negativeGrouped, "TR", "₺",
            negativeLanguage, negativeCountry, "₺", red, qualified ? $"{unit}{mask};[RED]\\-{unit}{mask}" : null,
            (null, null, null), false, separator is null ? null : $"Spreadsheet editors can use their configured {separator} in this Turkish lira sign picture.",
            (positiveNamed, negativeNamed), (negativePrefix, null));
    }

    [Theory]
    [InlineData(false, false, "ru", "RU", "0", true, " ", "-", true, true, true)]
    [InlineData(true, true, "ru", "RU", "0", true, " ", "-", false, false, true)]
    [InlineData(false, false, "ru", "RU", "2", true, " ", "-", true, true, true)]
    [InlineData(true, true, "ru", "RU", "2", true, " ", "-", false, false, true)]
    [InlineData(false, false, "ru", "RU", "0", false, " ", "-", true, true, true)]
    [InlineData(true, true, "ru", "RU", "0", false, " ", "-", false, false, true)]
    [InlineData(false, false, "ru", "RU", "2", false, " ", "-", true, true, true)]
    [InlineData(true, true, "ru", "RU", "2", false, " ", "-", false, false, true)]
    [InlineData(true, false, "ru", "RU", "2", true, " ", "-", true, true, false)]
    [InlineData(false, false, "en", "US", "0", true, " ", "-", true, true, false)]
    [InlineData(false, false, "ru", "RU", "3", true, " ", "-", true, true, false)]
    [InlineData(false, false, "ru", "RU", "0", true, "\u00a0", "-", true, true, false)]
    [InlineData(true, true, "ru", "RU", "0", true, " ", "-", true, false, false)]
    [InlineData(false, false, "ru", "RU", "0", true, " ", null, true, true, false)]
    public Task RussianRubleKeepsItsSuffixAndOrdinaryOrRedNegative(bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, string precision,
        bool red, string space, string? negativePrefix, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string suffix = @"\ [$₽-419]";
        var amount = (positiveGrouped ? "#,##0" : "0") + (precision == "2" ? ".00" : "") + suffix;
        var separator = qualified ? (positiveGrouped, precision) switch
        {
            (true, "0") => "grouping separator",
            (false, "2") => "decimal separator",
            (true, "2") => "grouping and decimal separators",
            _ => null
        } : null;
        return AssertCurrencySignPair("ru", "RU", "RUB", precision, positiveGrouped, negativeGrouped, "RU", "₽",
            negativeLanguage, negativeCountry, "₽", red, qualified ? $"{amount};{(red ? "[RED]" : "")}\\-{amount}" : null,
            (space, space, null), true, separator is null ? null : $"Spreadsheet editors can use their configured {separator} in this Russian ruble sign picture.",
            (positiveNamed, negativeNamed), (negativePrefix, null));
    }

    [Theory]
    [InlineData(false, false, "id", "ID", "0", true, true, true)]
    [InlineData(true, true, "id", "ID", "0", false, false, true)]
    [InlineData(true, false, "id", "ID", "0", true, true, false)]
    [InlineData(false, false, "ms", "MY", "0", true, true, false)]
    [InlineData(true, true, "id", "ID", "0", true, false, false)]
    [InlineData(true, true, "id", "ID", "2", false, false, false)]
    public Task OrdinaryWholeRupiahKeepsParenthesesAndCellPaint(bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, string precision,
        bool positiveNamed, bool negativeNamed, bool qualified)
    {
        var amount = "[$Rp-421]" + (positiveGrouped ? "#,##0" : "0");
        return AssertCurrencySignPair("id", "ID", "IDR", precision, positiveGrouped, negativeGrouped, "ID", "Rp",
            negativeLanguage, negativeCountry, "Rp", false, qualified ? $"{amount};\\({amount}\\)" : null,
            (null, null, null), false, qualified && positiveGrouped ? RupiahGroupingLoss : null,
            (positiveNamed, negativeNamed), ("(", ")"));
    }

    [Theory]
    [InlineData(false, false, "ja", "JP", "￥", "0", true, true, true, true)]
    [InlineData(true, true, "ja", "JP", "￥", "0", true, false, false, true)]
    [InlineData(false, false, "ja", "JP", "￥", "0", false, true, true, true)]
    [InlineData(true, true, "ja", "JP", "￥", "0", false, false, false, true)]
    [InlineData(true, false, "ja", "JP", "￥", "0", true, true, true, false)]
    [InlineData(false, false, "zh", "CN", "￥", "0", true, true, true, false)]
    [InlineData(false, false, "ja", "JP", "¥", "0", true, true, true, false)]
    [InlineData(false, false, "ja", "JP", "￥", "2", true, false, false, false)]
    [InlineData(true, true, "ja", "JP", "￥", "0", true, true, false, false)]
    public Task WholeYenLeadingMinusRequiresMatchingExplicitJapanesePair(bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, string negativeSymbol, string precision,
        bool red, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string groupingLoss = "Spreadsheet editors can use their configured grouping separator in this Japanese yen sign picture.";
        const string unit = "[$￥-411]";
        var amount = unit + (positiveGrouped ? "#,##0" : "0");
        return AssertCurrencySignPair("ja", "JP", "JPY", precision, positiveGrouped, negativeGrouped, "JP", "￥",
            negativeLanguage, negativeCountry, negativeSymbol, red, qualified ? $"{amount};{(red ? "[RED]" : "")}\\-{amount}" : null,
            (null, null, null), false, qualified && positiveGrouped ? groupingLoss : null, (positiveNamed, negativeNamed), ("-", null));
    }

    [Theory]
    [InlineData(false, false, "ms", "MY", "0", true, null, "-", true, true, true)]
    [InlineData(true, true, "ms", "MY", "0", true, null, "-", false, false, true)]
    [InlineData(false, false, "ms", "MY", "2", true, null, "-", true, true, true)]
    [InlineData(true, true, "ms", "MY", "2", true, null, "-", false, false, true)]
    [InlineData(false, false, "ms", "MY", "0", false, null, "-", true, true, true)]
    [InlineData(true, true, "ms", "MY", "0", false, null, "-", false, false, true)]
    [InlineData(false, false, "ms", "MY", "2", false, null, "-", true, true, true)]
    [InlineData(true, true, "ms", "MY", "2", false, null, "-", false, false, true)]
    [InlineData(true, false, "ms", "MY", "2", true, null, "-", true, true, false)]
    [InlineData(false, false, "id", "ID", "0", true, null, "-", true, true, false)]
    [InlineData(false, false, "ms", "MY", "3", true, null, "-", true, true, false)]
    [InlineData(false, false, "ms", "MY", "0", true, " ", "-", true, true, false)]
    [InlineData(true, true, "ms", "MY", "0", true, null, "-", true, false, false)]
    [InlineData(false, false, "ms", "MY", "0", true, null, null, true, true, false)]
    public Task MalaysianRinggitKeepsImmediateCurrencyAndOrdinaryOrRedNegative(bool positiveGrouped,
        bool negativeGrouped, string negativeLanguage, string negativeCountry, string precision,
        bool red, string? space, string? negativePrefix, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string unit = "[$RM-43E]";
        var amount = unit + (positiveGrouped ? "#,##0" : "0") + (precision == "2" ? ".00" : "");
        var separator = qualified ? (positiveGrouped, precision) switch
        {
            (true, "0") => "grouping separator",
            (false, "2") => "decimal separator",
            (true, "2") => "grouping and decimal separators",
            _ => null
        } : null;
        return AssertCurrencySignPair("ms", "MY", "MYR", precision, positiveGrouped, negativeGrouped, "MY", "RM",
            negativeLanguage, negativeCountry, "RM", red, qualified ? $"{amount};{(red ? "[RED]" : "")}\\-{amount}" : null,
            (space, space, null), false, separator is null ? null : $"Spreadsheet editors can use their configured {separator} in this Malaysian ringgit sign picture.",
            (positiveNamed, negativeNamed), (negativePrefix, null));
    }

    [Theory]
    [InlineData(false, false, "AU", "0", true, null, "-", true, true, true)]
    [InlineData(true, true, "AU", "0", true, null, "-", false, false, true)]
    [InlineData(false, false, "AU", "2", true, null, "-", true, true, true)]
    [InlineData(true, true, "AU", "2", true, null, "-", false, false, true)]
    [InlineData(false, false, "AU", "0", false, null, "-", true, true, true)]
    [InlineData(true, true, "AU", "0", false, null, "-", false, false, true)]
    [InlineData(false, false, "AU", "2", false, null, "-", true, true, true)]
    [InlineData(true, true, "AU", "2", false, null, "-", false, false, true)]
    [InlineData(true, false, "AU", "2", true, null, "-", true, true, false)]
    [InlineData(false, false, "NZ", "2", true, null, "-", true, true, false)]
    [InlineData(false, false, "US", "2", true, null, "-", true, true, false)]
    [InlineData(false, false, "AU", "3", true, null, "-", true, true, false)]
    [InlineData(false, false, "AU", "0", true, " ", "-", true, true, false)]
    [InlineData(true, true, "AU", "0", true, null, "-", true, false, false)]
    [InlineData(false, false, "AU", "0", true, null, null, true, true, false)]
    public Task AustralianDollarsKeepImmediateSymbolAndNegativeSign(bool positiveGrouped,
        bool negativeGrouped, string negativeCountry, string precision, bool red, string? space, string? negativePrefix,
        bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string unit = "[$$-C09]";
        var amount = unit + (positiveGrouped ? "#,##0" : "0") + (precision == "2" ? ".00" : "");
        var separator = qualified ? (positiveGrouped, precision) switch
        {
            (true, "0") => "grouping separator",
            (false, "2") => "decimal separator",
            (true, "2") => "grouping and decimal separators",
            _ => null
        } : null;
        return AssertCurrencySignPair("en", "AU", "AUD", precision, positiveGrouped, negativeGrouped, "AU", "$",
            "en", negativeCountry, "$", red, qualified ? $"{amount};{(red ? "[RED]" : "")}\\-{amount}" : null,
            (space, space, null), false, separator is null ? null : $"Spreadsheet editors can use their configured {separator} in this Australian dollar sign picture.",
            (positiveNamed, negativeNamed), (negativePrefix, null));
    }

    [Theory]
    [InlineData("0", false, false, "AU", "AU", true, true, true, true)]
    [InlineData("0", false, false, "AU", "NZ", true, true, true, false)]
    [InlineData("0", false, false, "US", "AU", true, true, true, false)]
    [InlineData("0", true, true, "AU", "AU", true, true, true, false)]
    [InlineData("0", true, false, "AU", "AU", true, true, true, false)]
    [InlineData("2", false, false, "AU", "AU", true, true, true, false)]
    [InlineData("0", false, false, "AU", "AU", false, true, true, false)]
    [InlineData("0", false, false, "AU", "AU", true, false, false, false)]
    [InlineData("0", false, false, "AU", "AU", true, true, false, false)]
    [InlineData("0", false, false, "AU", "AU", true, false, true, false)]
    public Task NamedAustralianWholeDollarRedParenthesesRequireExplicitMatchingSections(string precision,
        bool positiveGrouped, bool negativeGrouped, string positiveCountry, string negativeCountry, bool red,
        bool positiveNamed, bool negativeNamed, bool qualified) =>
        AssertCurrencySignPair("en", "AU", "AUD", precision, positiveGrouped, negativeGrouped, positiveCountry, "$",
            "en", negativeCountry, "$", red, qualified ? """[$$-C09]0;[RED]\([$$-C09]0\)""" : null,
            default, false, null, (positiveNamed, negativeNamed), ("(", ")"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamedAustralianWholeDollarPictureRequiresPermissionForCalcResave(bool columnDefault)
    {
        const string expected = """[$$-C09]0;[RED]\([$$-C09]0\)""";
        const string expectedLoss = "Calc saves this inherited Australian dollar picture as a direct cell picture in XLSX. Later edits to the named style's number picture do not update those saved cells.";
        const string amount = """
            <number:currency-symbol number:language="en" number:country="AU">$</number:currency-symbol>
            <number:number number:decimal-places="0" number:min-decimal-places="0" number:min-integer-digits="1"/>
            """;
        const string named = $"""
            <office:styles>
              <number:currency-style style:name="Nonnegative" style:volatile="true" number:language="en" number:country="AU">
                {amount}
              </number:currency-style>
              <number:currency-style style:name="AustralianWhole" number:language="en" number:country="AU">
                <style:text-properties fo:color="#ff0000"/><number:text>(</number:text>{amount}<number:text>)</number:text>
                <style:map style:condition="value()&gt;=0" style:apply-style-name="Nonnegative"/>
              </number:currency-style>
              <style:style style:name="Owner" style:family="table-cell" style:data-style-name="AustralianWhole"/>
            </office:styles>
            """;
        const string automatic = """
            <office:automatic-styles>
              <style:style style:name="Direct" style:family="table-cell" style:parent-style-name="Owner" style:data-style-name="AustralianWhole"/>
            </office:automatic-styles>
            """;
        var columns = columnDefault
            ? """<table:table-column table:default-cell-style-name="Owner" table:number-columns-repeated="3"/>"""
            : "";
        var ownerCell = columnDefault ? "" : """ table:style-name="Owner" """;
        using var source = SpreadsheetStyleTests.Package(named, automatic, $"""
            <table:table table:name="Amounts">{columns}<table:table-row>
              <table:table-cell{ownerCell} office:value-type="currency" office:currency="AUD" office:value="531.5"/>
              <table:table-cell{ownerCell} office:value-type="currency" office:currency="AUD" office:value="-531.5" table:formula="of:=-[.A1]"/>
              <table:table-cell table:style-name="Direct" office:value-type="currency" office:currency="AUD" office:value="-531.5"/>
            </table:table-row></table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(expectedLoss, Assert.Single(sink.Diagnostics).Message);

        source.Position = 0;
        output.SetLength(0);
        output.Position = 0;
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(expectedLoss, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "531.5", "-531.5", "-531.5" }, cells.Select(c => (string?)c.Element(Main + "v")));
        Assert.Equal("-A1", (string?)cells[1].Element(Main + "f"));
        Assert.All(cells, cell =>
        {
            Assert.Equal(expected, Code(zip, cell));
            Assert.Equal("AUD", (string?)cell.Descendants(SourceData + "scalar").Single().Attribute(Office + "currency"));
        });
        var styles = Read(zip, "xl/styles.xml");
        var xfs = styles.Descendants(Main + "cellXfs").Single().Elements(Main + "xf").ToArray();
        var native = cells.Select(c => xfs[(int)c.Attribute("s")!]).ToArray();
        Assert.Equal(new[] { "0", "0", "1" }, native.Select(xf => (string?)xf.Attribute("applyNumberFormat")));
        var owner = Assert.Single(styles.Descendants(Main + "cellStyle"),
            style => (string?)style.Attribute("name") == "Owner");
        Assert.All(native, xf => Assert.Equal((int)owner.Attribute("xfId")!, (int)xf.Attribute("xfId")!));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(true, true, "NL", "€", "2", true, " ", null, "-", true, true, true)]
    [InlineData(false, false, "NL", "€", "2", true, " ", null, "-", true, true, true)]
    [InlineData(true, true, "NL", "€", "2", false, " ", null, "-", true, true, true)]
    [InlineData(false, false, "NL", "€", "2", false, " ", null, "-", true, true, true)]
    [InlineData(false, false, "BE", "€", "2", true, " ", null, "-", true, true, false)]
    [InlineData(false, false, "NL", "fl", "2", true, " ", null, "-", true, true, false)]
    [InlineData(true, false, "NL", "€", "2", true, " ", null, "-", true, true, false)]
    [InlineData(false, false, "NL", "€", "2", true, " ", "-", null, true, true, false)]
    [InlineData(false, false, "NL", "€", "2", true, " ", "(", ")", true, true, false)]
    [InlineData(false, false, "NL", "€", "3", true, " ", null, "-", true, true, false)]
    [InlineData(false, false, "NL", "€", "2", true, null, null, "-", true, true, false)]
    [InlineData(false, false, "NL", "€", "2", true, " ", null, "-", false, false, false)]
    [InlineData(false, false, "NL", "€", "2", true, " ", null, "-", true, false, false)]
    public Task DutchEuroCentsKeepSpacedCurrencyAndTrailingMinus(bool positiveGrouped, bool negativeGrouped,
        string negativeCountry, string negativeSymbol, string precision, bool red, string? space, string? negativePrefix,
        string? negativeSuffix, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string prefix = @"[$€-413]\ ";
        var amount = prefix + (positiveGrouped ? "#,##0.00" : "0.00");
        var separator = positiveGrouped ? "grouping and decimal separators" : "decimal separator";
        return AssertCurrencySignPair("nl", "NL", "EUR", precision, positiveGrouped, negativeGrouped, "NL", "€",
            "nl", negativeCountry, negativeSymbol, red, qualified ? $"{amount};{(red ? "[RED]" : "")}{amount}\\-" : null,
            (space, space, null), false, qualified ? $"Spreadsheet editors can use their configured {separator} in this Dutch euro sign picture." : null,
            (positiveNamed, negativeNamed), (negativePrefix, negativeSuffix));
    }

    [Theory]
    [InlineData(true, true, "he", "IL", "\u200e₪", "0", true, " -", null, false, false, true)]
    [InlineData(false, false, "he", "IL", "\u200e₪", "0", true, " -", null, true, true, true)]
    [InlineData(true, true, "he", "IL", "\u200e₪", "2", true, " -", null, false, false, true)]
    [InlineData(false, false, "he", "IL", "\u200e₪", "2", true, " -", null, true, true, true)]
    [InlineData(true, true, "he", "IL", "\u200e₪", "0", false, " -", null, false, false, true)]
    [InlineData(false, false, "he", "IL", "\u200e₪", "0", false, " -", null, true, true, true)]
    [InlineData(true, true, "he", "IL", "\u200e₪", "2", false, " -", null, false, false, true)]
    [InlineData(false, false, "he", "IL", "\u200e₪", "2", false, " -", null, true, true, true)]
    [InlineData(false, false, "he", "IL", "₪", "2", true, " -", null, true, true, false)]
    [InlineData(false, false, "en", "US", "\u200e₪", "2", true, " -", null, true, true, false)]
    [InlineData(true, false, "he", "IL", "\u200e₪", "2", true, " -", null, true, true, false)]
    [InlineData(false, false, "he", "IL", "\u200e₪", "2", true, " ", "-", true, true, false)]
    [InlineData(false, false, "he", "IL", "\u200e₪", "2", true, "- ", null, true, true, false)]
    [InlineData(false, false, "he", "IL", "\u200e₪", "3", true, " -", null, true, true, false)]
    [InlineData(true, true, "he", "IL", "\u200e₪", "0", true, " -", null, true, false, false)]
    public Task IsraeliShekelsKeepDirectionMarkAndMinusAfterSymbol(bool positiveGrouped, bool negativeGrouped,
        string negativeLanguage, string negativeCountry, string negativeSymbol, string precision, bool red,
        string negativeSpace, string? negativePrefix, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string symbol = "\u200e₪";
        const string unit = "[$" + symbol + "-40D]";
        string Mask(bool grouped) => (grouped ? "#,##0" : "0") + (precision == "2" ? ".00" : "");
        var separator = qualified ? (positiveGrouped, precision) switch
        {
            (true, "0") => "grouping separator",
            (false, "2") => "decimal separator",
            (true, "2") => "grouping and decimal separators",
            _ => null
        } : null;
        return AssertCurrencySignPair("he", "IL", "ILS", precision, positiveGrouped, negativeGrouped, "IL", symbol,
            negativeLanguage, negativeCountry, negativeSymbol, red,
            qualified ? $"{unit}\\ {Mask(positiveGrouped)};{(red ? "[RED]" : "")}{unit}\" -\"{Mask(negativeGrouped)}" : null,
            (" ", negativeSpace, null), false,
            separator is null ? null : $"Spreadsheet editors can use their configured {separator} in this Israeli shekel sign picture.",
            (positiveNamed, negativeNamed), (negativePrefix, null));
    }

    [Theory]
    [InlineData(true, true, "cs", "CZ", "0", true, " ", "-", null, false, false, true)]
    [InlineData(false, false, "cs", "CZ", "0", true, " ", "-", null, true, true, true)]
    [InlineData(true, true, "cs", "CZ", "2", true, " ", "-", null, false, false, true)]
    [InlineData(false, false, "cs", "CZ", "2", true, " ", "-", null, true, true, true)]
    [InlineData(true, true, "cs", "CZ", "0", false, " ", "-", null, false, false, true)]
    [InlineData(false, false, "cs", "CZ", "0", false, " ", "-", null, true, true, true)]
    [InlineData(true, true, "cs", "CZ", "2", false, " ", "-", null, false, false, true)]
    [InlineData(false, false, "cs", "CZ", "2", false, " ", "-", null, true, true, true)]
    [InlineData(false, false, "sk", "SK", "2", true, " ", "-", null, true, true, false)]
    [InlineData(true, false, "cs", "CZ", "2", true, " ", "-", null, true, true, false)]
    [InlineData(false, false, "cs", "CZ", "2", true, " ", null, "-", true, true, false)]
    [InlineData(false, false, "cs", "CZ", "2", true, "\u00a0", "-", null, true, true, false)]
    [InlineData(false, false, "cs", "CZ", "3", true, " ", "-", null, true, true, false)]
    [InlineData(true, true, "cs", "CZ", "0", true, " ", "-", null, true, false, false)]
    public Task CzechKorunaKeepsSpacedSuffixAndSignedAmount(bool positiveGrouped, bool negativeGrouped,
        string negativeLanguage, string negativeCountry, string precision, bool red, string space,
        string? negativePrefix, string? negativeSuffix, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string suffix = @"\ [$Kč-405]";
        var amount = (positiveGrouped ? "#,##0" : "0") + (precision == "2" ? ".00" : "") + suffix;
        var separator = qualified ? (positiveGrouped, precision) switch
        {
            (true, "0") => "grouping separator",
            (false, "2") => "decimal separator",
            (true, "2") => "grouping and decimal separators",
            _ => null
        } : null;
        return AssertCurrencySignPair("cs", "CZ", "CZK", precision, positiveGrouped, negativeGrouped, "CZ", "Kč",
            negativeLanguage, negativeCountry, "Kč", red, qualified ? $"{amount};{(red ? "[RED]" : "")}\\-{amount}" : null,
            (space, space, null), true,
            separator is null ? null : $"Spreadsheet editors can use their configured {separator} in this Czech koruna sign picture.",
            (positiveNamed, negativeNamed), (negativePrefix, negativeSuffix));
    }

    [Theory]
    [InlineData(true, true, "ZA", "R", "0", false, " ", "-", false, false, true)]
    [InlineData(true, true, "ZA", "R", "2", false, " ", "-", false, false, true)]
    [InlineData(true, true, "ZA", "R", "0", true, " ", "-", false, false, true)]
    [InlineData(true, true, "ZA", "R", "2", true, " ", "-", false, false, true)]
    [InlineData(true, true, "US", "R", "2", true, " ", "-", false, false, false)]
    [InlineData(true, true, "ZA", "A$", "2", true, " ", "-", false, false, false)]
    [InlineData(true, true, "ZA", "R", "2", true, " ", " -", false, false, false)]
    [InlineData(true, true, "ZA", "R", "2", true, "\u00a0", "-", false, false, false)]
    [InlineData(true, false, "ZA", "R", "2", true, " ", "-", false, false, false)]
    [InlineData(false, false, "ZA", "R", "2", true, " ", "-", false, false, false)]
    [InlineData(true, true, "ZA", "R", "3", true, " ", "-", false, false, false)]
    [InlineData(true, true, "ZA", "R", "2", true, " ", "-", true, false, false)]
    [InlineData(true, true, "ZA", "R", "2", true, " ", "-", true, true, false)]
    public Task SouthAfricanRandKeepsSpacedPositiveAndTightNegative(bool positiveGrouped, bool negativeGrouped,
        string negativeCountry, string negativeSymbol, string precision, bool red, string positiveSpace,
        string negativeText, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string unit = "[$R-1C09]";
        var mask = precision == "0" ? "#,##0" : "#,##0.00";
        var separator = precision == "0" ? "grouping separator" : "grouping and decimal separators";
        return AssertCurrencySignPair("en", "ZA", "ZAR", precision, positiveGrouped, negativeGrouped, "ZA", "R",
            "en", negativeCountry, negativeSymbol, red, qualified ? $"{unit}\\ {mask};{(red ? "[RED]" : "")}{unit}\\-{mask}" : null,
            (positiveSpace, negativeText, null), false,
            qualified ? $"Spreadsheet editors can use their configured {separator} in this South African rand sign picture." : null,
            (positiveNamed, negativeNamed), (null, null));
    }

    [Theory]
    [InlineData(true, true, "zh", "CN", "￥", "0", false, "-", null, false, false, true)]
    [InlineData(true, true, "zh", "CN", "￥", "2", false, "-", null, false, false, true)]
    [InlineData(true, true, "zh", "CN", "￥", "0", true, "-", null, false, false, true)]
    [InlineData(true, true, "zh", "CN", "￥", "2", true, "-", null, false, false, true)]
    [InlineData(true, true, "ja", "JP", "￥", "2", true, "-", null, false, false, false)]
    [InlineData(true, true, "zh", "CN", "¥", "2", true, "-", null, false, false, false)]
    [InlineData(true, true, "zh", "CN", "￥", "2", true, null, "-", false, false, false)]
    [InlineData(true, true, "zh", "CN", "￥", "2", true, "- ", null, false, false, false)]
    [InlineData(true, false, "zh", "CN", "￥", "2", true, "-", null, false, false, false)]
    [InlineData(false, false, "zh", "CN", "￥", "2", true, "-", null, false, false, false)]
    [InlineData(true, true, "zh", "CN", "￥", "3", true, "-", null, false, false, false)]
    [InlineData(true, true, "zh", "CN", "￥", "2", true, "-", null, true, false, false)]
    [InlineData(true, true, "zh", "CN", "￥", "2", true, "-", null, true, true, false)]
    public Task ChineseYuanKeepsFullwidthSignAndItsOwnLocale(bool positiveGrouped, bool negativeGrouped,
        string negativeLanguage, string negativeCountry, string negativeSymbol, string precision, bool red,
        string? negativePrefix, string? negativeText, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string unit = "[$￥-804]";
        var mask = precision == "0" ? "#,##0" : "#,##0.00";
        var separator = precision == "0" ? "grouping separator" : "grouping and decimal separators";
        return AssertCurrencySignPair("zh", "CN", "CNY", precision, positiveGrouped, negativeGrouped, "CN", "￥",
            negativeLanguage, negativeCountry, negativeSymbol, red,
            qualified ? $"{unit}{mask};{(red ? "[RED]" : "")}\\-{unit}{mask}" : null,
            (null, negativeText, null), false,
            qualified ? $"Spreadsheet editors can use their configured {separator} in this Chinese yuan sign picture." : null,
            (positiveNamed, negativeNamed), (negativePrefix, null));
    }

    [Theory]
    [InlineData(true, true, "pl", "PL", "zł", "0", false, " ", "-", false, false, true)]
    [InlineData(true, true, "pl", "PL", "zł", "2", false, " ", "-", false, false, true)]
    [InlineData(true, true, "pl", "PL", "zł", "0", true, " ", "-", false, false, true)]
    [InlineData(true, true, "pl", "PL", "zł", "2", true, " ", "-", false, false, true)]
    [InlineData(true, true, "cs", "CZ", "zł", "2", true, " ", "-", false, false, false)]
    [InlineData(true, true, "pl", "PL", "USD", "2", true, " ", "-", false, false, false)]
    [InlineData(true, true, "pl", "PL", "zł", "2", true, "\u00a0", "-", false, false, false)]
    [InlineData(true, true, "pl", "PL", "zł", "2", true, "", "-", false, false, false)]
    [InlineData(true, false, "pl", "PL", "zł", "2", true, " ", "-", false, false, false)]
    [InlineData(false, false, "pl", "PL", "zł", "2", true, " ", "-", false, false, false)]
    [InlineData(true, true, "pl", "PL", "zł", "3", true, " ", "-", false, false, false)]
    [InlineData(true, true, "pl", "PL", "zł", "2", true, " ", "-", true, false, false)]
    [InlineData(true, true, "pl", "PL", "zł", "2", true, " ", "-", true, true, false)]
    public Task PolishZlotyKeepsLeadingMinusAndSpacedSuffix(bool positiveGrouped, bool negativeGrouped,
        string negativeLanguage, string negativeCountry, string negativeSymbol, string precision, bool red,
        string spacing, string negativePrefix, bool positiveNamed, bool negativeNamed, bool qualified)
    {
        const string suffix = @"\ [$zł-415]";
        var amount = (precision == "0" ? "#,##0" : "#,##0.00") + suffix;
        var separator = precision == "0" ? "grouping separator" : "grouping and decimal separators";
        return AssertCurrencySignPair("pl", "PL", "PLN", precision, positiveGrouped, negativeGrouped, "PL", "zł",
            negativeLanguage, negativeCountry, negativeSymbol, red, qualified ? $"{amount};{(red ? "[RED]" : "")}\\-{amount}" : null,
            (spacing, spacing, null), true,
            qualified ? $"Spreadsheet editors can use their configured {separator} in this Polish zloty sign picture." : null,
            (positiveNamed, negativeNamed), (negativePrefix, null));
    }

    [Theory]
    [InlineData(" ", 0, "fr", "FR", "€", true)]
    [InlineData("\u00a0", 0, "fr", "FR", "€", false)]
    [InlineData("", 0, "fr", "FR", "€", false)]
    [InlineData(" ", 0, "en", "GB", "£", false)]
    public Task NamedFrenchEuroSignPairRequiresMatchingWholeUnitsAndOrdinarySpace(string separator, int precision,
        string negativeLanguage, string negativeCountry, string negativeCurrency, bool qualified)
        => AssertFrenchEuroSignPair(separator, precision, negativeLanguage, negativeCountry, negativeCurrency,
            qualified ? @"0\ [$€-40C];[RED]\(0\ [$€-40C]\)" : null, null);

    [Fact]
    public Task NamedFrenchEuroCentsRequireLossPermissionForTheDecimalSeparator()
        => AssertFrenchEuroSignPair(" ", 2, "fr", "FR", "€",
            @"0.00\ [$€-40C];[RED]\(0.00\ [$€-40C]\)",
            "Excel uses its configured decimal separator in this French euro sign picture.");

    private static async Task AssertFrenchEuroSignPair(string separator, int precision, string negativeLanguage,
        string negativeCountry, string negativeCurrency, string? expected, string? displayLoss)
    {
        const string unsupported = "Conditional, colored or extended number-format properties are not implemented.";
        var number = $"""<number:number number:decimal-places="{precision}"/><number:text>{separator}</number:text>""";
        var named = $"""
            <office:styles>
              <number:currency-style style:name="Nonnegative" style:volatile="true" number:language="fr" number:country="FR">
                {number}<number:currency-symbol number:language="fr" number:country="FR">€</number:currency-symbol>
              </number:currency-style>
              <number:currency-style style:name="Negative" number:language="fr" number:country="FR">
                <style:text-properties fo:color="#ff0000"/><number:text>(</number:text>
                {number}<number:currency-symbol number:language="{negativeLanguage}" number:country="{negativeCountry}">{negativeCurrency}</number:currency-symbol>
                <number:text>)</number:text>
                <style:map style:condition="value()&gt;=0" style:apply-style-name="Nonnegative"/>
              </number:currency-style>
            </office:styles>
            """;
        const string automatic = """
            <office:automatic-styles>
              <style:style style:name="Euros" style:family="table-cell" style:data-style-name="Negative"/>
            </office:automatic-styles>
            """;
        using var source = SpreadsheetStyleTests.Package(named, automatic, Table("""
            <table:table-cell table:style-name="Euros" office:value-type="currency" office:currency="EUR" office:value="0.5"/>
            <table:table-cell table:style-name="Euros" office:value-type="currency" office:currency="EUR" office:value="-0.5" table:formula="of:=-[.A1]"/>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var requiresLoss = expected is null || displayLoss is not null;
        if (requiresLoss)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
                source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            if (displayLoss is null) { Assert.NotEmpty(sink.Diagnostics); }
            else { Assert.Equal(displayLoss, Assert.Single(sink.Diagnostics).Message); }
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output, new(requiresLoss ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict),
            budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "0.5", "-0.5" }, cells.Select(c => (string?)c.Element(Main + "v")));
        Assert.Equal("-A1", (string?)cells[1].Element(Main + "f"));
        Assert.All(cells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            Assert.Equal("EUR", (string?)cell.Descendants(SourceData + "scalar").Single().Attribute(Office + "currency"));
            if (expected is not null) { Assert.Equal(expected, Code(zip, cell)); }
            else { Assert.DoesNotContain(';', Code(zip, cell)); }
        });
        if (displayLoss is not null) { Assert.Equal(displayLoss, Assert.Single(sink.Diagnostics).Message); }
        else if (expected is not null) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message == unsupported); }
    }

    [Theory]
    [InlineData("–", "FR", true, true)]
    [InlineData("-", "FR", true, false)]
    [InlineData("–", "DE", true, false)]
    [InlineData("–", "FR", false, false)]
    public Task NamedFrenchEuroSignBranchesKeepTheExactZeroDash(string zeroText, string negativeCountry,
        bool red, bool qualified)
    {
        const string amount = """<number:number number:decimal-places="0"/><number:text> </number:text>""";
        const string positive = amount + """<number:currency-symbol number:language="fr" number:country="FR">€</number:currency-symbol>""";
        var negative = amount + $"""<number:currency-symbol number:language="{(negativeCountry == "FR" ? "fr" : "de")}" number:country="{negativeCountry}">€</number:currency-symbol>""";
        return AssertMappedZeroDash(("fr", "FR", "EUR"), ("number", $"<number:text>{zeroText}</number:text>"), positive, negative, red,
            qualified ? """0\ [$€-40C];[RED]\(0\ [$€-40C]\);\–""" : null);
    }

    [Theory]
    [InlineData("–", "0", false, false, "￥", true, """[$￥-411]0;[RED]\([$￥-411]0\);\–""")]
    [InlineData("–", "0", true, true, "￥", true, """[$￥-411]#,##0;[RED]\([$￥-411]#,##0\);\–""")]
    [InlineData("–", "0", false, true, "￥", true, null)]
    [InlineData("–", "2", false, false, "￥", true, null)]
    [InlineData("—", "0", false, false, "￥", true, null)]
    [InlineData("–", "0", false, false, "¥", true, null)]
    [InlineData("–", "0", false, false, "￥", false, null)]
    public Task NamedJapaneseYenSignBranchesKeepTheExactZeroDash(string zeroText, string precision,
        bool positiveGrouped, bool negativeGrouped, string negativeSymbol, bool red, string? expected)
    {
        string Amount(bool grouped, string symbol) => $"""
            <number:currency-symbol number:language="ja" number:country="JP">{symbol}</number:currency-symbol>
            <number:number number:decimal-places="{precision}" number:grouping="{(grouped ? "true" : "false")}"/>
            """;
        return AssertMappedZeroDash(("ja", "JP", "JPY"), ("number", $"<number:text>{zeroText}</number:text>"), Amount(positiveGrouped, "￥"),
            Amount(negativeGrouped, negativeSymbol), red, expected);
    }

    [Theory]
    [InlineData("-", 2, false, """[$-40C]0.00;[RED]\(0.00\);\-""")]
    [InlineData("zéro", 2, false, null)]
    [InlineData("–", 2, false, null)]
    [InlineData("-", 3, false, null)]
    [InlineData("-", 2, true, null)]
    public Task NamedFrenchDecimalSignBranchesKeepTheExactZeroHyphen(string zeroText, int negativePrecision,
        bool grouped, string? expected)
    {
        const string displayLoss = "Excel uses its configured decimal separator in this French decimal picture.";
        string Amount(int precision) => $"""
            <number:number number:decimal-places="{precision}" number:min-decimal-places="{precision}"
                number:min-integer-digits="1" number:grouping="{(grouped ? "true" : "false")}"/>
            """;
        return AssertMappedZeroDash(("fr", "FR", null), "number", ("number", $"<number:text>{zeroText}</number:text>", ""),
            Amount(2), Amount(negativePrecision), true, expected, displayLoss, "");
    }

    [Theory]
    [InlineData("–", " ", 2, true, true)]
    [InlineData("—", " ", 2, true, false)]
    [InlineData("–", "", 2, true, false)]
    [InlineData("–", "\u00a0", 2, true, false)]
    [InlineData("–", " ", 3, true, false)]
    [InlineData("–", " ", 2, false, false)]
    public Task NamedFrenchPercentageSignBranchesKeepTheExactZeroDash(string zeroText, string separator,
        int negativePrecision, bool red, bool qualified)
    {
        const string displayLoss = "Excel uses its configured decimal and grouping separators in this regional sign picture.";
        string Amount(int precision) => $"""<number:number number:decimal-places="{precision}"/><number:text>{separator}%</number:text>""";
        return AssertMappedZeroDash(("fr", "FR", null), ("number", $"<number:text>{zeroText}</number:text>"), Amount(2), Amount(negativePrecision), red,
            qualified ? """[$-40C]0.00\ %;[RED]\(0.00\ %\);\–""" : null, displayLoss);
    }

    [Theory]
    [InlineData(false, false, "SE", "SE", "– ", true, """0.00\ [$kr-41D];[RED]\(0.00\ [$kr-41D]\);"– "[$kr-41D]""")]
    [InlineData(true, true, "SE", "SE", "– ", true, """#,##0.00\ [$kr-41D];[RED]\(#,##0.00\ [$kr-41D]\);"– "[$kr-41D]""")]
    [InlineData(true, false, "SE", "SE", "– ", true, """#,##0.00\ [$kr-41D];[RED]\(0.00\ [$kr-41D]\);"– "[$kr-41D]""")]
    [InlineData(false, true, "SE", "SE", "– ", true, """0.00\ [$kr-41D];[RED]\(#,##0.00\ [$kr-41D]\);"– "[$kr-41D]""")]
    [InlineData(false, false, "NO", "SE", "– ", true, null)]
    [InlineData(false, false, "SE", "NO", "– ", true, null)]
    [InlineData(false, false, "SE", "SE", "— ", true, null)]
    [InlineData(false, false, "SE", "SE", "– ", false, null)]
    public Task NamedSwedishKronaSignBranchesRequireMatchingAmountsAndExactZero(bool positiveGrouped,
        bool negativeGrouped, string negativeCountry, string zeroCountry, string zeroText, bool red, string? expected)
    {
        const string displayLoss = "Excel uses its configured decimal and grouping separators in this regional sign picture.";
        static string Symbol(string country) =>
            $"""<number:currency-symbol number:language="{(country == "SE" ? "sv" : "nb")}" number:country="{country}">kr</number:currency-symbol>""";
        static string Amount(bool grouped, string country) =>
            $"""<number:number number:decimal-places="2" number:grouping="{(grouped ? "true" : "false")}"/><number:text> </number:text>{Symbol(country)}""";
        return AssertMappedZeroDash(("sv", "SE", "SEK"), ("currency", $"<number:text>{zeroText}</number:text>{Symbol(zeroCountry)}"),
            Amount(positiveGrouped, "SE"), Amount(negativeGrouped, negativeCountry), red, expected, displayLoss);
    }

    [Theory]
    [InlineData(false, false, "dash", 0, "CA", true, """[$$-1009]0;[RED]\([$$-1009]0\);[$$-1009]\–""")]
    [InlineData(true, true, "dash", 0, "CA", true, """[$$-1009]#,##0;[RED]\([$$-1009]#,##0\);[$$-1009]\–""")]
    [InlineData(false, false, "number", 0, "CA", true, """[$$-1009]0;[RED]\([$$-1009]0\);[$$-1009]0""")]
    [InlineData(true, true, "number", 0, "CA", true, """[$$-1009]#,##0;[RED]\([$$-1009]#,##0\);[$$-1009]#,##0""")]
    [InlineData(true, false, "dash", 0, "CA", true, null)]
    [InlineData(true, true, "ungrouped-number", 0, "CA", true, null)]
    [InlineData(true, true, "dash", 1, "CA", true, null)]
    [InlineData(true, true, "dash", 0, "US", true, null)]
    [InlineData(false, false, "em-dash", 0, "CA", true, null)]
    [InlineData(false, false, "dash", 0, "CA", false, null)]
    public Task NamedCanadianWholeDollarSectionsRequireMatchingMasksAndExactZero(bool positiveGrouped,
        bool negativeGrouped, string zero, int precision, string negativeCountry, bool red, string? expected)
    {
        static string Symbol(string country) =>
            $"""<number:currency-symbol number:language="en" number:country="{country}">$</number:currency-symbol>""";
        static string Amount(bool grouped, int decimalPlaces, string country) =>
            $"""{Symbol(country)}<number:number number:decimal-places="{decimalPlaces}" number:grouping="{(grouped ? "true" : "false")}"/>""";
        var exactZero = zero switch
        {
            "number" => Amount(positiveGrouped, 0, "CA"),
            "ungrouped-number" => Amount(false, 0, "CA"),
            "em-dash" => Symbol("CA") + "<number:text>—</number:text>",
            _ => Symbol("CA") + "<number:text>–</number:text>"
        };
        return AssertMappedZeroDash(("en", "CA", "CAD"), ("currency", exactZero), Amount(positiveGrouped, precision, "CA"),
            Amount(negativeGrouped, precision, negativeCountry), red, expected);
    }

    [Theory]
    [InlineData(false, 0, "CA", "dash", " ", true, """0\ [$$-C0C];[RED]\(0\ [$$-C0C]\);"– "[$$-C0C]""")]
    [InlineData(false, 0, "CA", "number", " ", true, """0\ [$$-C0C];[RED]\(0\ [$$-C0C]\);0\ [$$-C0C]""")]
    [InlineData(true, 0, "CA", "dash", " ", true, null)]
    [InlineData(false, 2, "CA", "dash", " ", true, null)]
    [InlineData(false, 0, "US", "dash", " ", true, null)]
    [InlineData(false, 0, "CA", "dash", "  ", true, null)]
    [InlineData(false, 0, "CA", "bare-dash", " ", true, null)]
    [InlineData(false, 0, "CA", "dash", " ", false, null)]
    public Task NamedFrenchCanadianWholeDollarSectionsRequireTheExactTrailingCurrencyAndZero(bool grouped,
        int precision, string negativeCountry, string zero, string space, bool red, string? expected)
    {
        static string Symbol(string country) =>
            $"""<number:currency-symbol number:language="{(country == "CA" ? "fr" : "en")}" number:country="{country}">$</number:currency-symbol>""";
        string Amount(string country) =>
            $"""<number:number number:decimal-places="{precision}" number:grouping="{(grouped ? "true" : "false")}"/><number:text>{space}</number:text>{Symbol(country)}""";
        var exactZero = zero switch
        {
            "number" => Amount("CA"),
            "bare-dash" => "<number:text>–</number:text>",
            _ => $"<number:text>–{space}</number:text>{Symbol("CA")}"
        };
        return AssertMappedZeroDash(("fr", "CA", "CAD"), ("currency", exactZero), Amount("CA"), Amount(negativeCountry), red, expected);
    }

    private const string FrenchCanadianCentsAmount = """
        <number:number number:decimal-places="2" number:min-decimal-places="2" number:min-integer-digits="1"/>
        <number:text> </number:text><number:currency-symbol number:language="fr" number:country="CA">$</number:currency-symbol>
        """;

    [Fact]
    public Task NamedFrenchCanadianCentsWithBareZeroDashRetainTheEditablePictureWithLossPermission()
    {
        const string format = """0.00\ [$$-C0C];[RED]\(0.00\ [$$-C0C]\);\–""";
        const string displayLoss = "Excel uses its configured decimal separator in this French-Canadian dollar format.";
        return AssertMappedZeroDash(("fr", "CA", null), "currency", ("number", "<number:text>–</number:text>", ""),
            FrenchCanadianCentsAmount, FrenchCanadianCentsAmount, true, format, displayLoss, "");
    }

    [Fact]
    public async Task ForeignFrenchCanadianZeroCurrencyKeepsOrderedFallbackDiagnostics()
    {
        const string zero = """
            <number:text>– </number:text><number:currency-symbol number:language="en" number:country="US">$</number:currency-symbol>
            """;
        const string volatileStyle = "Unsupported XML attribute. Source attribute {urn:oasis:names:tc:opendocument:xmlns:style:1.0}volatile on element {urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0}currency-style.";
        const string unsupportedProperty = "Conditional, colored or extended number-format properties are not implemented.";
        var (strict, lossy) = await AssertMappedZeroDash(("fr", "CA", null), "currency", ("currency", zero, ""),
            FrenchCanadianCentsAmount, FrenchCanadianCentsAmount, true, null, null, "");

        Assert.Equal(volatileStyle, strict);
        Assert.Equal(new[] { volatileStyle, volatileStyle, unsupportedProperty, unsupportedProperty, unsupportedProperty }, lossy);
    }

    [Theory]
    [InlineData(true, true, "", "dash", "CA", """[$$-1009]#,##0.00;[RED]\([$$-1009]#,##0.00\);[$$-1009]\–""")]
    [InlineData(false, false, "", "number", "CA", """[$$-1009]0.00;[RED]\([$$-1009]0.00\);[$$-1009]0.00""")]
    [InlineData(true, true, ")", "dash", "CA", """[$$-1009]#,##0.00_);[RED]\([$$-1009]#,##0.00\);[$$-1009]\–_)""")]
    [InlineData(false, false, ")", "number", "CA", """[$$-1009]0.00_);[RED]\([$$-1009]0.00\);[$$-1009]0.00_)""")]
    [InlineData(true, false, ")", "dash", "CA", null)]
    [InlineData(true, true, "]", "dash", "CA", null)]
    [InlineData(true, true, ")", "plain-dash", "CA", null)]
    [InlineData(true, true, ")", "literal-space", "CA", null)]
    [InlineData(true, true, ")", "wrong-offset", "CA", null)]
    [InlineData(false, false, ")", "dash", "US", null)]
    public Task NamedCanadianCentSectionsKeepOnlyMatchingClosingParenthesisReserves(bool positiveGrouped,
        bool negativeGrouped, string reserve, string zero, string negativeCountry, string? expected)
    {
        static string Symbol(string country) =>
            $"""<number:currency-symbol number:language="en" number:country="{country}">$</number:currency-symbol>""";
        static string Amount(bool grouped, string country) =>
            $"""{Symbol(country)}<number:number number:decimal-places="2" number:grouping="{(grouped ? "true" : "false")}"/>""";
        static string Blank(string glyph, string text) =>
            $"""<number:text xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" loext:blank-width-char="{glyph}">{text}</number:text>""";
        var width = reserve.Length == 0 ? "" : Blank(reserve, " ");
        var exactZero = zero switch
        {
            "number" => Amount(positiveGrouped, "CA") + width,
            "literal-space" => Symbol("CA") + "<number:text>– </number:text>",
            "wrong-offset" => Symbol("CA") + Blank(reserve, "– "),
            _ => Symbol("CA") + (reserve.Length == 0 || zero == "plain-dash"
                ? "<number:text>–</number:text>" : Blank(reserve + "1", "– "))
        };
        return AssertMappedZeroDash(("en", "CA", "CAD"), ("currency", exactZero), Amount(positiveGrouped, "CA") + width,
            Amount(negativeGrouped, negativeCountry), true, expected);
    }

    [Theory]
    [InlineData(true, true, 2, "AT", "dash", " ", """#,##0.00\ [$€-C07];[RED]\(#,##0.00\ [$€-C07]\);"– "[$€-C07]""")]
    [InlineData(false, false, 2, "AT", "dash", " ", """0.00\ [$€-C07];[RED]\(0.00\ [$€-C07]\);"– "[$€-C07]""")]
    [InlineData(true, true, 2, "AT", "number", " ", """#,##0.00\ [$€-C07];[RED]\(#,##0.00\ [$€-C07]\);#,##0.00\ [$€-C07]""")]
    [InlineData(false, false, 2, "AT", "number", " ", """0.00\ [$€-C07];[RED]\(0.00\ [$€-C07]\);0.00\ [$€-C07]""")]
    [InlineData(true, false, 2, "AT", "dash", " ", null)]
    [InlineData(true, true, 3, "AT", "dash", " ", null)]
    [InlineData(true, true, 2, "DE", "dash", " ", null)]
    [InlineData(true, true, 2, "AT", "ungrouped-number", " ", null)]
    [InlineData(false, false, 2, "AT", "em-dash", " ", null)]
    [InlineData(false, false, 2, "AT", "dash", "\u00a0", null)]
    public Task NamedAustrianEuroCentSectionsRequireMatchingMasksAndExplicitSuffixedCurrency(bool positiveGrouped,
        bool negativeGrouped, int negativePrecision, string negativeCountry, string zero, string space, string? expected)
        => AssertNamedTrailingEuroCentSections("AT", positiveGrouped, negativeGrouped, negativePrecision, negativeCountry,
            zero, "AT", space, expected);

    [Theory]
    [InlineData(true, true, 2, "DE", "dash", "DE", """#,##0.00\ [$€-407];[RED]\(#,##0.00\ [$€-407]\);"– "[$€-407]""")]
    [InlineData(false, false, 2, "DE", "dash", "DE", """0.00\ [$€-407];[RED]\(0.00\ [$€-407]\);"– "[$€-407]""")]
    [InlineData(true, true, 2, "DE", "number", "DE", """#,##0.00\ [$€-407];[RED]\(#,##0.00\ [$€-407]\);#,##0.00\ [$€-407]""")]
    [InlineData(false, false, 2, "DE", "number", "DE", """0.00\ [$€-407];[RED]\(0.00\ [$€-407]\);0.00\ [$€-407]""")]
    [InlineData(true, false, 2, "DE", "dash", "DE", null)]
    [InlineData(true, true, 3, "DE", "dash", "DE", null)]
    [InlineData(true, true, 2, "AT", "dash", "DE", null)]
    [InlineData(true, true, 2, "DE", "dash", "AT", null)]
    [InlineData(true, true, 2, "DE", "ungrouped-number", "DE", null)]
    public Task NamedGermanEuroCentSectionsKeepExactZeroAndMatchingExplicitSuffixedCurrency(bool positiveGrouped,
        bool negativeGrouped, int negativePrecision, string negativeCountry, string zero, string zeroCountry, string? expected)
        => AssertNamedTrailingEuroCentSections("DE", positiveGrouped, negativeGrouped, negativePrecision, negativeCountry,
            zero, zeroCountry, " ", expected);

    [Theory]
    [InlineData(true, true, 2, "FR", "dash", "FR", """#,##0.00\ [$€-40C];[RED]\(#,##0.00\ [$€-40C]\);"– "[$€-40C]""")]
    [InlineData(false, false, 2, "FR", "dash", "FR", """0.00\ [$€-40C];[RED]\(0.00\ [$€-40C]\);"– "[$€-40C]""")]
    [InlineData(true, true, 2, "FR", "number", "FR", """#,##0.00\ [$€-40C];[RED]\(#,##0.00\ [$€-40C]\);#,##0.00\ [$€-40C]""")]
    [InlineData(false, false, 2, "FR", "number", "FR", """0.00\ [$€-40C];[RED]\(0.00\ [$€-40C]\);0.00\ [$€-40C]""")]
    [InlineData(true, false, 2, "FR", "dash", "FR", null)]
    [InlineData(true, true, 3, "FR", "dash", "FR", null)]
    [InlineData(true, true, 2, "DE", "dash", "FR", null)]
    [InlineData(true, true, 2, "FR", "dash", "DE", null)]
    [InlineData(true, true, 2, "FR", "ungrouped-number", "FR", null)]
    public Task NamedFrenchEuroCentSectionsKeepExactZeroAndMatchingExplicitSuffixedCurrency(bool positiveGrouped,
        bool negativeGrouped, int negativePrecision, string negativeCountry, string zero, string zeroCountry, string? expected)
        => AssertNamedTrailingEuroCentSections("FR", positiveGrouped, negativeGrouped, negativePrecision, negativeCountry,
            zero, zeroCountry, " ", expected);

    [Theory]
    [InlineData("es", "ES", "C0A", "dash", "ES", true, true, true)]
    [InlineData("es", "ES", "C0A", "number", "ES", true, true, true)]
    [InlineData("pt", "PT", "816", "dash", "PT", true, true, true)]
    [InlineData("pt", "PT", "816", "number", "PT", true, true, true)]
    [InlineData("es", "ES", "C0A", "dash", "PT", true, true, false)]
    [InlineData("es", "ES", "C0A", "ungrouped-number", "ES", true, true, false)]
    [InlineData("es", "ES", "C0A", "dash", "ES", false, true, false)]
    [InlineData("es", "ES", "C0A", "dash", "ES", true, false, false)]
    [InlineData("it", "IT", "410", "dash", "IT", true, true, false)]
    public Task NamedGroupedTrailingEuroWithLeadingMinusKeepsExactZero(string language, string country, string lcid,
        string zero, string zeroCountry, bool red, bool negativeMinus, bool qualified)
    {
        const string separatorLoss = "Excel uses its configured decimal and grouping separators in this regional sign picture.";
        static string Symbol(string language, string country) =>
            $"""<number:currency-symbol number:language="{language}" number:country="{country}">€</number:currency-symbol>""";
        static string Amount(string symbol, bool grouped) =>
            $"""<number:number number:decimal-places="2" number:grouping="{(grouped ? "true" : "false")}"/><number:text> </number:text>{symbol}""";
        var symbol = Symbol(language, country);
        var zeroSymbol = Symbol(zeroCountry == country ? language : "pt", zeroCountry);
        var exactZero = zero == "dash" ? "<number:text>– </number:text>" + zeroSymbol : Amount(zeroSymbol, zero == "number");
        var amount = $"#,##0.00\\ [$€-{lcid}]";
        var expectedZero = zero == "dash" ? $"\"– \"[$€-{lcid}]" : amount;
        var expected = qualified ? $"{amount};[RED]\\-{amount};{expectedZero}" : null;
        return AssertMappedZeroDash((language, country, "EUR"), "currency", ("currency", exactZero, ""),
            Amount(symbol, true), Amount(symbol, true), red, expected, separatorLoss, "", negativeMinus);
    }

    private static Task AssertNamedTrailingEuroCentSections(string country, bool positiveGrouped, bool negativeGrouped,
        int negativePrecision, string negativeCountry, string zero, string zeroCountry, string space, string? expected)
    {
        const string separatorLoss = "Excel uses its configured decimal and grouping separators in this regional sign picture.";
        static string EuroLanguage(string country) => country == "FR" ? "fr" : "de";
        static string Symbol(string country) =>
            $"""<number:currency-symbol number:language="{EuroLanguage(country)}" number:country="{country}">€</number:currency-symbol>""";
        string Amount(bool grouped, int decimalPlaces, string symbolCountry) =>
            $"""<number:number number:decimal-places="{decimalPlaces}" number:grouping="{(grouped ? "true" : "false")}"/><number:text>{space}</number:text>{Symbol(symbolCountry)}""";
        var exactZero = zero switch
        {
            "number" => Amount(positiveGrouped, 2, zeroCountry),
            "ungrouped-number" => Amount(false, 2, zeroCountry),
            "em-dash" => $"<number:text>—{space}</number:text>" + Symbol(zeroCountry),
            _ => $"<number:text>–{space}</number:text>" + Symbol(zeroCountry)
        };
        return AssertMappedZeroDash((EuroLanguage(country), country, "EUR"), ("currency", exactZero), Amount(positiveGrouped, 2, country),
            Amount(negativeGrouped, negativePrecision, negativeCountry), true, expected, separatorLoss);
    }

    [Theory]
    [InlineData(false, false, 2, "CHF", "CHF", true)]
    [InlineData(true, true, 2, "CHF", "CHF", true)]
    [InlineData(true, false, 2, "CHF", "CHF", true)]
    [InlineData(false, true, 2, "CHF", "CHF", true)]
    [InlineData(false, false, 3, "CHF", "CHF", false)]
    [InlineData(false, false, 2, "EUR", "CHF", false)]
    [InlineData(false, false, 2, "CHF", "EUR", false)]
    public Task NamedSwissFrancAccountingRequiresMatchingCentsAndExplicitZeroCurrency(bool positiveGrouped,
        bool negativeGrouped, int precision, string negativeSymbol, string zeroSymbol, bool qualified)
    {
        static string Symbol(string currency) =>
            $"""<number:currency-symbol number:language="de" number:country="CH">{currency}</number:currency-symbol>""";
        static string Amount(bool grouped, int decimalPlaces, string currency) =>
            $"""{Symbol(currency)}<number:text> </number:text><number:number number:decimal-places="{decimalPlaces}" number:grouping="{(grouped ? "true" : "false")}"/>""";
        static string Picture(bool grouped) => @"[$CHF-807]\ " + (grouped ? "#,##0.00" : "0.00");
        var expected = $"{Picture(positiveGrouped)};[RED]\\({Picture(negativeGrouped)}\\);[$CHF-807]\" –\"";
        var loss = positiveGrouped || negativeGrouped
            ? "Spreadsheet editors can use their configured grouping and decimal separators in this Swiss franc accounting picture."
            : "Spreadsheet editors can use their configured decimal separator in this Swiss franc accounting picture.";
        return AssertMappedZeroDash(("de", "CH", "CHF"), ("currency", Symbol(zeroSymbol) + "<number:text> –</number:text>"),
            Amount(positiveGrouped, 2, "CHF"), Amount(negativeGrouped, precision, negativeSymbol), true, qualified ? expected : null, loss);
    }

    [Theory]
    [InlineData(false, false, 2, "kr.", "DK", "kr.", "DK", true)]
    [InlineData(true, true, 2, "kr.", "DK", "kr.", "DK", true)]
    [InlineData(true, false, 2, "kr.", "DK", "kr.", "DK", false)]
    [InlineData(false, false, 3, "kr.", "DK", "kr.", "DK", false)]
    [InlineData(false, false, 2, "kr.", "NO", "kr.", "DK", false)]
    [InlineData(false, false, 2, "kr.", "DK", "kr", "NO", false)]
    [InlineData(false, false, 2, "kr", "DK", "kr.", "DK", false)]
    public Task NamedDanishKroneAccountingRequiresExplicitDkkInAllSections(bool positiveGrouped,
        bool negativeGrouped, int precision, string negativeSymbol, string negativeCountry,
        string zeroSymbol, string zeroCountry, bool qualified)
    {
        static string Symbol(string currency, string country)
        {
            var language = country == "DK" ? "da" : "nb";
            return $"""<number:currency-symbol number:language="{language}" number:country="{country}">{currency}</number:currency-symbol>""";
        }
        static string Amount(bool grouped, int decimalPlaces, string currency, string country) =>
            $"""{Symbol(currency, country)}<number:text> </number:text><number:number number:decimal-places="{decimalPlaces}" number:grouping="{(grouped ? "true" : "false")}"/>""";
        var amount = @"[$kr.-406]\ " + (positiveGrouped ? "#,##0.00" : "0.00");
        var expected = $"{amount};[RED]\\({amount}\\);[$kr.-406]\" –\"";
        var loss = positiveGrouped
            ? "Spreadsheet editors can use their configured grouping and decimal separators in this Danish krone accounting picture."
            : "Spreadsheet editors can use their configured decimal separator in this Danish krone accounting picture.";
        return AssertMappedZeroDash(("da", "DK", "DKK"), ("currency", Symbol(zeroSymbol, zeroCountry) + "<number:text> –</number:text>"),
            Amount(positiveGrouped, 2, "kr.", "DK"), Amount(negativeGrouped, precision, negativeSymbol, negativeCountry), true,
            qualified ? expected : null, loss);
    }

    [Fact]
    public Task DanishKroneTwoSectionPairRetainsItsNumericFallback() =>
        AssertNamedCurrencySignPair("da", "DK", "DKK", "2", true, true, "DK", "kr.",
            "da", "DK", "kr.", true, null, (" ", " ", null), false, null);

    [Theory]
    [InlineData(false, false, 2, "NO", "NO", true, true)]
    [InlineData(true, true, 2, "NO", "NO", true, true)]
    [InlineData(false, false, 2, "SE", "NO", true, false)]
    [InlineData(false, false, 2, "NO", "SE", true, false)]
    [InlineData(true, false, 2, "NO", "NO", true, false)]
    [InlineData(false, false, 3, "NO", "NO", true, false)]
    [InlineData(false, false, 2, "NO", "NO", false, false)]
    public Task NamedNorwegianKroneAccountingRequiresExplicitNokInLeadingMinusAndZeroSections(
        bool positiveGrouped, bool negativeGrouped, int precision, string negativeCountry, string zeroCountry,
        bool negativeMinus, bool qualified)
    {
        static string Symbol(string country)
        {
            var language = country == "NO" ? "nb" : "sv";
            return $"""<number:currency-symbol number:language="{language}" number:country="{country}">kr</number:currency-symbol>""";
        }
        static string Amount(bool grouped, int decimalPlaces, string country) =>
            $"""{Symbol(country)}<number:text> </number:text><number:number number:decimal-places="{decimalPlaces}" number:grouping="{(grouped ? "true" : "false")}"/>""";
        var amount = @"[$kr-414]\ " + (positiveGrouped ? "#,##0.00" : "0.00");
        var expected = $"{amount};[RED]\\-{amount};[$kr-414]\" –\"";
        var loss = positiveGrouped
            ? "Spreadsheet editors can use their configured grouping and decimal separators in this Norwegian krone accounting picture."
            : "Spreadsheet editors can use their configured decimal separator in this Norwegian krone accounting picture.";
        return AssertMappedZeroDash(("nb", "NO", "NOK"), "currency",
            ("currency", Symbol(zeroCountry) + "<number:text> –</number:text>", ""),
            Amount(positiveGrouped, 2, "NO"), Amount(negativeGrouped, precision, negativeCountry), true,
            qualified ? expected : null, loss, "", negativeMinus);
    }

    [Theory]
    [InlineData(true, true, 2, "ordinary", "number", "PLN", "[$-415]#,##0.00\" zł\";[RED][$-415]\\(#,##0.00\" zł\"\\);[$-415]#,##0.00\" zł\"")]
    [InlineData(true, true, 2, "ordinary", "dash", "PLN", "[$-415]#,##0.00\" zł\";[RED][$-415]\\(#,##0.00\" zł\"\\);[$-415]\"– zł\"")]
    [InlineData(false, false, 2, "ordinary", "number", "PLN", "[$-415]0.00\" zł\";[RED][$-415]\\(0.00\" zł\"\\);[$-415]0.00\" zł\"")]
    [InlineData(false, false, 2, "ordinary", "dash", "PLN", "[$-415]0.00\" zł\";[RED][$-415]\\(0.00\" zł\"\\);[$-415]\"– zł\"")]
    [InlineData(true, false, 2, "ordinary", "number", "PLN", null)]
    [InlineData(false, false, 1, "ordinary", "number", "PLN", null)]
    [InlineData(true, true, 2, "no-break", "number", "PLN", null)]
    [InlineData(false, false, 2, "ordinary", "dash", "USD", null)]
    [InlineData(false, false, 2, "ordinary", "dash", "wrong-locale", null)]
    [InlineData(false, false, 2, "ordinary", "grouped-zero", "PLN", null)]
    [InlineData(false, false, 2, "ordinary", "em-dash", "PLN", null)]
    public Task NamedPolishZlotyCentSectionsRequireMatchingMasksAndExplicitSuffixedCurrency(bool positiveGrouped,
        bool negativeGrouped, int negativePrecision, string spacing, string zero, string negativeSymbol, string? expected)
    {
        const string separatorLoss = "Excel uses its configured decimal and grouping separators in this regional sign picture.";
        const string zloty = """<number:currency-symbol number:language="pl" number:country="PL">zł</number:currency-symbol>""";
        var space = spacing == "no-break" ? "\u00a0" : " ";
        string Amount(bool grouped, int decimalPlaces, string symbol) =>
            $"""<number:number number:decimal-places="{decimalPlaces}" number:grouping="{(grouped ? "true" : "false")}"/><number:text>{space}</number:text>{symbol}""";
        var negative = negativeSymbol switch
        {
            "USD" => """<number:currency-symbol number:language="en" number:country="US">$</number:currency-symbol>""",
            "wrong-locale" => """<number:currency-symbol number:language="en" number:country="US">zł</number:currency-symbol>""",
            _ => zloty
        };
        var exactZero = zero switch
        {
            "number" => Amount(positiveGrouped, 2, zloty),
            "grouped-zero" => Amount(true, 2, zloty),
            "em-dash" => $"<number:text>—{space}</number:text>" + zloty,
            _ => $"<number:text>–{space}</number:text>" + zloty
        };
        return AssertMappedZeroDash(("pl", "PL", "PLN"), ("currency", exactZero), Amount(positiveGrouped, 2, zloty),
            Amount(negativeGrouped, negativePrecision, negative), true, expected, separatorLoss);
    }

    [Fact]
    public Task AustrianEuroCentPairWithoutExactZeroKeepsItsFallback() =>
        AssertNamedCurrencySignPair("de", "AT", "EUR", "2", true, true, "AT", "€",
            "de", "AT", "€", true, null, (" ", " ", null), true, null);

    [Theory]
    [InlineData(true, true, "", "", "–", "KR", """[$￦-412]#,##0;[RED]\([$￦-412]#,##0\);[$￦-412]\–""")]
    [InlineData(false, false, " ", " ", " –", "KR", "[$￦-412]\\ 0;[RED]\\([$￦-412]\\ 0\\);[$￦-412]\" –\"")]
    [InlineData(true, true, "\u00a0", "\u00a0", "\u00a0–", "KR", "[$￦-412]\\\u00a0#,##0;[RED]\\([$￦-412]\\\u00a0#,##0\\);[$￦-412]\"\u00a0–\"")]
    [InlineData(false, false, "", "", "", "KR", """[$￦-412]0;[RED]\([$￦-412]0\);[$￦-412]0""")]
    [InlineData(false, false, "", "", "–", "KR", """[$￦-412]0;[RED]\([$￦-412]0\);[$￦-412]\–""")]
    [InlineData(true, false, "", "", "–", "KR", null)]
    [InlineData(false, false, " ", "", " –", "KR", null)]
    [InlineData(false, false, " ", " ", "–", "KR", null)]
    [InlineData(true, true, "", "", "–", "US", null)]
    public Task NamedKoreanWonSignBranchesRequireMatchingAmountsAndExactZero(bool positiveGrouped,
        bool negativeGrouped, string positiveSpace, string negativeSpace, string zeroText, string negativeCountry, string? expected)
    {
        const string won = """<number:currency-symbol number:language="ko" number:country="KR">￦</number:currency-symbol>""";
        const string dollar = """<number:currency-symbol number:language="en" number:country="US">$</number:currency-symbol>""";
        static string Amount(bool grouped, string space, string symbol)
        {
            var separator = space.Length == 0 ? "" : $"<number:text>{space}</number:text>";
            return $"""{symbol}{separator}<number:number number:decimal-places="0" number:grouping="{(grouped ? "true" : "false")}"/>""";
        }
        var zero = zeroText.Length == 0 ? Amount(false, "", won) : $"{won}<number:text>{zeroText}</number:text>";
        return AssertMappedZeroDash(("ko", "KR", "KRW"), ("currency", zero), Amount(positiveGrouped, positiveSpace, won),
            Amount(negativeGrouped, negativeSpace, negativeCountry == "KR" ? won : dollar), true, expected);
    }

    [Theory]
    [InlineData("₩", "₩", "₩", """[$₩-412]#,##0;[RED]\([$₩-412]#,##0\);[$₩-412]\–""")]
    [InlineData("₩", "￦", "₩", null)]
    [InlineData("₩", "₩", "￦", null)]
    public Task KoreanWonSignSectionsPreserveTheSameAuthoredGlyph(string positive, string negative, string zero, string? expected)
    {
        static string Symbol(string glyph) => $"""<number:currency-symbol number:language="ko" number:country="KR">{glyph}</number:currency-symbol>""";
        const string number = """<number:number number:decimal-places="0" number:grouping="true"/>""";
        return AssertMappedZeroDash(("ko", "KR", "KRW"), ("currency", Symbol(zero) + "<number:text>–</number:text>"),
            Symbol(positive) + number, Symbol(negative) + number, true, expected);
    }

    [Theory]
    [InlineData("Narrow", "currency", true)]
    [InlineData("Wide", "currency", false)]
    [InlineData("Standalone", "currency", false)]
    [InlineData(null, "currency", false)]
    [InlineData("Narrow", "float", false)]
    public async Task LegacyKoreanWonCurrencyIdentifierRequiresEveryEffectiveFormat(string? secondColumn, string type, bool expected)
    {
        static string Sections(string style, string glyph)
        {
            var symbol = $"""<number:currency-symbol number:language="ko" number:country="KR">{glyph}</number:currency-symbol>""";
            const string number = """<number:number number:decimal-places="0"/>""";
            return $"""
                <number:currency-style style:name="{style}P" style:volatile="true" number:language="ko" number:country="KR">
                  {symbol}{number}
                </number:currency-style>
                <number:currency-style style:name="{style}N" style:volatile="true" number:language="ko" number:country="KR">
                  <style:text-properties fo:color="#ff0000"/><number:text>(</number:text>{symbol}{number}<number:text>)</number:text>
                </number:currency-style>
                <number:currency-style style:name="{style}Z" number:language="ko" number:country="KR">
                  {symbol}<number:text>–</number:text>
                  <style:map style:condition="value()&gt;0" style:apply-style-name="{style}P"/>
                  <style:map style:condition="value()&lt;0" style:apply-style-name="{style}N"/>
                </number:currency-style>
                <style:style style:name="{style}" style:family="table-cell" style:data-style-name="{style}Z"/>
                """;
        }
        const string standalone = """
            <number:currency-style style:name="StandaloneAmount" number:language="ko" number:country="KR">
              <number:currency-symbol number:language="ko" number:country="KR">₩</number:currency-symbol>
              <number:number number:decimal-places="0"/>
            </number:currency-style>
            <style:style style:name="Standalone" style:family="table-cell" style:data-style-name="StandaloneAmount"/>
            """;
        var named = "<office:styles>" + Sections("Narrow", "₩") + Sections("Wide", "￦") + standalone + "</office:styles>";
        var style = secondColumn is null ? "" : $"""table:default-cell-style-name="{secondColumn}" """;
        var sheet = $"""
            <table:table table:name="Amounts">
              <table:table-column table:default-cell-style-name="Narrow"/><table:table-column {style}/>
              <table:table-row>
                <table:table-cell table:number-columns-repeated="2" office:value-type="{type}" office:currency="₩" office:value="0.125"/>
                <table:table-cell table:style-name="Narrow" office:value-type="currency" office:currency="₩" office:value="-0.125"
                    table:formula="of:=-[.A1]"/>
              </table:table-row>
            </table:table>
            """;
        using var source = SpreadsheetStyleTests.Package(named, "", sheet);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!expected)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(type == "currency"
                ? "A currency cell requires a three-letter uppercase ISO currency code."
                : "A cell scalar attribute disagrees with its declared value type.", error.Diagnostic.Message);
            return;
        }
        await SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "0.125", "0.125", "-0.125" }, cells.Select(c => (string?)c.Element(Main + "v")));
        Assert.Equal("-A1", (string?)cells[2].Element(Main + "f"));
        Assert.All(cells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            Assert.Equal("KRW", (string?)cell.Descendants(SourceData + "scalar").Single().Attribute(Office + "currency"));
            Assert.Equal("""[$₩-412]0;[RED]\([$₩-412]0\);[$₩-412]\–""", Code(zip, cell));
        });
    }

    [Theory]
    [InlineData("number", "BD", 2, false, """[$-5000845]#,##0.00;[RED][$-5000845]\(#,##0.00\);\–""")]
    [InlineData("percentage", "BD", 2, false, """[$-5000845]#,##0.00%;[RED][$-5000845]\(#,##0.00%\);\–""")]
    [InlineData("number", "BD", 2, true, """[$-5000845]#,##0.00;[RED][$-5000845]\(#,##0.00\);[$-5000845]0.00""")]
    [InlineData("percentage", "BD", 2, true, """[$-5000845]#,##0.00%;[RED][$-5000845]\(#,##0.00%\);[$-5000845]0.00%""")]
    [InlineData("number", "IN", 2, false, null)]
    [InlineData("number", "BD", 3, false, null)]
    public Task BengaliGroupedSignSectionsRequireMatchingAmountsAndIndependentZero(string family, string country,
        int negativeDecimals, bool numericZero, string? expected)
    {
        var transliteration = $"""
             number:transliteration-format="১" number:transliteration-language="bn"
             number:transliteration-country="{country}" number:transliteration-style="short"
            """;
        const string ungrouped = """<number:number number:decimal-places="2"/>""";
        const string grouped = """<number:number number:decimal-places="2" number:grouping="true"/>""";
        var suffix = family == "percentage" ? "<number:text>%</number:text>" : "";
        var negative = $"""<number:number number:decimal-places="{negativeDecimals}" number:grouping="true"/>""";
        var zero = numericZero ? (family, ungrouped + suffix, transliteration) : ("number", "<number:text>–</number:text>", "");
        return AssertMappedZeroDash(("bn", country, null), family, zero, grouped + suffix, negative + suffix,
            true, expected, null, transliteration);
    }

    [Theory]
    [InlineData("number", 3, 0, """[$-5000845]#,##0.000;[RED][$-5000845]\(#,##0.000\);\–""")]
    [InlineData("percentage", 3, 0, """[$-5000845]#,##0.000%;[RED][$-5000845]\(#,##0.000%\);\–""")]
    [InlineData("number", 3, 3, """[$-5000845]#,##0.000;[RED][$-5000845]\(#,##0.000\);[$-5000845]0.000""")]
    [InlineData("percentage", 3, 3, """[$-5000845]#,##0.000%;[RED][$-5000845]\(#,##0.000%\);[$-5000845]0.000%""")]
    [InlineData("number", 3, 2, null)]
    [InlineData("number", 4, 0, null)]
    public Task BengaliGroupedThreeDecimalSignsKeepMatchingZeroWidth(string family, int decimals, int zeroDecimals, string? expected)
    {
        const string transliteration = """
             number:transliteration-format="১" number:transliteration-language="bn"
             number:transliteration-country="BD" number:transliteration-style="short"
            """;
        var suffix = family == "percentage" ? "<number:text>%</number:text>" : "";
        var grouped = $"""<number:number number:decimal-places="{decimals}" number:grouping="true"/>{suffix}""";
        var numericZero = $"""<number:number number:decimal-places="{zeroDecimals}"/>{suffix}""";
        var zero = zeroDecimals == 0 ? ("number", "<number:text>–</number:text>", "") : (family, numericZero, transliteration);
        return AssertMappedZeroDash(("bn", "BD", null), family, zero, grouped, grouped, true, expected, null, transliteration);
    }

    [Theory]
    [InlineData(" ", " ", false, false, "VND", """0\ [$₫-42A];[RED]\(0\ [$₫-42A]\);0\ [$₫-42A]""")]
    [InlineData(" ", " ", false, true, "VND", """0\ [$₫-42A];[RED]\(0\ [$₫-42A]\);"– "[$₫-42A]""")]
    [InlineData("", "", false, false, "VND", """0[$₫-42A];[RED]\(0[$₫-42A]\);0[$₫-42A]""")]
    [InlineData("\u00a0", "\u00a0", false, false, "VND", "0\\\u00a0[$₫-42A];[RED]\\(0\\\u00a0[$₫-42A]\\);0\\\u00a0[$₫-42A]")]
    [InlineData(" ", " ", true, false, "VND", """#,##0\ [$₫-42A];[RED]\(#,##0\ [$₫-42A]\);#,##0\ [$₫-42A]""")]
    [InlineData(" ", " ", true, true, "VND", null)]
    [InlineData(" ", "", false, false, "VND", null)]
    [InlineData(" ", " ", false, false, "USD", null)]
    public Task WholeDongSectionsKeepSuffixSpacingAndExactZero(string positiveSpace, string negativeSpace,
        bool grouped, bool zeroDash, string unit, string? expected)
    {
        const string dong = """<number:currency-symbol number:language="vi" number:country="VN">₫</number:currency-symbol>""";
        const string dollar = """<number:currency-symbol number:language="en" number:country="US">$</number:currency-symbol>""";
        var symbol = unit == "VND" ? dong : dollar;
        var number = $"""<number:number number:decimal-places="0" number:grouping="{(grouped ? "true" : "false")}"/>""";
        string Amount(string space) => number + (space.Length == 0 ? "" : $"<number:text>{space}</number:text>") + symbol;
        var zero = zeroDash ? "<number:text>– </number:text>" + symbol : Amount(positiveSpace);
        var displayLoss = grouped ? "Spreadsheet editors can use their configured grouping separator in this Vietnamese đồng accounting picture." : null;
        return AssertMappedZeroDash(("vi", "VN", unit), "currency", ("currency", zero, ""),
            Amount(positiveSpace), Amount(negativeSpace), true, expected, displayLoss, "");
    }

    [Theory]
    [InlineData(true, true, false, false, "–", true, """[$-5000845]\৳#,##0.00;[RED][$-5000845]"(৳"#,##0.00\);\–""")]
    [InlineData(true, true, true, true, "–", true, """[$-5000845]#,##0.00" ৳";[RED][$-5000845]\(#,##0.00" ৳)";\–""")]
    [InlineData(false, false, false, false, "–", true, """[$-5000845]\৳0.00;[RED][$-5000845]"(৳"0.00\);\–""")]
    [InlineData(true, true, false, false, "", true, """[$-5000845]\৳#,##0.00;[RED][$-5000845]"(৳"#,##0.00\);[$-5000845]\৳#,##0.00""")]
    [InlineData(true, false, false, false, "–", true, null)]
    [InlineData(true, true, false, true, "–", true, null)]
    [InlineData(true, true, false, false, "–", false, null)]
    [InlineData(false, false, false, false, "", true, null)]
    public Task BengaliTakaSectionsKeepMatchingPicturesAndIndependentZero(bool positiveGrouped, bool negativeGrouped,
        bool positiveSuffix, bool negativeSuffix, string zeroText, bool red, string? expected)
    {
        const string transliteration = """
             number:transliteration-format="১" number:transliteration-language="bn"
             number:transliteration-country="BD" number:transliteration-style="short"
            """;
        const string symbol = """<number:currency-symbol number:language="bn" number:country="BD">৳</number:currency-symbol>""";
        static string Amount(bool grouped, bool suffix)
        {
            var number = $"""<number:number number:decimal-places="2" number:grouping="{(grouped ? "true" : "false")}"/>""";
            return suffix ? number + "<number:text> </number:text>" + symbol : symbol + number;
        }
        var numericZero = zeroText.Length == 0;
        var zero = numericZero ? ("currency", Amount(positiveGrouped, positiveSuffix), transliteration)
            : ("number", $"<number:text>{zeroText}</number:text>", "");
        return AssertMappedZeroDash(("bn", "BD", numericZero ? "BDT" : null), "currency", zero,
            Amount(positiveGrouped, positiveSuffix), Amount(negativeGrouped, negativeSuffix), red, expected, null, transliteration);
    }

    [Theory]
    [InlineData("hi", "prefix", false, """[$-4000439]\₹0.00;[RED][$-4000439]"(₹"0.00\);\–""")]
    [InlineData("bn", "prefix", false, """[$-5000445]\₹0.00;[RED][$-5000445]"(₹"0.00\);\–""")]
    [InlineData("hi", "suffix", false, """[$-4000439]0.00" ₹";[RED][$-4000439]\(0.00" ₹)";\–""")]
    [InlineData("bn", "suffix", false, """[$-5000445]0.00" ₹";[RED][$-5000445]\(0.00" ₹)";\–""")]
    [InlineData("hi", "prefix", true, """[$-4000439]\₹0.00;[RED][$-4000439]"(₹"0.00\);[$-4000439]\₹0.00""")]
    [InlineData("bn", "prefix", true, """[$-5000445]\₹0.00;[RED][$-5000445]"(₹"0.00\);[$-5000445]\₹0.00""")]
    [InlineData("hi", "mixed", false, null)]
    [InlineData("bn", "grouped", false, null)]
    [InlineData("bn", "suffix", true, null)]
    [InlineData("mr", "prefix", false, null)]
    public Task IndicRupeeSectionsRequireMatchingUngroupedAmountsAndExactZero(string language, string placement,
        bool numericZero, string? expected)
    {
        var digit = language == "bn" ? "১" : "१";
        var transliteration = $"""
             number:transliteration-format="{digit}" number:transliteration-language="{language}"
             number:transliteration-country="IN" number:transliteration-style="short"
            """;
        var symbol = $"""<number:currency-symbol number:language="{language}" number:country="IN">₹</number:currency-symbol>""";
        var number = $"""<number:number number:decimal-places="2" number:grouping="{(placement == "grouped" ? "true" : "false")}"/>""";
        const string space = "<number:text> </number:text>";
        var positive = placement == "suffix" ? number + space + symbol : symbol + number;
        var negative = placement == "mixed" ? space + positive : positive;
        var zero = numericZero ? ("currency", positive, transliteration) : ("number", "<number:text>–</number:text>", "");
        return AssertMappedZeroDash((language, "IN", numericZero ? "INR" : null), "currency", zero,
            positive, negative, true, expected, null, transliteration);
    }

    [Theory]
    [InlineData("hi", "prefix", false, """[$-4000439]\₹0;[RED][$-4000439]"(₹"0\);\–""")]
    [InlineData("bn", "prefix", false, """[$-5000445]\₹0;[RED][$-5000445]"(₹"0\);\–""")]
    [InlineData("hi", "suffix", false, """[$-4000439]0" ₹";[RED][$-4000439]\(0" ₹)";\–""")]
    [InlineData("bn", "suffix", false, """[$-5000445]0" ₹";[RED][$-5000445]\(0" ₹)";\–""")]
    [InlineData("hi", "prefix", true, """[$-4000439]\₹0;[RED][$-4000439]"(₹"0\);[$-4000439]\₹0""")]
    [InlineData("bn", "prefix", true, """[$-5000445]\₹0;[RED][$-5000445]"(₹"0\);[$-5000445]\₹0""")]
    [InlineData("hi", "grouped", false, null)]
    [InlineData("bn", "mixed-precision", false, null)]
    [InlineData("bn", "suffix", true, null)]
    [InlineData("hi", "wrong-zero", false, null)]
    public Task IndicWholeRupeeSectionsRequireMatchingUngroupedAmountsAndExactZero(string language, string placement,
        bool numericZero, string? expected)
    {
        var digit = language == "bn" ? "১" : "१";
        var transliteration = $"""
             number:transliteration-format="{digit}" number:transliteration-language="{language}"
             number:transliteration-country="IN" number:transliteration-style="short"
            """;
        var symbol = $"""<number:currency-symbol number:language="{language}" number:country="IN">₹</number:currency-symbol>""";
        var number = $"""<number:number number:decimal-places="0" number:grouping="{(placement == "grouped" ? "true" : "false")}"/>""";
        const string cents = """<number:number number:decimal-places="2"/>""";
        const string space = "<number:text> </number:text>";
        var positive = placement == "suffix" ? number + space + symbol : symbol + number;
        var negative = placement == "mixed-precision" ? symbol + cents : positive;
        var dash = placement == "wrong-zero" ? "-" : "–";
        var zero = numericZero ? ("currency", positive, transliteration) : ("number", $"<number:text>{dash}</number:text>", "");
        return AssertMappedZeroDash((language, "IN", numericZero ? "INR" : null), "currency", zero,
            positive, negative, true, expected, null, transliteration);
    }

    [Theory]
    [InlineData("US", 2, true, true, true, @"[$-409]\+0.00%;[RED]\-0.00%;0.00%")]
    [InlineData("US", 2, true, false, true, @"[$-409]\+0.00%;[RED]\-0.00%;\–")]
    [InlineData("US", 2, false, false, true, @"[$-409]\+0.00%;[RED]\(0.00%\);\–")]
    [InlineData("GB", 2, true, false, true, @"[$-809]\+0.00%;[RED]\-0.00%;\–")]
    [InlineData("US", 1, true, false, true, null)]
    [InlineData("US", 2, true, false, false, null)]
    [InlineData("US", 2, false, true, true, null)]
    [InlineData("GB", 2, true, true, true, null)]
    [InlineData("GB", 2, false, false, true, null)]
    public Task NamedEnglishSignedPercentagesRequireMatchingScaleAndExactZero(string country, int negativePrecision,
        bool negativeMinus, bool numericZero, bool positivePercentage, string? expected)
    {
        static string Amount(int places) =>
            $"""<number:number number:decimal-places="{places}" number:min-decimal-places="{places}" number:min-integer-digits="1"/>""";

        const string percent = "<number:text>%</number:text>";
        var zero = numericZero ? ("percentage", Amount(2) + percent, "") : ("number", "<number:text>–</number:text>", "");
        return AssertMappedZeroDash(("en", country, null), "percentage", zero,
            "<number:text>+</number:text>" + Amount(2) + (positivePercentage ? percent : ""),
            Amount(negativePrecision) + percent, true, expected, null, "", negativeMinus,
            positivePercentage ? "percentage" : "number");
    }

    private static async Task AssertMappedZeroDash((string Language, string Country, string? Unit) locale,
        (string Family, string Fields) zero, string positiveAmount, string negativeAmount, bool red, string? expected, string? displayLoss = null)
    {
        var family = locale.Unit is null ? "percentage" : "currency";
        await AssertMappedZeroDash(locale, family, (zero.Family, zero.Fields, ""), positiveAmount, negativeAmount,
            red, expected, displayLoss, "");
    }

    private static async Task<(string? Strict, string[] Lossy)> AssertMappedZeroDash((string Language, string Country, string? Unit) locale, string family,
        (string Family, string Fields, string Attributes) zero, string positiveAmount, string negativeAmount, bool red,
        string? expected, string? displayLoss, string branchAttributes, bool negativeMinus = false, string? positiveFamily = null)
    {
        positiveFamily ??= family;
        var paint = red ? """<style:text-properties fo:color="#ff0000"/>""" : "";
        var negativePrefix = negativeMinus ? "-" : "(";
        var negativeSuffix = negativeMinus ? "" : "<number:text>)</number:text>";
        var named = $"""
            <office:styles>
              <number:{positiveFamily}-style style:name="Positive" style:volatile="true" number:language="{locale.Language}" number:country="{locale.Country}"{branchAttributes}>
                {positiveAmount}
              </number:{positiveFamily}-style>
              <number:{family}-style style:name="Negative" style:volatile="true" number:language="{locale.Language}" number:country="{locale.Country}"{branchAttributes}>
                {paint}<number:text>{negativePrefix}</number:text>
                {negativeAmount}
                {negativeSuffix}
              </number:{family}-style>
              <number:{zero.Family}-style style:name="Zero" number:language="{locale.Language}" number:country="{locale.Country}"{zero.Attributes}>
                {zero.Fields}
                <style:map style:condition="value()&gt;0" style:apply-style-name="Positive"/>
                <style:map style:condition="value()&lt;0" style:apply-style-name="Negative"/>
              </number:{zero.Family}-style>
            </office:styles>
            """;
        const string automatic = """
            <office:automatic-styles>
              <style:style style:name="Money" style:family="table-cell" style:data-style-name="Zero"/>
            </office:automatic-styles>
            """;
        var typed = locale.Unit is { } unit ? $"""office:value-type="currency" office:currency="{unit}" """
            : """office:value-type="float" """;
        using var source = SpreadsheetStyleTests.Package(named, automatic, Table($"""
            <table:table-cell table:style-name="Money" {typed} office:value="0.125"/>
            <table:table-cell table:style-name="Money" {typed} office:value="-0.125" table:formula="of:=-[.A1]"/>
            <table:table-cell table:style-name="Money" {typed} office:value="0" table:formula="of:=[.A1]+[.B1]"/>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        string? strict = null;
        if (expected is null || displayLoss is not null)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
                source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            if (expected is not null) { Assert.Equal(displayLoss, Assert.Single(sink.Diagnostics).Message); }
            else { Assert.NotEmpty(sink.Diagnostics); }
            strict = sink.Diagnostics[0].Message;
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output, new(expected is not null && displayLoss is null ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy),
            budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "0.125", "-0.125", "0" }, cells.Select(c => (string?)c.Element(Main + "v")));
        Assert.Equal("A1+B1", (string?)cells[2].Element(Main + "f"));
        var styles = Read(zip, "xl/styles.xml");
        Assert.All(cells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            if (locale.Unit is not null)
            { Assert.Equal(locale.Unit, (string?)cell.Descendants(SourceData + "scalar").Single().Attribute(Office + "currency")); }
            var code = Code(styles, cell);
            if (expected is not null) { Assert.Equal(expected, code); }
            else { Assert.DoesNotContain(';', code); }
        });
        if (expected is null)
        {
            Assert.NotEmpty(sink.Diagnostics);
            Assert.DoesNotContain(sink.Diagnostics, diagnostic => diagnostic.Message == displayLoss);
        }
        else if (displayLoss is null) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Equal(displayLoss, Assert.Single(sink.Diagnostics).Message); }
        return (strict, sink.Diagnostics.Select(diagnostic => diagnostic.Message).ToArray());
    }

    [Fact]
    public Task BritishGroupedPercentageSignSectionsKeepGroupingAndScale() =>
        AssertEditableSignSections("percentage", "", "<number:number number:decimal-places=\"3\" number:grouping=\"true\"/>",
            "<number:text>%</number:text>", "<number:text>%)</number:text>", "en", "GB", true, "[$-809]#,##0.000%;[RED]\\(#,##0.000%\\)");

    [Theory]
    [InlineData(MixedFractionSignField, true, "[$-409]# ??/??;[RED]\\(# ??/??\\)")]
    [InlineData(MixedFractionSignField, false, "[$-409]# ??/??;\\(# ??/??\\)")]
    [InlineData(ImproperFractionSignField, true, "[$-409]??/??;[RED]\\(??/??\\)")]
    [InlineData(FixedFractionSignField, true, "[$-409]# ?/16;[RED]\\(# ?/16\\)")]
    [InlineData(GroupedFractionSignField, true, "[$-409]#,##0 ??/??;[RED]\\(#,##0 ??/??\\)")]
    [InlineData(GroupedFractionSignField, false, "[$-409]#,##0 ??/??;\\(#,##0 ??/??\\)")]
    [InlineData(ThreeDigitMixedFractionSignField, true, "[$-409]# ???/???;[RED]\\(# ???/???\\)")]
    [InlineData(ThreeDigitGroupedFractionSignField, false, "[$-409]#,##0 ???/???;\\(#,##0 ???/???\\)")]
    public Task NonnegativeMapKeepsEditableFractionSignSections(string field, bool red, string expected) =>
        AssertEditableSignSections("number", "", field, "", ClosingSignText, "en", "US", red, expected);

    [Theory]
    [InlineData("en", "US", false, 1, 8, "[$-409]# ?/8;[RED]\\(# ?/8\\)")]
    [InlineData("en", "GB", false, 2, 32, "[$-809]# ??/32;[RED]\\(# ??/32\\)")]
    [InlineData("fr", "FR", false, 1, 8, "[$-40C]# ?/8;[RED]\\(# ?/8\\)")]
    [InlineData("de", "DE", false, 1, 16, "[$-407]# ?/16;[RED]\\(# ?/16\\)")]
    [InlineData("it", "IT", false, 1, 16, "[$-410]# ?/16;[RED]\\(# ?/16\\)")]
    [InlineData("es", "ES", false, 1, 16, "[$-C0A]# ?/16;[RED]\\(# ?/16\\)")]
    [InlineData("nl", "NL", false, 1, 16, "[$-413]# ?/16;[RED]\\(# ?/16\\)")]
    [InlineData("en", "US", true, 1, 8, "[$-409]#,##0 ?/8;[RED]\\(#,##0 ?/8\\)")]
    [InlineData("en", "GB", true, 3, 100, "[$-809]#,##0 ???/100;[RED]\\(#,##0 ???/100\\)")]
    public Task LocalizedFixedDenominatorsKeepEditableSignSections(string language, string country, bool grouping,
        int numeratorWidth, int denominator, string expected) =>
        AssertEditableSignSections("number", "", FixedSignField(grouping, numeratorWidth, denominator), "", ClosingSignText,
            language, country, true, expected);

    [Fact]
    public Task FrenchGroupedFixedFractionRetainsItsDiagnostic()
    {
        var field = FixedSignField(true, 1, 8);
        return AssertSignFallback(("fr", "FR", field), ("fr", "FR", field), "[$-40C]\"(\"#,##0 ?/8\")\"");
    }

    private static string FixedSignField(bool grouping, int numeratorWidth, int denominator) => $"""
        <number:fraction number:min-integer-digits="{(grouping ? 1 : 0)}" number:grouping="{(grouping ? "true" : "false")}"
            number:min-numerator-digits="{numeratorWidth}" number:denominator-value="{denominator}"/>
        """;

    [Theory]
    [InlineData("en", "US", MixedFractionSignField, "2", "[$-409]# 00/??;[RED]\\(# 00/??\\)")]
    [InlineData("en", "GB", ThreeDigitMixedFractionSignField, "3", "[$-809]# 000/???;[RED]\\(# 000/???\\)")]
    [InlineData("fr", "FR", MixedFractionSignField, "2", "[$-40C]# 00/??;[RED]\\(# 00/??\\)")]
    [InlineData("en", "US", ThreeDigitImproperFractionSignField, "3", "[$-409]000/???;[RED]\\(000/???\\)")]
    [InlineData("en", "US", GroupedFractionSignField, "2", "[$-409]#,##0 00/??;[RED]\\(#,##0 00/??\\)")]
    [InlineData("en", "GB", ImproperFractionSignField, "2", "[$-809]00/??;[RED]\\(00/??\\)")]
    [InlineData("fr", "FR", ThreeDigitImproperFractionSignField, "3", "[$-40C]000/???;[RED]\\(000/???\\)")]
    [InlineData("en", "US", ThreeDigitGroupedFractionSignField, "3", "[$-409]#,##0 000/???;[RED]\\(#,##0 000/???\\)")]
    [InlineData("en", "GB", GroupedFractionSignField, "2", "[$-809]#,##0 00/??;[RED]\\(#,##0 00/??\\)")]
    public Task FullyZeroFilledFractionsKeepEditableSignSections(string language, string country, string field, string zeros, string expected) =>
        AssertEditableSignSections("number", "", WithZeroNumerator(field, zeros), "", ClosingSignText, language, country, true, expected);

    [Theory]
    [InlineData("en", "GB", GroupedFractionSignField, "[$-809]#,##0 00/??\" ft\";[RED]\\(#,##0 00/??\" ft)\"")]
    [InlineData("fr", "FR", MixedFractionSignField, "[$-40C]# 00/??\" ft\";[RED]\\(# 00/??\" ft)\"")]
    public Task FullyZeroFilledFractionsKeepQualifiedFeetSuffix(string language, string country, string field, string expected) =>
        AssertEditableSignSections("number", "", WithZeroNumerator(field, "2"), FeetSignText, "<number:text> ft)</number:text>",
            language, country, true, expected);

    [Fact]
    public Task FrenchGroupedZeroFilledFractionsKeepTheirSignSectionDiagnostic()
    {
        var field = WithZeroNumerator(GroupedFractionSignField, "2");
        return AssertSignFallback(("fr", "FR", field), ("fr", "FR", field), "[$-40C]\"(\"#,##0 00/??\")\"");
    }

    [Theory]
    [InlineData(2, 2, "#ff0000", true)]
    [InlineData(3, 3, "#ff0000", true)]
    [InlineData(2, 3, "#ff0000", false)]
    [InlineData(2, 2, "#0000ff", false)]
    public async Task NamedFrenchGroupedZeroFilledFractionsRequireMatchingRedSections(
        int negativeWidth, int nonnegativeWidth, string rgb, bool qualified)
    {
        const string message = "Excel uses its configured grouping separator in this grouped fraction picture.";
        var styles = AsymmetricFractionStyles(GroupedZeroFractionField(negativeWidth), GroupedZeroFractionField(nonnegativeWidth),
            rgb, "fr", "FR").Replace("office:automatic-styles", "office:styles", StringComparison.Ordinal);
        using var source = SpreadsheetStyleTests.Package(styles, "", Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-1234567.75"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="1234567.75" table:formula="of:=-[.A1]"/>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(qualified, Assert.Single(strict.Diagnostics).Message == message);

        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        if (qualified)
        {
            Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        }
        else
        {
            Assert.Contains(lossy.Diagnostics, diagnostic => diagnostic.Message == SpreadsheetNumberFormatsWarning);
            Assert.DoesNotContain(lossy.Diagnostics, diagnostic => diagnostic.Message == message);
        }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "-1234567.75", "0", "1234567.75" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
        Assert.Equal("-A1", (string?)cells[2].Element(Main + "f"));
        var mask = negativeWidth == 2 ? "#,##0 00/??" : "#,##0 000/???";
        var code = qualified ? $@"[$-40C]{mask};[RED]\({mask}\)" : $"[$-40C]\"(\"{mask}\")\"";
        Assert.All(cells, cell => Assert.Equal(code, Code(zip, cell)));

        static string GroupedZeroFractionField(int width) => width == 2
            ? WithZeroNumerator(GroupedFractionSignField, "2")
            : WithZeroNumerator(ThreeDigitGroupedFractionSignField, "3");
    }

    [Theory]
    [InlineData(2, 2, true, "#ff0000", " ft", " ft", true)]
    [InlineData(3, 3, true, "#ff0000", " ft", " ft", true)]
    [InlineData(2, 2, true, "#ff0000", " m", " m", true)]
    [InlineData(3, 3, true, "#ff0000", " m", " m", true)]
    [InlineData(2, 2, false, "#ff0000", " ft", " ft", false)]
    [InlineData(3, 3, false, "#ff0000", " m", " m", false)]
    [InlineData(2, 3, true, "#ff0000", " m", " m", false)]
    [InlineData(2, 2, true, "#ff0000", " m", " ft", false)]
    [InlineData(3, 3, true, "#ff0000", " ft", "", false)]
    [InlineData(2, 2, true, "#0000ff", " m", " m", false)]
    [InlineData(3, 3, true, "#ff0000", " cm", " cm", false)]
    public Task NamedFrenchGroupedZeroFilledFractionsRequireMatchingQualifiedSuffixes(
        int negativeWidth, int nonnegativeWidth, bool named, string rgb, string negativeUnit, string nonnegativeUnit, bool qualified)
    {
        const string displayLoss = "Excel uses its configured grouping separator in this grouped fraction picture.";
        var mask = negativeWidth == 2 ? "#,##0 00/??" : "#,##0 000/???";
        return AssertGroupedFractionSignPair(named, rgb, Field(negativeWidth, negativeUnit), Field(nonnegativeWidth, nonnegativeUnit),
            ("fr", "FR", "40C"), (mask, displayLoss, negativeUnit), qualified);

        static string Field(int width, string unit)
        {
            var field = width == 2 ? WithZeroNumerator(GroupedFractionSignField, "2")
                : WithZeroNumerator(ThreeDigitGroupedFractionSignField, "3");
            return unit.Length == 0 ? field : field + $"<number:text>{unit}</number:text>";
        }
    }

    [Theory]
    [InlineData(3, true, "#ff0000", " ft", " ft", true)]
    [InlineData(3, true, "#ff0000", " m", " m", true)]
    [InlineData(3, false, "#ff0000", " ft", " ft", false)]
    [InlineData(3, true, "#ff0000", " m", " ft", false)]
    [InlineData(2, true, "#ff0000", " m", " m", false)]
    [InlineData(3, true, "#0000ff", " ft", " ft", false)]
    [InlineData(3, true, "#ff0000", " cm", " cm", false)]
    [InlineData(3, true, "#ff0000", " ft", "", false)]
    public Task NamedBritishGroupedThreeDigitZeroFilledFractionsRequireMatchingQualifiedSuffixes(
        int width, bool named, string rgb, string negativeUnit, string nonnegativeUnit, bool qualified)
    {
        const string displayLoss = "Excel uses its configured grouping separator in this grouped fraction picture.";
        var (field, mask) = width == 3
            ? (WithZeroNumerator(ThreeDigitGroupedFractionSignField, "3"), "#,##0 000/???")
            : (WithZeroNumerator(GroupedFractionSignField, "2"), "#,##0 00/??");
        return AssertGroupedFractionSignPair(named, rgb, Field(negativeUnit), Field(nonnegativeUnit), ("en", "GB", "809"),
            (mask, displayLoss, negativeUnit), qualified);

        string Field(string unit) => unit.Length == 0 ? field : field + $"<number:text>{unit}</number:text>";
    }

    [Theory]
    [InlineData(2, 2, true, "#ff0000", "", "", true)]
    [InlineData(3, 3, true, "#ff0000", "", "", true)]
    [InlineData(2, 2, true, "#ff0000", " m", " m", true)]
    [InlineData(3, 3, true, "#ff0000", " m", " m", true)]
    [InlineData(3, 3, false, "#ff0000", " m", " m", false)]
    [InlineData(2, 3, true, "#ff0000", " m", " m", false)]
    [InlineData(2, 2, true, "#ff0000", " m", "", false)]
    [InlineData(3, 3, true, "#ff0000", " ft", " ft", true)]
    [InlineData(3, 3, true, "#0000ff", " m", " m", false)]
    [InlineData(2, 2, true, "#ff0000", " ft", " ft", true)]
    [InlineData(3, 3, false, "#ff0000", " ft", " ft", false)]
    [InlineData(2, 3, true, "#ff0000", " ft", " ft", false)]
    [InlineData(2, 2, true, "#ff0000", " ft", "", false)]
    [InlineData(3, 3, true, "#ff0000", " ft", " m", false)]
    [InlineData(3, 3, true, "#0000ff", " ft", " ft", false)]
    public Task NamedGermanGroupedZeroFilledFractionsRequireMatchingRedSectionsAndUnits(
        int negativeWidth, int nonnegativeWidth, bool named, string rgb, string negativeUnit, string nonnegativeUnit, bool qualified)
    {
        const string displayLoss = "Excel uses its configured grouping separator in this grouped fraction picture.";
        var mask = negativeWidth == 2 ? "#,##0 00/??" : "#,##0 000/???";
        return AssertGroupedFractionSignPair(named, rgb, Field(negativeWidth, negativeUnit), Field(nonnegativeWidth, nonnegativeUnit),
            ("de", "DE", "407"), (mask, displayLoss, negativeUnit), qualified);

        static string Field(int width, string unit)
        {
            var field = width == 2 ? WithZeroNumerator(GroupedFractionSignField, "2")
                : WithZeroNumerator(ThreeDigitGroupedFractionSignField, "3");
            return unit.Length == 0 ? field : field + $"<number:text>{unit}</number:text>";
        }
    }

    [Fact]
    public Task PartiallyZeroFilledFractionSignSectionsStillRequireLossPermission()
    {
        var field = WithZeroNumerator(MixedFractionSignField, "1");
        return AssertSignFallback(("en", "US", field), ("en", "US", field), "[$-409]\"(\"# ?0/??\")\"");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BlueMixedFractionSignSectionsKeepTypedValuesAndIndependentFont(bool colorFirst)
    {
        await WithOutput("", FractionPaintStyles(MixedFractionSignField, MixedFractionSignField, "value()&gt;=0", colorFirst, "#0000ff"), Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.5"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.5" table:formula="of:=-[.A1]"/>
            """), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal(new[] { "0.5", "0", "-0.5" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
            Assert.Equal("-A1", (string?)cells[2].Element(Main + "f"));
            var styles = Read(zip, "xl/styles.xml");
            var cellStyles = styles.Descendants(Main + "cellXfs").Single().Elements().ToArray();
            var fonts = styles.Descendants(Main + "fonts").Single().Elements().ToArray();
            Assert.All(cells, cell =>
            {
                Assert.Equal("""[$-409]# ??/??;[BLUE]\(# ??/??\)""", Code(zip, cell));
                var cellStyle = cellStyles[(int?)cell.Attribute("s") ?? 0];
                var font = fonts[(int?)cellStyle.Attribute("fontId") ?? 0];
                Assert.Equal("FF206020", (string?)font.Element(Main + "color")?.Attribute("rgb"));
            });
        });
    }

    [Theory]
    [InlineData(GroupedFractionSignField, GroupedFractionSignField, "#0000ff", "value()&gt;=0", "[$-409]\"(\"#,##0 ??/??\")\"")]
    [InlineData(FixedFractionSignField, FixedFractionSignField, "#0000ff", "value()&gt;=0", "[$-409]\"(\"# ?/16\")\"")]
    [InlineData(MixedFractionSignField, ThreeDigitMixedFractionSignField, "#0000ff", "value()&gt;=0", "[$-409]\"(\"# ??/??\")\"")]
    [InlineData(MixedFractionSignField, MixedFractionSignField, "#0000ff", "value()&gt;=1", "[$-409]\"(\"# ??/??\")\"")]
    [InlineData(MixedFractionSignField, MixedFractionSignField, "#0000ff", null, "[$-409]\"(\"# ??/??\")\"")]
    [InlineData(MixedFractionSignField, MixedFractionSignField, "#00ff00", "value()&gt;=0", "[$-409]\"(\"# ??/??\")\"")]
    public async Task UnqualifiedFractionPaintKeepsTheSingleSectionFallback(string negative, string nonnegative, string rgb,
        string? condition, string expected)
    {
        using var source = SpreadsheetStyleTests.Package("", FractionPaintStyles(negative, nonnegative, condition, true, rgb),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.5"/>"""));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(condition is null ? 1 : 2, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic => Assert.Equal(SpreadsheetNumberFormatsWarning, diagnostic.Message));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal(expected, Code(zip, Cell(zip)));
    }

    private static string FractionPaintStyles(string negative, string nonnegative, string? condition, bool colorFirst, string rgb,
        string language = "en", string country = "US")
    {
        var color = $"""<style:text-properties fo:color="{rgb}"/>""";
        var map = condition is null ? "" : $"""<style:map style:condition="{condition}" style:apply-style-name="Nonnegative"/>""";
        var picture = "<number:text>(</number:text>" + negative + ClosingSignText;
        return $"""
            <office:automatic-styles>
              <number:number-style style:name="Nonnegative" number:language="{language}" number:country="{country}">
                {nonnegative}
              </number:number-style>
              <number:number-style style:name="Negative" number:language="{language}" number:country="{country}">
                {(colorFirst ? color + picture : picture + color)}
                {map}
              </number:number-style>
              <style:style style:name="Cell" style:family="table-cell" style:data-style-name="Negative">
                <style:text-properties fo:color="#206020"/>
              </style:style>
            </office:automatic-styles>
            """;
    }

    private const string AsymmetricFractionPicture = """[$-409]# ??/??;[RED]\(# ???/???\)""";

    [Fact]
    public Task DifferentMixedFractionCapsKeepTheirSignedPicturesAndLiveResults()
        => CheckDifferentMixedFractionCaps("en", "US", AsymmetricFractionPicture, named: false);

    [Fact]
    public Task DutchMixedFractionCapsKeepTheirSignedPicturesAndLiveResults()
        => CheckDifferentMixedFractionCaps("nl", "NL", AsymmetricFractionPicture.Replace("409", "413", StringComparison.Ordinal), named: true);

    private static async Task CheckDifferentMixedFractionCaps(string language, string country, string expected, bool named)
    {
        var styles = AsymmetricFractionStyles(ThreeDigitMixedFractionSignField, MixedFractionSignField, "#ff0000", language, country);
        var namedStyles = named ? styles.Replace("office:automatic-styles", "office:styles", StringComparison.Ordinal) : "";
        await WithOutput(namedStyles, named ? "" : styles, Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.009900990099"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.009900990099" table:formula="of:=-[.A1]"/>
            """), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal(new[] { "0.009900990099", "0", "-0.009900990099" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
            Assert.Equal("-A1", (string?)cells[2].Element(Main + "f"));
            Assert.All(cells, cell => Assert.Equal(expected, Code(zip, cell)));
        });
    }

    [Theory]
    [InlineData(MixedFractionSignField, ThreeDigitMixedFractionSignField, "#ff0000")]
    [InlineData(ThreeDigitMixedFractionSignField, MixedFractionSignField, "#0000ff")]
    public async Task DifferentFractionCapsRequireTheQualifiedRedSignOrder(string negative, string nonnegative, string rgb)
    {
        using var source = SpreadsheetStyleTests.Package("", AsymmetricFractionStyles(negative, nonnegative, rgb),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.009900990099"/>"""));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData(MixedFractionSignField, ThreeDigitMixedFractionSignField, "#ff0000", "nl", "NL")]
    [InlineData(ThreeDigitMixedFractionSignField, ThreeDigitMixedFractionSignField, "#ff0000", "nl", "NL")]
    [InlineData(ThreeDigitMixedFractionSignField, MixedFractionSignField, "#0000ff", "nl", "NL")]
    [InlineData(ThreeDigitMixedFractionSignField, MixedFractionSignField, "#ff0000", "de", "DE")]
    public async Task LocalizedFractionCapsRequireTheQualifiedDutchRedSignOrder(string negative, string nonnegative, string rgb,
        string language, string country)
    {
        using var source = SpreadsheetStyleTests.Package("", AsymmetricFractionStyles(negative, nonnegative, rgb, language, country),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.009900990099"/>"""));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task DifferentFractionCapsKeepTheirDifferentialFallback()
    {
        var named = AsymmetricFractionStyles(ThreeDigitMixedFractionSignField, MixedFractionSignField, "#ff0000")
            .Replace("office:automatic-styles", "office:styles", StringComparison.Ordinal)
            .Replace("</office:styles>", """
                <style:style style:name="Conditional" style:family="table-cell">
                  <style:map style:condition="cell-content()&gt;0" style:apply-style-name="Cell"/>
                </style:style>
                </office:styles>
                """, StringComparison.Ordinal);
        using var source = SpreadsheetStyleTests.Package(named, "", Table("""
            <table:table-cell table:style-name="Conditional" office:value-type="float" office:value="1"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(SpreadsheetNumberFormatsWarning, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.NotEmpty(sheet.Descendants(Main + "conditionalFormatting"));
        var live = Assert.Single(sheet.Descendants(Main + "c"), entry => (string?)entry.Attribute("r") == "B1");
        Assert.Equal(AsymmetricFractionPicture, Code(zip, live));
        var dxf = Assert.Single(Read(zip, "xl/styles.xml").Descendants(Main + "dxf"));
        Assert.Equal("[$-409]\"(\"# ???/???\")\"", (string?)dxf.Element(Main + "numFmt")?.Attribute("formatCode"));
    }

    private static string AsymmetricFractionStyles(string negative, string nonnegative, string rgb,
        string language = "en", string country = "US")
        => FractionPaintStyles(negative, nonnegative, "value()&gt;=0", true, rgb, language, country)
            .Replace("""style:name="Nonnegative" """, """style:name="Nonnegative" style:volatile="true" """, StringComparison.Ordinal);

    [Fact]
    public async Task NamedFractionThresholdKeepsExplicitNegativeAndDefaultRedSections()
    {
        await WithOutput(ThresholdFractionStyles(MixedFractionSignField, "value()&gt;=1"), "", Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.25"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.4995"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.999" table:formula="of:=[.D1]*2"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="1"/>
            """), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal(new[] { "-0.25", "0", "-0", "0.4995", "0.999", "1" },
                cells.Select(cell => (string?)cell.Element(Main + "v")));
            Assert.Equal("D1*2", (string?)cells[4].Element(Main + "f"));
            Assert.All(cells, cell => Assert.Equal(
                """[>=1][$-409]# ??/??;[RED][<0]\(# ??/??\);[RED]\(# ??/??\)""", Code(zip, cell)));
        });
    }

    [Theory]
    [InlineData(MixedFractionSignField, "value()&gt;=2")]
    [InlineData(ThreeDigitMixedFractionSignField, "value()&gt;=1")]
    public async Task OtherFractionThresholdsAndUnmatchedPartnersKeepTheirDiagnosedPicture(string nonnegative, string condition)
    {
        using var source = SpreadsheetStyleTests.Package(ThresholdFractionStyles(nonnegative, condition), "", Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.999"/>
            """));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await SpreadsheetFractionTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message == SpreadsheetNumberFormatsWarning);
        using var output = new MemoryStream(bytes);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal("[$-409]\"(\"# ??/??\")\"", Code(zip, Cell(zip)));
    }

    private static string ThresholdFractionStyles(string nonnegative, string condition)
        => AsymmetricFractionStyles(MixedFractionSignField, nonnegative, "#ff0000")
            .Replace("office:automatic-styles", "office:styles", StringComparison.Ordinal)
            .Replace("value()&gt;=0", condition, StringComparison.Ordinal);

    [Fact]
    public async Task ItalianImproperSignSectionsKeepEditableValuesWithOneRoundingDiagnostic()
    {
        const string message = "Excel can display 0/1 for small nonzero values in this improper fraction picture.";
        const string picture = """[$-410]??/??;[RED]\(??/??\)""";
        using var source = ItalianImproperFraction(ImproperFractionSignField, "#ff0000");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);
        Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);

        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "-0.0078125", "0", "0.0078125" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
        Assert.Equal("-A1", (string?)cells[2].Element(Main + "f"));
        Assert.All(cells, cell => Assert.Equal(picture, Code(zip, cell)));
    }

    [Theory]
    [InlineData(ImproperFractionSignField, "#0000ff", false)]
    [InlineData(ThreeDigitImproperFractionSignField, "#ff0000", false)]
    [InlineData(ImproperFractionSignField, "#ff0000", true)]
    public async Task OtherItalianImproperSignSectionsKeepTheSinglePicture(string nonnegative, string rgb, bool grouping)
    {
        using var source = ItalianImproperFraction(nonnegative, rgb, grouping);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message == SpreadsheetNumberFormatsWarning);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c");
        Assert.All(cells, cell => Assert.Equal("[$-410]\"(\"??/??\")\"", Code(zip, cell)));
    }

    private static MemoryStream ItalianImproperFraction(string nonnegative, string rgb, bool grouping = false)
    {
        var named = AsymmetricFractionStyles(ImproperFractionSignField, nonnegative, rgb, "it", "IT")
            .Replace("office:automatic-styles", "office:styles", StringComparison.Ordinal);
        if (grouping) { named = named.Replace("<number:fraction ", "<number:fraction number:grouping=\"true\" ", StringComparison.Ordinal); }
        return SpreadsheetStyleTests.Package(named, "", Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.0078125"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.0078125" table:formula="of:=-[.A1]"/>
            """));
    }

    [Fact]
    public Task GermanGroupedFractionsKeepEditableSignSectionsWithOneDisplayDiagnostic()
        => AssertGermanGroupedFractionPair(GroupedFractionSignField, "#,##0 ??/??", "");

    [Fact]
    public Task NamedGermanGroupedCap999KeepsEditableMatchingRedSectionsWithOneDisplayDiagnostic()
        => AssertGermanGroupedFractionPair(ThreeDigitGroupedFractionSignField, "#,##0 ???/???", "");

    [Fact]
    public Task NamedGermanGroupedCap999KeepsMatchingMetreSuffixes()
        => AssertGermanGroupedFractionPair(ThreeDigitGroupedFractionSignField, "#,##0 ???/???", " m");

    private static async Task AssertGermanGroupedFractionPair(string field, string mask, string suffix)
    {
        const string message = "Excel uses its configured grouping separator and can display zero for small nonzero values in this grouped fraction picture.";
        var code = suffix.Length == 0 ? $"[$-407]{mask};[RED]\\({mask}\\)"
            : $"[$-407]{mask}\"{suffix}\";[RED]\\({mask}\"{suffix})\"";
        var picture = suffix.Length == 0 ? field : field + $"<number:text>{suffix}</number:text>";
        using var source = GermanGroupedFraction(picture, picture, "#ff0000", true);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);
        Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);

        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "-1234567.75", "0", "1234567.75" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
        Assert.Equal("-A1", (string?)cells[2].Element(Main + "f"));
        Assert.All(cells, cell => Assert.Equal(code, Code(zip, cell)));
    }

    [Theory]
    [InlineData(GroupedFractionSignField, "#0000ff")]
    [InlineData(ThreeDigitGroupedFractionSignField, "#ff0000")]
    public Task OtherGermanGroupedSignSectionsKeepTheirSingleSectionFallback(string nonnegative, string rgb)
        => AssertGermanGroupedFractionFallback(GroupedFractionSignField, nonnegative, rgb, true, "[$-407]\"(\"#,##0 ??/??\")\"");

    [Theory]
    [InlineData(true, GroupedFractionSignField, "#ff0000")]
    [InlineData(true, ThreeDigitGroupedFractionSignField, "#0000ff")]
    [InlineData(false, ThreeDigitGroupedFractionSignField, "#ff0000")]
    public Task GermanGroupedCap999RequiresBothMatchingNamedRedSections(bool named, string nonnegative, string rgb)
        => AssertGermanGroupedFractionFallback(ThreeDigitGroupedFractionSignField, nonnegative, rgb, named,
            "[$-407]\"(\"#,##0 ???/???\")\"");

    [Fact]
    public Task GermanGroupedCap999KeepsItsFallbackWhenOnlyTheNegativeHasMetres()
        => AssertGermanGroupedFractionFallback(ThreeDigitGroupedFractionSignField + "<number:text> m</number:text>",
            ThreeDigitGroupedFractionSignField, "#ff0000", true, "[$-407]\"(\"#,##0 ???/???\" m\"\")\"");

    private static async Task AssertGermanGroupedFractionFallback(string negative, string nonnegative, string rgb, bool named, string expected)
    {
        using var source = GermanGroupedFraction(negative, nonnegative, rgb, named);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, diagnostic => diagnostic.Message == SpreadsheetNumberFormatsWarning);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c");
        Assert.All(cells, cell => Assert.Equal(expected, Code(zip, cell)));
    }

    private static MemoryStream GermanGroupedFraction(string negative, string nonnegative, string rgb, bool named)
    {
        var styles = AsymmetricFractionStyles(negative, nonnegative, rgb, "de", "DE");
        var content = Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-1234567.75"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="1234567.75" table:formula="of:=-[.A1]"/>
            """);
        return named
            ? SpreadsheetStyleTests.Package(styles.Replace("office:automatic-styles", "office:styles", StringComparison.Ordinal), "", content)
            : SpreadsheetStyleTests.Package("", styles, content);
    }

    [Fact]
    public Task NamedFixedSixteenthsKeepTwoZeroFilledNumeratorPositions()
    {
        var field = OptionalNumeratorField(2, 2, 2, """number:denominator-value="16" """);
        return AssertGroupedFractionSignPair(true, "#ff0000", field, field, ("en", "US", "409"),
            ("# 00/16", "Excel can change zero padding and midpoint rounding in this fixed-sixteenth fraction picture.", ""), true);
    }

    [Theory]
    [InlineData(true, "BR", "416", 16, true)]
    [InlineData(false, "BR", "416", 16, false)]
    [InlineData(true, "PT", "816", 16, false)]
    [InlineData(true, "BR", "416", 32, false)]
    public Task BrazilianFixedSixteenthsRequireMatchingNamedRedPictures(bool named, string country, string locale,
        int positiveDenominator, bool qualified)
    {
        return AssertGroupedFractionSignPair(named, "#ff0000", FixedSignField(false, 1, 16),
            FixedSignField(false, 1, positiveDenominator), ("pt", country, locale),
            ("# ?/16", "Excel can change blank-fraction padding and midpoint rounding in this Brazilian fixed-sixteenth fraction picture.", ""), qualified);
    }

    private const string GroupedQuarterDisplayLoss =
        "Excel uses its configured grouping separator and can round fixed-quarter midpoint captions differently in this grouped fraction picture.";

    [Theory]
    [InlineData("GB", "809", true, "#ff0000", true, "", true)]
    [InlineData("GB", "809", false, "#ff0000", true, "", false)]
    [InlineData("GB", "809", true, "#0000ff", true, "", false)]
    [InlineData("GB", "809", true, "#ff0000", false, "", false)]
    [InlineData("GB", "809", true, "#ff0000", true, " ft", true)]
    [InlineData("GB", "809", false, "#ff0000", true, " ft", false)]
    [InlineData("GB", "809", true, "#ff0000", true, " m", true)]
    [InlineData("US", "409", true, "#ff0000", true, " ft", false)]
    [InlineData("US", "409", true, "#ff0000", true, "", false)]
    public Task BritishGroupedQuarterSignsRequireMatchingNamedRedPictures(string country, string locale, bool named,
        string rgb, bool positiveGrouped, string unit, bool qualified)
    {
        var suffix = unit.Length == 0 ? "" : $"<number:text>{unit}</number:text>";
        var displayLoss = unit == " m"
            ? "Excel uses its configured grouping separator and can change blank-fraction padding and fixed-quarter midpoint rounding in this grouped fraction picture."
            : GroupedQuarterDisplayLoss;
        return AssertGroupedFractionSignPair(named, rgb, FixedSignField(true, 1, 4) + suffix,
            FixedSignField(positiveGrouped, 1, 4) + suffix, ("en", country, locale), ("#,##0 ?/4", displayLoss, unit), qualified);
    }

    [Theory]
    [InlineData(true, "#ff0000", false, "", true)]
    [InlineData(false, "#ff0000", false, "", false)]
    [InlineData(true, "#0000ff", false, "", false)]
    [InlineData(true, "#ff0000", true, "", false)]
    [InlineData(true, "#ff0000", false, " ft", false)]
    public Task BritishUngroupedQuarterSignsRequireMatchingNamedRedPictures(bool named, string rgb,
        bool positiveGrouped, string unit, bool qualified)
    {
        const string displayLoss = "Excel can change blank-fraction padding and midpoint rounding in this ungrouped fixed-quarter picture.";
        var suffix = unit.Length == 0 ? "" : $"<number:text>{unit}</number:text>";
        return AssertGroupedFractionSignPair(named, rgb, FixedSignField(false, 1, 4) + suffix,
            FixedSignField(positiveGrouped, 1, 4) + suffix, ("en", "GB", "809"), ("# ?/4", displayLoss, unit), qualified);
    }

    [Fact]
    public Task BritishGroupedQuarterFeetRequiresTheSuffixOnBothSigns()
        => AssertGroupedFractionSignPair(true, "#ff0000", FixedSignField(true, 1, 4) + FeetSignText,
            FixedSignField(true, 1, 4), ("en", "GB", "809"), ("#,##0 ?/4", GroupedQuarterDisplayLoss, " ft"), false);

    [Theory]
    [InlineData(true, "#ff0000", true, true, "", true)]
    [InlineData(false, "#ff0000", true, true, "", false)]
    [InlineData(true, "#0000ff", true, true, "", false)]
    [InlineData(true, "#ff0000", false, true, "", false)]
    [InlineData(true, "#ff0000", true, false, "", false)]
    [InlineData(true, "#ff0000", true, true, " m", false)]
    [InlineData(true, "#ff0000", true, true, " ft", false)]
    public Task GermanGroupedQuarterSignsRequireUnsuffixedMatchingNamedRedPictures(bool named, string rgb,
        bool negativeGrouped, bool nonnegativeGrouped, string unit, bool qualified)
    {
        var mask = negativeGrouped ? "#,##0 ?/4" : "# ?/4";
        var suffix = unit.Length == 0 ? "" : $"<number:text>{unit}</number:text>";
        return AssertGroupedFractionSignPair(named, rgb, FixedSignField(negativeGrouped, 1, 4) + suffix,
            FixedSignField(nonnegativeGrouped, 1, 4) + suffix, ("de", "DE", "407"),
            (mask, GroupedQuarterDisplayLoss, unit), qualified);
    }

    private const string GroupedSixteenthField = """
        <number:fraction number:min-integer-digits="1" number:grouping="true"
            number:min-numerator-digits="1" number:denominator-value="16"/>
        """;
    private const string GroupedSixteenthDisplayLoss =
        "Excel uses its configured grouping separator and can round fixed-sixteenth midpoint captions differently in this grouped fraction picture.";

    [Theory]
    [InlineData(true, "#ff0000", GroupedSixteenthField, true)]
    [InlineData(false, "#ff0000", GroupedSixteenthField, false)]
    [InlineData(true, "#0000ff", GroupedSixteenthField, false)]
    [InlineData(true, "#ff0000", FixedFractionSignField, false)]
    public Task FrenchGroupedSixteenthSignsRequireTheQualifiedNamedRedPair(bool named, string rgb, string positive, bool qualified)
        => AssertGroupedFractionSignPair(named, rgb, GroupedSixteenthField, positive, ("fr", "FR", "40C"),
            ("#,##0 ?/16", GroupedSixteenthDisplayLoss, " ft"), qualified);

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    public Task BritishGroupedSixteenthSignsRequireMatchingNamedRedPictures(
        bool named, bool negativeFeet, bool nonnegativeFeet, bool qualified)
        => AssertGroupedFractionSignPair(named, "#ff0000",
            GroupedSixteenthField + (negativeFeet ? FeetSignText : ""),
            GroupedSixteenthField + (nonnegativeFeet ? FeetSignText : ""), ("en", "GB", "809"),
            ("#,##0 ?/16", GroupedSixteenthDisplayLoss, " ft"), qualified);

    [Theory]
    [InlineData(true, "#ff0000", "", "", true)]
    [InlineData(true, "#ff0000", " m", " m", true)]
    [InlineData(false, "#ff0000", "", "", false)]
    [InlineData(true, "#ff0000", " m", "", false)]
    [InlineData(true, "#ff0000", " ft", " ft", true)]
    [InlineData(false, "#ff0000", " ft", " ft", false)]
    [InlineData(true, "#0000ff", "", "", false)]
    public Task GermanGroupedSixteenthSignsRequireMatchingNamedMetrePictures(
        bool named, string rgb, string negativeUnit, string nonnegativeUnit, bool qualified)
    {
        return AssertGroupedFractionSignPair(named, rgb, Field(negativeUnit), Field(nonnegativeUnit), ("de", "DE", "407"),
            ("#,##0 ?/16", GroupedSixteenthDisplayLoss, negativeUnit), qualified);

        static string Field(string unit) => unit.Length == 0 ? GroupedSixteenthField : GroupedSixteenthField + $"<number:text>{unit}</number:text>";
    }

    private const string GroupedThirtySecondField = """
        <number:fraction number:min-integer-digits="1" number:grouping="true"
            number:min-numerator-digits="2" number:denominator-value="32"/>
        """;
    private const string GroupedThirtySecondDisplayLoss =
        "Excel uses its configured grouping separator and can round fixed-thirty-second midpoint captions differently in this grouped fraction picture.";

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    public Task BritishGroupedThirtySecondSignsRequireMatchingNamedRedPictures(
        bool named, bool negativeFeet, bool nonnegativeFeet, bool qualified)
        => AssertGroupedFractionSignPair(named, "#ff0000",
            GroupedThirtySecondField + (negativeFeet ? FeetSignText : ""),
            GroupedThirtySecondField + (nonnegativeFeet ? FeetSignText : ""), ("en", "GB", "809"),
            ("#,##0 ??/32", GroupedThirtySecondDisplayLoss, " ft"), qualified);

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    public Task FrenchGroupedThirtySecondSignsRequireMatchingNamedRedPictures(
        bool named, bool negativeFeet, bool nonnegativeFeet, bool qualified)
        => AssertGroupedFractionSignPair(named, "#ff0000",
            GroupedThirtySecondField + (negativeFeet ? FeetSignText : ""),
            GroupedThirtySecondField + (nonnegativeFeet ? FeetSignText : ""), ("fr", "FR", "40C"),
            ("#,##0 ??/32", GroupedThirtySecondDisplayLoss, " ft"), qualified);

    [Theory]
    [InlineData(16, true, " m", " m", true)]
    [InlineData(32, true, " m", " m", true)]
    [InlineData(16, false, " m", " m", false)]
    [InlineData(32, false, " m", " m", false)]
    [InlineData(16, true, " m", "", false)]
    [InlineData(32, true, " m", " ft", false)]
    [InlineData(16, true, " ft", " ft", true)]
    [InlineData(16, false, " ft", " ft", false)]
    [InlineData(32, true, " cm", " cm", false)]
    public Task FrenchGroupedFixedFractionSignsRequireMatchingNamedMetrePictures(
        int denominator, bool named, string negativeUnit, string nonnegativeUnit, bool qualified)
        => AssertGroupedFixedFractionUnitPair(denominator, named, negativeUnit, nonnegativeUnit, ("fr", "FR", "40C"), qualified);

    [Theory]
    [InlineData(16, true, " m", " m", true)]
    [InlineData(32, true, " m", " m", true)]
    [InlineData(16, false, " m", " m", false)]
    [InlineData(32, false, " m", " m", false)]
    [InlineData(16, true, " m", "", false)]
    [InlineData(32, true, " m", " ft", false)]
    [InlineData(16, true, "m", "m", false)]
    [InlineData(32, true, " cm", " cm", false)]
    public Task BritishGroupedFixedFractionSignsRequireMatchingNamedMetrePictures(
        int denominator, bool named, string negativeUnit, string nonnegativeUnit, bool qualified)
        => AssertGroupedFixedFractionUnitPair(denominator, named, negativeUnit, nonnegativeUnit, ("en", "GB", "809"), qualified);

    [Theory]
    [InlineData("es", "ES", "C0A", 16, true, "", "", true)]
    [InlineData("es", "ES", "C0A", 16, true, " m", " m", true)]
    [InlineData("es", "ES", "C0A", 16, true, " ft", " ft", true)]
    [InlineData("es", "ES", "C0A", 32, true, "", "", true)]
    [InlineData("es", "ES", "C0A", 32, true, " m", " m", true)]
    [InlineData("es", "ES", "C0A", 32, true, " ft", " ft", true)]
    [InlineData("es", "ES", "C0A", 32, false, " m", " m", false)]
    [InlineData("it", "IT", "410", 16, true, "", "", true)]
    [InlineData("it", "IT", "410", 16, true, " m", " m", true)]
    [InlineData("it", "IT", "410", 16, true, " ft", " ft", true)]
    [InlineData("it", "IT", "410", 32, true, "", "", true)]
    [InlineData("it", "IT", "410", 32, true, " m", " m", true)]
    [InlineData("it", "IT", "410", 32, true, " ft", " ft", true)]
    [InlineData("it", "IT", "410", 32, false, " m", " m", false)]
    [InlineData("nl", "NL", "413", 16, true, "", "", true)]
    [InlineData("nl", "NL", "413", 16, true, " m", " m", true)]
    [InlineData("nl", "NL", "413", 16, true, " ft", " ft", true)]
    [InlineData("nl", "NL", "413", 32, true, "", "", true)]
    [InlineData("nl", "NL", "413", 32, true, " m", " m", true)]
    [InlineData("nl", "NL", "413", 32, true, " ft", " ft", true)]
    [InlineData("nl", "NL", "413", 32, false, " m", " m", false)]
    [InlineData("it", "IT", "410", 16, true, " m", " ft", false)]
    [InlineData("nl", "NL", "413", 32, true, " ft", "", false)]
    public Task RegionalGroupedFixedFractionSignsRequireMatchingNamedRedSections(
        string language, string country, string locale, int denominator, bool named, string negativeUnit, string nonnegativeUnit, bool qualified)
        => AssertGroupedFixedFractionUnitPair(denominator, named, negativeUnit, nonnegativeUnit, (language, country, locale), qualified);

    [Theory]
    [InlineData("de", "DE", "407", 8, true, "", "", true)]
    [InlineData("de", "DE", "407", 8, true, " m", " m", true)]
    [InlineData("de", "DE", "407", 8, true, " ft", " ft", true)]
    [InlineData("de", "DE", "407", 64, true, "", "", true)]
    [InlineData("de", "DE", "407", 64, true, " m", " m", true)]
    [InlineData("de", "DE", "407", 64, true, " ft", " ft", true)]
    [InlineData("es", "ES", "C0A", 8, true, "", "", true)]
    [InlineData("es", "ES", "C0A", 8, true, " m", " m", true)]
    [InlineData("es", "ES", "C0A", 8, true, " ft", " ft", true)]
    [InlineData("es", "ES", "C0A", 64, true, "", "", true)]
    [InlineData("es", "ES", "C0A", 64, true, " m", " m", true)]
    [InlineData("es", "ES", "C0A", 64, true, " ft", " ft", true)]
    [InlineData("fr", "FR", "40C", 8, true, "", "", true)]
    [InlineData("fr", "FR", "40C", 8, true, " m", " m", true)]
    [InlineData("fr", "FR", "40C", 8, true, " ft", " ft", true)]
    [InlineData("fr", "FR", "40C", 64, true, "", "", true)]
    [InlineData("fr", "FR", "40C", 64, true, " m", " m", true)]
    [InlineData("fr", "FR", "40C", 64, true, " ft", " ft", true)]
    [InlineData("it", "IT", "410", 8, true, "", "", true)]
    [InlineData("it", "IT", "410", 8, true, " m", " m", true)]
    [InlineData("it", "IT", "410", 8, true, " ft", " ft", true)]
    [InlineData("it", "IT", "410", 64, true, "", "", true)]
    [InlineData("it", "IT", "410", 64, true, " m", " m", true)]
    [InlineData("it", "IT", "410", 64, true, " ft", " ft", true)]
    [InlineData("nl", "NL", "413", 8, true, "", "", true)]
    [InlineData("nl", "NL", "413", 8, true, " m", " m", true)]
    [InlineData("nl", "NL", "413", 8, true, " ft", " ft", true)]
    [InlineData("nl", "NL", "413", 64, true, "", "", true)]
    [InlineData("nl", "NL", "413", 64, true, " m", " m", true)]
    [InlineData("nl", "NL", "413", 64, true, " ft", " ft", true)]
    [InlineData("en", "GB", "809", 64, true, "", "", true)]
    [InlineData("en", "GB", "809", 64, true, " m", " m", true)]
    [InlineData("en", "GB", "809", 64, true, " ft", " ft", true)]
    [InlineData("fr", "FR", "40C", 8, false, " ft", " ft", false)]
    [InlineData("en", "GB", "809", 64, false, " m", " m", false)]
    [InlineData("nl", "NL", "413", 64, true, " m", " ft", false)]
    [InlineData("it", "IT", "410", 8, true, " cm", " cm", false)]
    public Task RegionalGroupedEighthAndSixtyFourthSignsRequireMatchingNamedRedSections(
        string language, string country, string locale, int denominator, bool named, string negativeUnit, string nonnegativeUnit, bool qualified)
        => AssertGroupedFixedFractionUnitPair(denominator, named, negativeUnit, nonnegativeUnit, (language, country, locale), qualified);

    [Theory]
    [InlineData(true, "#ff0000", " ft", " ft", true)]
    [InlineData(true, "#ff0000", " m", " m", true)]
    [InlineData(true, "#ff0000", " m", " ft", false)]
    [InlineData(true, "#ff0000", " m", "", false)]
    [InlineData(true, "#0000ff", " ft", " ft", false)]
    [InlineData(false, "#ff0000", " ft", " ft", false)]
    public Task BritishGroupedEighthUnitsRequireMatchingNamedRedSections(bool named, string rgb,
        string negativeUnit, string positiveUnit, bool qualified)
    {
        const string displayLoss =
            "Spreadsheet editors can use their configured grouping separator and can differ in blank-fraction padding or midpoint rounding for this fixed-eighth picture.";
        static string Field(string unit) => FixedSignField(true, 1, 8)
            + (unit.Length == 0 ? "" : $"<number:text>{unit}</number:text>");
        return AssertGroupedFractionSignPair(named, rgb, Field(negativeUnit), Field(positiveUnit),
            ("en", "GB", "809"), ("#,##0 ?/8", displayLoss, negativeUnit), qualified);
    }

    [Fact]
    public Task BritishGroupedEighthSignsKeepUnpaintedAutomaticSections() =>
        AssertEditableSignSections("number", "", FixedSignField(true, 1, 8), "", ClosingSignText, "en", "GB", false,
            "[$-809]#,##0 ?/8;\\(#,##0 ?/8\\)");

    private static Task AssertGroupedFixedFractionUnitPair(
        int denominator, bool named, string negativeUnit, string nonnegativeUnit, (string Language, string Country, string Code) locale, bool qualified)
    {
        var (field, mask, displayLoss) = denominator switch
        {
            8 => (FixedSignField(true, 1, 8), "#,##0 ?/8",
                "Excel uses its configured grouping separator and can round fixed-eighth midpoint captions differently in this grouped fraction picture."),
            16 => (GroupedSixteenthField, "#,##0 ?/16", GroupedSixteenthDisplayLoss),
            32 => (GroupedThirtySecondField, "#,##0 ??/32", GroupedThirtySecondDisplayLoss),
            64 => (FixedSignField(true, 2, 64), "#,##0 ??/64",
                "Excel uses its configured grouping separator and can round fixed-sixty-fourth midpoint captions differently in this grouped fraction picture."),
            _ => throw new ArgumentOutOfRangeException(nameof(denominator))
        };
        return AssertGroupedFractionSignPair(named, "#ff0000", Field(negativeUnit), Field(nonnegativeUnit), locale,
            (mask, displayLoss, negativeUnit), qualified);

        string Field(string unit) => unit.Length == 0 ? field : field + $"<number:text>{unit}</number:text>";
    }

    [Theory]
    [InlineData(true, "", "", true)]
    [InlineData(true, " m", " m", true)]
    [InlineData(false, "", "", false)]
    [InlineData(true, " m", "", false)]
    [InlineData(true, " ft", " ft", true)]
    [InlineData(false, " ft", " ft", false)]
    [InlineData(true, " ft", " m", false)]
    public Task GermanGroupedThirtySecondSignsRequireMatchingNamedMetrePictures(
        bool named, string negativeUnit, string nonnegativeUnit, bool qualified)
    {
        return AssertGroupedFractionSignPair(named, "#ff0000", Field(negativeUnit), Field(nonnegativeUnit), ("de", "DE", "407"),
            ("#,##0 ??/32", GroupedThirtySecondDisplayLoss, negativeUnit), qualified);

        static string Field(string unit) => unit.Length == 0 ? GroupedThirtySecondField : GroupedThirtySecondField + $"<number:text>{unit}</number:text>";
    }

    [Theory]
    [InlineData(99, true, "#ff0000", " m", " m", true)]
    [InlineData(999, true, "#ff0000", " m", " m", true)]
    [InlineData(99, false, "#ff0000", " m", " m", false)]
    [InlineData(999, false, "#ff0000", " m", " m", false)]
    [InlineData(99, true, "#ff0000", " m", "", false)]
    [InlineData(999, true, "#ff0000", " m", " ft", false)]
    [InlineData(999, true, "#0000ff", " m", " m", false)]
    [InlineData(99, true, "#ff0000", " cm", " cm", false)]
    public Task BritishGroupedVariableFractionSignsRequireMatchingNamedMetrePictures(
        int denominatorCap, bool named, string rgb, string negativeUnit, string nonnegativeUnit, bool qualified)
        => AssertGroupedVariableFractionUnitPair(denominatorCap, named, rgb, negativeUnit, nonnegativeUnit, ("en", "GB", "809"), qualified);

    [Theory]
    [InlineData(99, true, "#ff0000", " m", " m", true)]
    [InlineData(999, true, "#ff0000", " m", " m", true)]
    [InlineData(99, false, "#ff0000", " m", " m", false)]
    [InlineData(999, false, "#ff0000", " m", " m", false)]
    [InlineData(99, true, "#ff0000", " m", "", false)]
    [InlineData(999, true, "#ff0000", " m", " ft", false)]
    [InlineData(999, true, "#0000ff", " m", " m", false)]
    [InlineData(99, true, "#ff0000", " cm", " cm", false)]
    public Task FrenchGroupedVariableFractionSignsRequireMatchingNamedMetrePictures(
        int denominatorCap, bool named, string rgb, string negativeUnit, string nonnegativeUnit, bool qualified)
        => AssertGroupedVariableFractionUnitPair(denominatorCap, named, rgb, negativeUnit, nonnegativeUnit, ("fr", "FR", "40C"), qualified);

    [Theory]
    [InlineData(99, true, "#ff0000", " ft", " ft", true)]
    [InlineData(999, true, "#ff0000", " ft", " ft", true)]
    [InlineData(99, false, "#ff0000", " ft", " ft", false)]
    [InlineData(999, false, "#ff0000", " ft", " ft", false)]
    [InlineData(99, true, "#ff0000", " ft", "", false)]
    [InlineData(999, true, "#ff0000", " ft", " m", false)]
    [InlineData(999, true, "#0000ff", " ft", " ft", false)]
    [InlineData(99, true, "#ff0000", " cm", " cm", false)]
    public Task GermanGroupedVariableFractionFeetRequireMatchingNamedRedSections(
        int denominatorCap, bool named, string rgb, string negativeUnit, string nonnegativeUnit, bool qualified)
        => AssertGroupedVariableFractionUnitPair(denominatorCap, named, rgb, negativeUnit, nonnegativeUnit, ("de", "DE", "407"), qualified);

    [Theory]
    [InlineData("es", "ES", "C0A", 99, true, "#ff0000", "", "", true)]
    [InlineData("es", "ES", "C0A", 99, true, "#ff0000", " m", " m", true)]
    [InlineData("es", "ES", "C0A", 999, true, "#ff0000", "", "", true)]
    [InlineData("es", "ES", "C0A", 999, true, "#ff0000", " m", " m", true)]
    [InlineData("es", "ES", "C0A", 99, false, "#ff0000", " m", " m", false)]
    [InlineData("it", "IT", "410", 99, true, "#ff0000", "", "", true)]
    [InlineData("it", "IT", "410", 99, true, "#ff0000", " m", " m", true)]
    [InlineData("it", "IT", "410", 999, true, "#ff0000", "", "", true)]
    [InlineData("it", "IT", "410", 999, true, "#ff0000", " m", " m", true)]
    [InlineData("it", "IT", "410", 99, false, "#ff0000", " m", " m", false)]
    [InlineData("nl", "NL", "413", 99, true, "#ff0000", "", "", true)]
    [InlineData("nl", "NL", "413", 99, true, "#ff0000", " m", " m", true)]
    [InlineData("nl", "NL", "413", 999, true, "#ff0000", "", "", true)]
    [InlineData("nl", "NL", "413", 999, true, "#ff0000", " m", " m", true)]
    [InlineData("nl", "NL", "413", 99, false, "#ff0000", " m", " m", false)]
    [InlineData("it", "IT", "410", 999, true, "#0000ff", " m", " m", false)]
    [InlineData("nl", "NL", "413", 999, true, "#ff0000", " m", "", false)]
    public Task RegionalGroupedOptionalFractionSignsRequireMatchingNamedRedSections(
        string language, string country, string locale, int denominatorCap, bool named, string rgb,
        string negativeUnit, string nonnegativeUnit, bool qualified)
        => AssertGroupedVariableFractionUnitPair(denominatorCap, named, rgb, negativeUnit, nonnegativeUnit, (language, country, locale), qualified);

    private static Task AssertGroupedVariableFractionUnitPair(
        int denominatorCap, bool named, string rgb, string negativeUnit, string nonnegativeUnit,
        (string Language, string Country, string Code) locale, bool qualified)
    {
        const string displayLoss =
            "Excel uses its configured grouping separator and can display zero for small nonzero values in this grouped fraction picture.";
        var (field, mask) = denominatorCap == 99
            ? (GroupedFractionSignField, "#,##0 ??/??")
            : (ThreeDigitGroupedFractionSignField, "#,##0 ???/???");
        return AssertGroupedFractionSignPair(named, rgb, Field(negativeUnit), Field(nonnegativeUnit), locale,
            (mask, displayLoss, negativeUnit), qualified);

        string Field(string unit) => unit.Length == 0 ? field : field + $"<number:text>{unit}</number:text>";
    }

    [Theory]
    [InlineData(true, "#ff0000", " m", " m", true)]
    [InlineData(false, "#ff0000", " m", " m", false)]
    [InlineData(true, "#ff0000", " m", "", false)]
    [InlineData(true, "#ff0000", " m", " ft", false)]
    [InlineData(true, "#0000ff", " m", " m", false)]
    [InlineData(true, "#ff0000", " cm", " cm", false)]
    public Task GermanGroupedCap99FractionSignsRequireMatchingNamedMetrePictures(
        bool named, string rgb, string negativeUnit, string nonnegativeUnit, bool qualified)
    {
        const string displayLoss =
            "Excel uses its configured grouping separator and can display zero for small nonzero values in this grouped fraction picture.";
        return AssertGroupedFractionSignPair(named, rgb, Field(negativeUnit), Field(nonnegativeUnit), ("de", "DE", "407"),
            ("#,##0 ??/??", displayLoss, negativeUnit), qualified);

        static string Field(string unit) => unit.Length == 0 ? GroupedFractionSignField
            : GroupedFractionSignField + $"<number:text>{unit}</number:text>";
    }

    [Theory]
    [InlineData("de", "DE", "407", 2, false, false, true, "#ff0000", true)]
    [InlineData("de", "DE", "407", 3, true, false, true, "#ff0000", true)]
    [InlineData("de", "DE", "407", 1, false, true, true, "#ff0000", true)]
    [InlineData("de", "DE", "407", 2, true, true, true, "#ff0000", true)]
    [InlineData("es", "ES", "C0A", 2, false, false, true, "#ff0000", true)]
    [InlineData("es", "ES", "C0A", 3, true, false, true, "#ff0000", true)]
    [InlineData("es", "ES", "C0A", 1, false, true, true, "#ff0000", true)]
    [InlineData("es", "ES", "C0A", 2, true, true, true, "#ff0000", true)]
    [InlineData("fr", "FR", "40C", 2, false, false, true, "#ff0000", true)]
    [InlineData("fr", "FR", "40C", 3, true, false, true, "#ff0000", true)]
    [InlineData("fr", "FR", "40C", 1, false, true, true, "#ff0000", true)]
    [InlineData("fr", "FR", "40C", 2, true, true, true, "#ff0000", true)]
    [InlineData("it", "IT", "410", 2, false, false, true, "#ff0000", true)]
    [InlineData("it", "IT", "410", 3, true, false, true, "#ff0000", true)]
    [InlineData("it", "IT", "410", 1, false, true, true, "#ff0000", true)]
    [InlineData("it", "IT", "410", 2, true, true, true, "#ff0000", true)]
    [InlineData("nl", "NL", "413", 2, false, false, true, "#ff0000", true)]
    [InlineData("nl", "NL", "413", 3, true, false, true, "#ff0000", true)]
    [InlineData("nl", "NL", "413", 1, false, true, true, "#ff0000", true)]
    [InlineData("nl", "NL", "413", 2, true, true, true, "#ff0000", true)]
    [InlineData("fr", "FR", "40C", 2, true, false, false, "#ff0000", false)]
    [InlineData("de", "DE", "407", 2, true, true, false, "#ff0000", false)]
    [InlineData("it", "IT", "410", 2, true, false, true, "#0000ff", false)]
    [InlineData("es", "ES", "C0A", 2, true, true, true, "#0000ff", false)]
    public Task RegionalDecimalAndPercentPairsRequireNamedMatchingRedSections(string language, string country, string locale,
        int decimals, bool grouped, bool percent, bool named, string rgb, bool qualified)
        => AssertRegionalDecimalSignPair((language, country, locale), decimals, decimals, percent, grouped, named, rgb, null, qualified);

    [Theory]
    [InlineData("de", "DE", "407", 2, 1, false, true, true, null, true)]
    [InlineData("de", "DE", "407", 4, 2, false, true, true, null, true)]
    [InlineData("de", "DE", "407", 2, 1, true, true, true, null, true)]
    [InlineData("de", "DE", "407", 4, 2, true, true, true, null, true)]
    [InlineData("es", "ES", "C0A", 2, 1, false, true, true, null, true)]
    [InlineData("es", "ES", "C0A", 4, 2, false, true, true, null, true)]
    [InlineData("es", "ES", "C0A", 2, 1, true, true, true, null, true)]
    [InlineData("es", "ES", "C0A", 4, 2, true, true, true, null, true)]
    [InlineData("fr", "FR", "40C", 2, 1, false, true, true, null, true)]
    [InlineData("fr", "FR", "40C", 4, 2, false, true, true, null, true)]
    [InlineData("fr", "FR", "40C", 2, 1, true, true, true, null, true)]
    [InlineData("fr", "FR", "40C", 4, 2, true, true, true, "", true)]
    [InlineData("it", "IT", "410", 2, 1, false, true, true, null, true)]
    [InlineData("it", "IT", "410", 4, 2, false, true, true, null, true)]
    [InlineData("it", "IT", "410", 2, 1, true, true, true, null, true)]
    [InlineData("it", "IT", "410", 4, 2, true, true, true, null, true)]
    [InlineData("nl", "NL", "413", 2, 1, false, true, true, null, true)]
    [InlineData("nl", "NL", "413", 4, 2, false, true, true, null, true)]
    [InlineData("nl", "NL", "413", 2, 1, true, true, true, null, true)]
    [InlineData("nl", "NL", "413", 4, 2, true, true, true, null, true)]
    [InlineData("fr", "FR", "40C", 2, 1, false, true, false, null, false)]
    [InlineData("de", "DE", "407", 2, 1, true, true, false, null, false)]
    [InlineData("it", "IT", "410", 2, 1, true, false, true, null, false)]
    [InlineData("es", "ES", "C0A", 2, 0, false, true, true, null, false)]
    [InlineData("nl", "NL", "413", 4, 2, true, true, true, " ", false)]
    public Task RegionalGroupedVariableDecimalAndPercentPairsRequireNamedMatchingRequiredAndOptionalDigits(
        string language, string country, string locale, int decimals, int minimumDecimals, bool percent,
        bool grouped, bool named, string? replacement, bool qualified)
        => AssertRegionalDecimalSignPair((language, country, locale), decimals, minimumDecimals, percent,
            grouped, named, "#ff0000", replacement, qualified);

    private static Task AssertRegionalDecimalSignPair((string Language, string Country, string Code) locale, int decimals, int minimumDecimals,
        bool percent, bool grouped, bool named, string rgb, string? replacement, bool qualified)
    {
        const string displayLoss = "Excel uses its configured decimal and grouping separators in this regional sign picture.";
        var grouping = grouped ? "true" : "false";
        var replacementAttribute = replacement is null ? "" : $" number:decimal-replacement=\"{replacement}\"";
        var field = $"<number:number number:min-integer-digits=\"1\" number:grouping=\"{grouping}\" "
            + $"number:decimal-places=\"{decimals}\" number:min-decimal-places=\"{minimumDecimals}\"{replacementAttribute}/>";
        var mask = (grouped ? "#,##0." : "0.") + new string('0', minimumDecimals)
            + new string(replacement == " " ? '?' : '#', decimals - minimumDecimals);
        if (percent)
        {
            field += "<number:text>%</number:text>";
            mask += "%";
        }
        return AssertNamedSignPair(named, rgb, field, field, locale, (mask, displayLoss, ""), qualified,
            percent ? "percentage" : "number");
    }

    [Theory]
    [InlineData("de", "DE", "407", 2, 2, false, true, "#ff0000", " mm", " mm", true)]
    [InlineData("de", "DE", "407", 3, 3, true, true, "#ff0000", " kg", " kg", true)]
    [InlineData("de", "DE", "407", 4, 2, true, true, "#ff0000", " kWh", " kWh", true)]
    [InlineData("de", "DE", "407", 1, 1, true, true, "#ff0000", " °C", " °C", true)]
    [InlineData("es", "ES", "C0A", 2, 2, false, true, "#ff0000", " mm", " mm", true)]
    [InlineData("es", "ES", "C0A", 3, 3, true, true, "#ff0000", " kg", " kg", true)]
    [InlineData("es", "ES", "C0A", 4, 2, true, true, "#ff0000", " kWh", " kWh", true)]
    [InlineData("es", "ES", "C0A", 1, 1, true, true, "#ff0000", " °C", " °C", true)]
    [InlineData("fr", "FR", "40C", 2, 2, false, true, "#ff0000", " mm", " mm", true)]
    [InlineData("fr", "FR", "40C", 3, 3, true, true, "#ff0000", " kg", " kg", true)]
    [InlineData("fr", "FR", "40C", 4, 2, true, true, "#ff0000", " kWh", " kWh", true)]
    [InlineData("fr", "FR", "40C", 1, 1, true, true, "#ff0000", " °C", " °C", true)]
    [InlineData("it", "IT", "410", 2, 2, false, true, "#ff0000", " mm", " mm", true)]
    [InlineData("it", "IT", "410", 3, 3, true, true, "#ff0000", " kg", " kg", true)]
    [InlineData("it", "IT", "410", 4, 2, true, true, "#ff0000", " kWh", " kWh", true)]
    [InlineData("it", "IT", "410", 1, 1, true, true, "#ff0000", " °C", " °C", true)]
    [InlineData("nl", "NL", "413", 2, 2, false, true, "#ff0000", " mm", " mm", true)]
    [InlineData("nl", "NL", "413", 3, 3, true, true, "#ff0000", " kg", " kg", true)]
    [InlineData("nl", "NL", "413", 4, 2, true, true, "#ff0000", " kWh", " kWh", true)]
    [InlineData("nl", "NL", "413", 1, 1, true, true, "#ff0000", " °C", " °C", true)]
    [InlineData("de", "DE", "407", 2, 2, true, false, "#ff0000", " kg", " kg", false)]
    [InlineData("fr", "FR", "40C", 2, 2, true, true, "#0000ff", " kg", " kg", false)]
    [InlineData("es", "ES", "C0A", 2, 2, true, true, "#ff0000", " kg", " g", false)]
    [InlineData("nl", "NL", "413", 4, 2, true, true, "#ff0000", " kWh", " KWh", false)]
    [InlineData("it", "IT", "410", 2, 2, true, true, "#ff0000", " m/s", " m/s", false)]
    [InlineData("de", "DE", "407", 2, 2, true, true, "#ff0000", " m²", " m²", true)]
    [InlineData("de", "DE", "407", 2, 2, false, true, "#ff0000", " m³", " m³", true)]
    [InlineData("de", "DE", "407", 2, 2, true, true, "#ff0000", " m³", " m²", false)]
    [InlineData("de", "DE", "407", 2, 2, true, true, "#ff0000", " m⁴", " m⁴", false)]
    [InlineData("de", "DE", "407", 2, 2, false, true, "#ff0000", " m²", " m²", false)]
    [InlineData("de", "DE", "407", 2, 2, true, true, "#ff0000", " m³", " m³", false)]
    [InlineData("de", "DE", "407", 3, 3, true, true, "#ff0000", " m²", " m²", false)]
    [InlineData("es", "ES", "C0A", 2, 2, true, true, "#ff0000", " m²", " m²", false)]
    public Task RegionalMeasurementPairsRequireNamedMatchingUnitSuffixes(string language, string country, string locale,
        int decimals, int minimumDecimals, bool grouped, bool named, string rgb, string negativeUnit, string nonnegativeUnit, bool qualified)
    {
        const string displayLoss = "Excel uses its configured decimal and grouping separators in this regional sign picture.";
        var grouping = grouped ? "true" : "false";
        var field = $"<number:number number:min-integer-digits=\"1\" number:grouping=\"{grouping}\" "
            + $"number:decimal-places=\"{decimals}\" number:min-decimal-places=\"{minimumDecimals}\"/>";
        var mask = (grouped ? "#,##0." : "0.") + new string('0', minimumDecimals) + new string('#', decimals - minimumDecimals);
        return AssertNamedSignPair(named, rgb, field + $"<number:text>{negativeUnit}</number:text>",
            field + $"<number:text>{nonnegativeUnit}</number:text>", (language, country, locale), (mask, displayLoss, negativeUnit),
            qualified, "number");
    }

    [Fact]
    public Task RegionalMeasurementPairsMatchSplitLiteralFragments()
    {
        const string displayLoss = "Excel uses its configured decimal and grouping separators in this regional sign picture.";
        return AssertNamedSignPair(true, "#ff0000", DecimalSignField + "<number:text> kg</number:text>",
            DecimalSignField + "<number:text> </number:text><number:text>k</number:text><number:text>g</number:text>", ("de", "DE", "407"),
            ("0.00", displayLoss, " kg"), true, "number");
    }

    private static Task AssertGroupedFractionSignPair(bool named, string rgb, string negative, string positive,
        (string Language, string Country, string Code) locale, (string Mask, string DisplayLoss, string Unit) picture, bool qualified)
        => AssertNamedSignPair(named, rgb, negative, positive, locale, picture, qualified, "number");

    private static async Task AssertNamedSignPair(bool named, string rgb, string negative, string positive,
        (string Language, string Country, string Code) locale, (string Mask, string DisplayLoss, string Unit) picture, bool qualified, string family)
    {
        var styles = AsymmetricFractionStyles(negative, positive, rgb, locale.Language, locale.Country)
            .Replace("number:number-style", $"number:{family}-style", StringComparison.Ordinal);
        var content = Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-1234567.75"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="2345.03125" table:formula="of:=2345+1/32"/>
            """);
        using var source = named
            ? SpreadsheetStyleTests.Package(styles.Replace("office:automatic-styles", "office:styles", StringComparison.Ordinal), "", content)
            : SpreadsheetStyleTests.Package("", styles, content);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(qualified, Assert.Single(strict.Diagnostics).Message == picture.DisplayLoss);

        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        if (qualified)
        {
            Assert.Equal(picture.DisplayLoss, Assert.Single(lossy.Diagnostics).Message);
        }
        else
        {
            Assert.Contains(lossy.Diagnostics, diagnostic => diagnostic.Message == SpreadsheetNumberFormatsWarning);
            Assert.DoesNotContain(lossy.Diagnostics, diagnostic => diagnostic.Message == picture.DisplayLoss);
        }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "-1234567.75", "0", "2345.03125" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
        Assert.Equal("2345+1/32", (string?)cells[2].Element(Main + "f"));
        var code = (qualified, negative.EndsWith($"<number:text>{picture.Unit}</number:text>", StringComparison.Ordinal)) switch
        {
            (true, false) => $$"""[$-{{locale.Code}}]{{picture.Mask}};[RED]\({{picture.Mask}}\)""",
            (true, true) => $"[$-{locale.Code}]{picture.Mask}\"{picture.Unit}\";[RED]\\({picture.Mask}\"{picture.Unit})\"",
            (false, true) => $"[$-{locale.Code}]\"(\"{picture.Mask}\"{picture.Unit}\"\")\"",
            _ => $"[$-{locale.Code}]\"(\"{picture.Mask}\")\""
        };
        Assert.All(cells, cell => Assert.Equal(code, Code(zip, cell)));
    }

    private const string SingleSlotThirtySecondFractionField = """
        <number:fraction number:min-integer-digits="0" number:min-numerator-digits="1" number:denominator-value="32"/>
        """;
    private const string FixedSixteenthAndThirtySecondDisplayLoss =
        "Excel can round exact midpoints differently in this fixed-sixteenth and fixed-thirty-second fraction picture.";

    [Theory]
    [InlineData(true, 32, 16, "#ff0000", true)]
    [InlineData(false, 32, 16, "#ff0000", false)]
    [InlineData(true, 16, 32, "#ff0000", false)]
    [InlineData(true, 32, 32, "#ff0000", false)]
    [InlineData(true, 32, 16, "#0000ff", false)]
    public async Task UnequalFixedFractionSignsRequireTheQualifiedNamedRedPair(
        bool named, int negativeDivisor, int positiveDivisor, string rgb, bool qualified)
    {
        var negative = negativeDivisor == 16 ? FixedFractionSignField : SingleSlotThirtySecondFractionField;
        var positive = positiveDivisor == 16 ? FixedFractionSignField : SingleSlotThirtySecondFractionField;
        var styles = AsymmetricFractionStyles(negative, positive, rgb);
        var content = Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.015625"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.03125" table:formula="of:=-[.A1]*2"/>
            """);
        using var source = named
            ? SpreadsheetStyleTests.Package(styles.Replace("office:automatic-styles", "office:styles", StringComparison.Ordinal), "", content)
            : SpreadsheetStyleTests.Package("", styles, content);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(qualified, Assert.Single(strict.Diagnostics).Message == FixedSixteenthAndThirtySecondDisplayLoss);

        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        if (qualified)
        {
            Assert.Equal(FixedSixteenthAndThirtySecondDisplayLoss, Assert.Single(lossy.Diagnostics).Message);
        }
        else
        {
            Assert.Contains(lossy.Diagnostics, diagnostic => diagnostic.Message == SpreadsheetNumberFormatsWarning);
            Assert.DoesNotContain(lossy.Diagnostics, diagnostic => diagnostic.Message == FixedSixteenthAndThirtySecondDisplayLoss);
        }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "-0.015625", "0", "0.03125" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
        Assert.Equal("-A1*2", (string?)cells[2].Element(Main + "f"));
        var code = qualified ? """[$-409]# ?/16;[RED]\(# ?/32\)""" : $"[$-409]\"(\"# ?/{negativeDivisor}\")\"";
        Assert.All(cells, cell => Assert.Equal(code, Code(zip, cell)));
    }

    private const string BlankWholeFixedFractionField = """
        <number:fraction number:min-integer-digits="2" number:min-numerator-digits="2" number:denominator-value="16"
            xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"
            loext:max-blank-integer-digits="2" loext:max-numerator-digits="2"/>
        """;

    [Fact]
    public Task FixedSixteenthsKeepIndependentlyEditableBlankWholeAndSignSections() =>
        AssertEditableSignSections("number", "", BlankWholeFixedFractionField, "", ClosingSignText, "en", "US",
            true, """[$-409]?? ??/16;[RED]\(?? ??/16\)""");

    [Fact]
    public async Task StandaloneFixedSixteenthsKeepBlankWholeSlots()
    {
        await WithOutput("", StandaloneFractionStyles(BlankWholeFixedFractionField), Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.5"/>
            """), zip =>
        {
            var cell = Cell(zip);
            Assert.Equal("-0.5", (string?)cell.Element(Main + "v"));
            Assert.Equal("[$-409]?? ??/16", Code(zip, cell));
        });
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task AlignedVariableFractionsKeepBlankWholeDigitsAndEditableNumbers(int width, bool paired)
    {
        const string message = "Excel can round small nonzero values differently in this aligned variable fraction picture.";
        var field = AlignedVariableFractionField(width);
        var styles = paired ? AsymmetricFractionStyles(field, field, "#ff0000") : StandaloneFractionStyles(field);
        using var input = SpreadsheetStyleTests.Package("", styles, Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.0078125"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.0078125" table:formula="of:=-[.A1]"/>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);

        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "-0.0078125", "0", "0.0078125" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
        Assert.Equal("-A1", (string?)cells[2].Element(Main + "f"));
        var slots = new string('?', width);
        var mask = $"?? {slots}/{slots}";
        var code = paired ? $$"""[$-409]{{mask}};[RED]\({{mask}}\)""" : $"[$-409]{mask}";
        Assert.All(cells, cell => Assert.Equal(code, Code(zip, cell)));
    }

    [Fact]
    public async Task DifferingAlignedVariableCapsStillKeepTheirSingleSectionFallback()
    {
        var styles = AsymmetricFractionStyles(AlignedVariableFractionField(3), AlignedVariableFractionField(2), "#ff0000");
        using var source = SpreadsheetStyleTests.Package("", styles, Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-1.25"/>
            """));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await SpreadsheetFractionTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message == SpreadsheetNumberFormatsWarning);
        using var output = new MemoryStream(bytes);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal("[$-409]\"(\"?? ???/???\")\"", Code(zip, Cell(zip)));
    }

    private static string AlignedVariableFractionField(int width) => $"""
        <number:fraction number:min-integer-digits="2" number:min-numerator-digits="{width}"
            number:min-denominator-digits="{width}" number:max-denominator-value="{new string('9', width)}"
            xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"
            loext:max-blank-integer-digits="2" loext:max-numerator-digits="{width}"/>
        """;

    [Theory]
    [InlineData("loext:max-blank-integer-digits=\"2\"", "loext:max-blank-integer-digits=\"1\"")]
    [InlineData("number:denominator-value=\"16\"", "number:denominator-value=\"32\"")]
    [InlineData("number:denominator-value=\"16\"", "number:denominator-value=\"16\" number:grouping=\"true\"")]
    public async Task UnqualifiedFixedBlankWholeShapesStillRequireLossPermission(string before, string after)
    {
        var field = BlankWholeFixedFractionField.Replace(before, after, StringComparison.Ordinal);
        using var source = SpreadsheetStyleTests.Package("", StandaloneFractionStyles(field),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.5"/>"""));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData(2, 3, 1, "[$-409]# #?0/??")]
    [InlineData(1, 2, 0, "[$-409]# #?/??")]
    [InlineData(1, 30, 0, "[$-409]# #############################?/??")]
    public async Task VariableFractionNumeratorsKeepOptionalAndZeroSlots(int minimum, int maximum, int zeros, string expected)
    {
        await WithOutput("", StandaloneFractionStyles(OptionalNumeratorField(minimum, maximum, zeros, VariableDenominator)),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="-3"/>"""), zip =>
        {
            var cell = Cell(zip);
            Assert.Equal("-3", (string?)cell.Element(Main + "v"));
            Assert.Equal(expected, Code(zip, cell));
        });
    }

    [Theory]
    [InlineData(2, 1, VariableDenominator)]
    [InlineData(1, 31, VariableDenominator)]
    [InlineData(2, 3, """number:denominator-value="16" """)]
    [InlineData(2, 3, VariableDenominator + """loext:zeros-denominator-digits="1" """)]
    public async Task UnqualifiedOptionalNumeratorsRetainTheirDiagnostic(int minimum, int maximum, string denominator)
    {
        var field = OptionalNumeratorField(minimum, maximum, 0, denominator);
        using var source = SpreadsheetStyleTests.Package("", StandaloneFractionStyles(field),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.5"/>"""));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
    }

    private const string VariableDenominator = """number:min-denominator-digits="2" number:max-denominator-value="99" """;

    private static string OptionalNumeratorField(int minimum, int maximum, int zeros, string denominator) => $"""
        <number:fraction xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"
            number:min-integer-digits="0" number:min-numerator-digits="{minimum}" loext:max-numerator-digits="{maximum}"
            loext:zeros-numerator-digits="{zeros}" {denominator}/>
        """;

    private static string StandaloneFractionStyles(string field) => $"""
        <office:automatic-styles>
          <number:number-style style:name="Fixed" number:language="en" number:country="US">{field}</number:number-style>
          <style:style style:name="Cell" style:family="table-cell" style:data-style-name="Fixed"/>
        </office:automatic-styles>
        """;

    private static string WithZeroNumerator(string field, string zeros)
    {
        const string loext = " xmlns:loext=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\"";
        var declaration = field == MixedFractionSignField ? "" : loext;
        return field.Replace("/>", $"{declaration} loext:zeros-numerator-digits=\"{zeros}\"/>", StringComparison.Ordinal);
    }

    [Fact]
    public Task RedundantFixedNumeratorWidthKeepsBritishFractionSignSections() =>
        AssertEditableSignSections("number", "", FixedFractionSignField.Replace("/>", """
             xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" loext:max-numerator-digits="1"/>
            """, StringComparison.Ordinal), "", ClosingSignText, "en", "GB", true, "[$-809]# ?/16;[RED]\\(# ?/16\\)");

    [Theory]
    [InlineData("en", "GB", MixedFractionSignField, true, "[$-809]# ??/??;[RED]\\(# ??/??\\)")]
    [InlineData("en", "GB", ImproperFractionSignField, true, "[$-809]??/??;[RED]\\(??/??\\)")]
    [InlineData("en", "GB", FixedFractionSignField, true, "[$-809]# ?/16;[RED]\\(# ?/16\\)")]
    [InlineData("en", "GB", GroupedFractionSignField, true, "[$-809]#,##0 ??/??;[RED]\\(#,##0 ??/??\\)")]
    [InlineData("fr", "FR", MixedFractionSignField, false, "[$-40C]# ??/??;\\(# ??/??\\)")]
    [InlineData("fr", "FR", ImproperFractionSignField, true, "[$-40C]??/??;[RED]\\(??/??\\)")]
    [InlineData("fr", "FR", FixedFractionSignField, true, "[$-40C]# ?/16;[RED]\\(# ?/16\\)")]
    [InlineData("fr", "FR", ThreeDigitImproperFractionSignField, true, "[$-40C]???/???;[RED]\\(???/???\\)")]
    [InlineData("de", "DE", MixedFractionSignField, true, "[$-407]# ??/??;[RED]\\(# ??/??\\)")]
    [InlineData("it", "IT", MixedFractionSignField, true, "[$-410]# ??/??;[RED]\\(# ??/??\\)")]
    [InlineData("es", "ES", MixedFractionSignField, true, "[$-C0A]# ??/??;[RED]\\(# ??/??\\)")]
    [InlineData("es", "ES", ThreeDigitMixedFractionSignField, true, "[$-C0A]# ???/???;[RED]\\(# ???/???\\)")]
    [InlineData("nl", "NL", MixedFractionSignField, true, "[$-413]# ??/??;[RED]\\(# ??/??\\)")]
    public Task LocalizedFractionSignSectionsKeepTheirExplicitLocale(string language, string country, string field, bool red, string expected) =>
        AssertEditableSignSections("number", "", field, "", ClosingSignText, language, country, red, expected);

    [Theory]
    [InlineData("en", "GB", FeetSignText, "<number:text> ft)</number:text>", true, "[$-809]# ??/??\" ft\";[RED]\\(# ??/??\" ft)\"")]
    [InlineData("fr", "FR", "<number:text> </number:text><number:text>ft</number:text>",
        "<number:text> f</number:text><number:text>t</number:text>" + ClosingSignText, false, "[$-40C]# ??/??\" ft\";\\(# ??/??\" ft)\"")]
    public Task LocalizedFractionSignSectionsKeepOrderedFeetSuffix(string language, string country, string positiveTail, string negativeTail,
        bool red, string expected) =>
        AssertEditableSignSections("number", "", MixedFractionSignField, positiveTail, negativeTail, language, country, red, expected);

    [Theory]
    [InlineData(true, "<number:text> ft)</number:text>", "[$-409]#,##0 ??/??\" ft\";[RED]\\(#,##0 ??/??\" ft)\"")]
    [InlineData(false, "<number:text> </number:text><number:text>ft</number:text>" + ClosingSignText,
        "[$-409]#,##0 ??/??\" ft\";\\(#,##0 ??/??\" ft)\"")]
    public Task UsGroupedFractionSignSectionsKeepOrderedFeetSuffix(bool red, string negativeTail, string expected) =>
        AssertEditableSignSections("number", "", GroupedFractionSignField, FeetSignText, negativeTail, "en", "US", red, expected);

    [Fact]
    public Task BritishGroupedFractionSignSectionsKeepFeetSuffix() =>
        AssertEditableSignSections("number", "", GroupedFractionSignField, FeetSignText, "<number:text> ft)</number:text>", "en", "GB",
            true, "[$-809]#,##0 ??/??\" ft\";[RED]\\(#,##0 ??/??\" ft)\"");

    [Fact]
    public Task BritishGroupedThreeDigitFractionSignSectionsKeepFeetSuffix() =>
        AssertEditableSignSections("number", "", ThreeDigitGroupedFractionSignField, FeetSignText, "<number:text> ft)</number:text>", "en", "GB",
            true, "[$-809]#,##0 ???/???\" ft\";[RED]\\(#,##0 ???/???\" ft)\"");

    [Theory]
    [InlineData("number", "", "", "2", "", "[$-409]0.00;[RED]\"(\"0.00\")\";\"-\"")]
    [InlineData("number", "", "", "3", DecimalSignField, "[$-409]0.00;[RED]\"(\"0.000\")\";\"-\"0.00")]
    [InlineData("number", "<number:text>$</number:text>", "", "2", "", "[$-409]\"$\"0.00;[RED]\"($\"0.00\")\";\"-\"")]
    [InlineData("percentage", "", "%", "2", "", "[$-409]0.00%;[RED]\"(\"0.00%\")\";\"-\"")]
    public async Task ThreeSignSectionsKeepEditableTypedValuesAndIndependentZero(string family, string prefix, string suffix,
        string negativePrecision, string zeroField, string expected)
    {
        var named = ThreeSignSectionStyles(family, prefix, suffix, negativePrecision, zeroField);
        var cells = Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="1.25"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-1.25" table:formula="of:=-[.A1]"/>
            """);
        await WithOutput(named, ThreeSignCellStyle("Native"), cells, zip =>
        {
            var converted = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal(new[] { "1.25", "0", "-1.25" }, converted.Select(cell => (string?)cell.Element(Main + "v")));
            Assert.Equal("-A1", (string?)converted[2].Element(Main + "f"));
            Assert.All(converted, cell => Assert.Equal(expected, Code(zip, cell)));
        });
    }

    [Theory]
    [InlineData("Missing", "Native")]
    [InlineData("Negative", "Negative")]
    public async Task ThreeSignSectionsDiagnoseMissingAndDirectColoredBranches(string negativeTarget, string cellStyle)
    {
        var named = ThreeSignSectionStyles("number", "", "", "2", "").Replace(
            "style:apply-style-name=\"Negative\"", $"style:apply-style-name=\"{negativeTarget}\"", StringComparison.Ordinal);
        using var source = SpreadsheetStyleTests.Package(named, ThreeSignCellStyle(cellStyle),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>"""));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        if (negativeTarget == "Missing") { Assert.Equal(0, output.Length); }
        Assert.Equal(0, budget.Current);
        Assert.Single(sink.Diagnostics);
    }

    private static string ThreeSignSectionStyles(string family, string prefix, string suffix, string negativePrecision, string zeroField) => $"""
        <office:styles>
          <number:{family}-style style:name="Positive" style:volatile="true" number:language="en" number:country="US">
            {prefix}{DecimalSignField}<number:text>{suffix}</number:text>
          </number:{family}-style>
          <number:{family}-style style:name="Negative" style:volatile="true" number:language="en" number:country="US">
            <style:text-properties fo:color="#ff0000"/>
            <number:text>{(prefix.Length == 0 ? "(" : "($")}</number:text>
            <number:number number:decimal-places="{negativePrecision}"/><number:text>{suffix})</number:text>
          </number:{family}-style>
          <number:number-style style:name="Native" number:language="en" number:country="US">
            <number:text>-</number:text>{zeroField}
            <style:map style:condition="value()&gt;0" style:apply-style-name="Positive"/>
            <style:map style:condition="value()&lt;0" style:apply-style-name="Negative"/>
          </number:number-style>
        </office:styles>
        """;

    private static string ThreeSignCellStyle(string name) => $"""
        <office:automatic-styles>
          <style:style style:name="Cell" style:family="table-cell" style:data-style-name="{name}"/>
        </office:automatic-styles>
        """;

    [Theory]
    [InlineData("<number:text>text </number:text><number:text-content/>", "\"text \"@", "text Alpha")]
    [InlineData("<number:text-content/><number:text> (text)</number:text>", "@\" (text)\"", "Alpha (text)")]
    public async Task FourthSectionKeepsLiteralAndFormulaText(string textPicture, string expectedTextPicture, string displayed)
    {
        var cells = Table($"""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-1.25"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="string" office:string-value="Alpha"><text:p>{displayed}</text:p></table:table-cell>
            <table:table-cell table:style-name="Cell" office:value-type="string" office:string-value="Beta" table:formula="of:=&quot;Beta&quot;"/>
            """);
        await WithOutput(FourSectionStyles(textPicture, "Zero"), ThreeSignCellStyle("Native"), cells, zip =>
        {
            var actual = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal("-1.25", (string?)actual[0].Element(Main + "v"));
            Assert.Equal("0", (string?)actual[1].Element(Main + "v"));
            Assert.Equal("Alpha", (string?)actual[2].Element(Main + "is")?.Element(Main + "t"));
            Assert.Equal("Beta", (string?)actual[3].Element(Main + "v"));
            Assert.Equal("\"Beta\"", (string?)actual[3].Element(Main + "f"));
            Assert.All(actual, cell => Assert.Equal("[$-409]0.00;[RED]\"(\"0.00\")\";\"-\";" + expectedTextPicture, Code(zip, cell)));
        });
    }

    [Fact]
    public async Task FrenchFourthSectionKeepsTypedTextAndItsNativePrefixWithLossPermission()
    {
        const string prefix = "<number:text>texte </number:text><number:text-content/>";
        const string displayLoss =
            "Excel uses its configured decimal separator, and Calc can omit the text prefix in this French decimal picture.";
        const string expected = """[$-40C]0.00;[RED]\(0.00\);\-;"texte "@""";
        var cells = Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-1.25"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="string" office:string-value="0042"><text:p>texte 0042</text:p></table:table-cell>
            <table:table-cell table:style-name="Cell" office:value-type="string" office:string-value="Beta" table:formula="of:=&quot;Beta&quot;"/>
            """);
        using var source = SpreadsheetStyleTests.Package(FourSectionStyles(prefix, "Zero", "fr", "FR"), ThreeSignCellStyle("Native"), cells);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(displayLoss, Assert.Single(sink.Diagnostics).Message);

        source.Position = 0;
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(displayLoss, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var actual = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal("-1.25", (string?)actual[0].Element(Main + "v"));
        Assert.Equal("0", (string?)actual[1].Element(Main + "v"));
        Assert.Equal("0042", (string?)actual[2].Element(Main + "is")?.Element(Main + "t"));
        Assert.Equal("Beta", (string?)actual[3].Element(Main + "v"));
        Assert.Equal("\"Beta\"", (string?)actual[3].Element(Main + "f"));
        Assert.All(actual, cell => Assert.Equal(expected, Code(zip, cell)));
    }

    [Fact]
    public async Task FourthSectionRequiresAnIndependentZeroPicture()
    {
        using var source = SpreadsheetStyleTests.Package(FourSectionStyles("<number:text-content/>", "Negative"), ThreeSignCellStyle("Native"),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>"""));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Single(sink.Diagnostics);
    }

    [Fact]
    public async Task FourthSectionStillDiagnosesDifferentSavedDisplayText()
    {
        var textPicture = "<number:text>text </number:text><number:text-content/>";
        using var source = SpreadsheetStyleTests.Package(FourSectionStyles(textPicture, "Zero"), ThreeSignCellStyle("Native"), Table("""
            <table:table-cell table:style-name="Cell" office:value-type="string" office:string-value="Alpha"><text:p>different Alpha</text:p></table:table-cell>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("display text differs", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false, """[CYAN][$-409]0.00;[MAGENTA]"("0.00")";[YELLOW]"zero "0.00;@""")]
    [InlineData(true, """[CYAN][$-409]0.00%;[MAGENTA]"("0.00%")";[YELLOW]"zero "0.00%;@""")]
    public async Task VolatileDecimalColorsRemainInTheirSections(bool percentage, string expected)
    {
        await WithOutput(ColoredSectionStyles(percentage, percentage), ThreeSignCellStyle("Native"), Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-1.25"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="1.25"/>
            """), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c");
            Assert.All(cells, cell => Assert.Equal(expected, Code(zip, cell)));
        });
    }

    [Fact]
    public Task BlueDecimalSignPairKeepsIndependentCellFont() =>
        AssertEditableSignSections("number", "", DecimalSignField, "", ClosingSignText, "en", "US",
            """<style:text-properties fo:color="#0000ff"/>""", """[$-409]0.00;[BLUE]\(0.00\)""");

    [Theory]
    [InlineData("Positive")]
    [InlineData("Zero")]
    public async Task DirectColoredPartnersStillRequireLossPermission(string branch)
    {
        using var source = SpreadsheetStyleTests.Package(ColoredSectionStyles(false, false), ThreeSignCellStyle(branch),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>"""));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Equal(SpreadsheetNumberFormatsWarning, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task PercentageZeroCannotBindToDecimalSections()
    {
        using var source = SpreadsheetStyleTests.Package(ColoredSectionStyles(false, true), ThreeSignCellStyle("Native"),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>"""));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Single(sink.Diagnostics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidLiteralKeepsWarningsInSourceOrder(bool colorFirst)
    {
        const string color = """<style:text-properties fo:color="#0000ff"/>""";
        const string literal = "<number:text>prefix&#9;</number:text>";
        var properties = colorFirst ? color + literal : literal + color;
        using var source = SpreadsheetStyleTests.Package($"""
            <office:styles>
              <number:number-style style:name="Native" number:language="en" number:country="US">
                {properties}<number:number number:decimal-places="2"/>
              </number:number-style>
            </office:styles>
            """, ThreeSignCellStyle("Native"),
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>"""));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.Equal(SpreadsheetNumberFormatsWarning, sink.Diagnostics[colorFirst ? 0 : 1].Message);
        Assert.Contains("Control characters in number-format literals", sink.Diagnostics[colorFirst ? 1 : 0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamedColorsRemainEditableOnCellsAndKeepTheDifferentialFallback()
    {
        var named = ColoredSectionStyles(false, false).Replace("</office:styles>", """
            <style:style style:name="Paint" style:family="table-cell" style:data-style-name="Native"/>
            <style:style style:name="Conditional" style:family="table-cell">
              <style:map style:condition="cell-content()&gt;0" style:apply-style-name="Paint"/>
            </style:style>
            </office:styles>
            """, StringComparison.Ordinal);
        using var source = SpreadsheetStyleTests.Package(named, "", Table("""
            <table:table-cell table:style-name="Conditional" office:value-type="float" office:value="1"/>
            <table:table-cell table:style-name="Paint" office:value-type="float" office:value="0"/>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(SpreadsheetNumberFormatsWarning, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var worksheet = Read(zip, "xl/worksheets/sheet1.xml");
        Assert.NotEmpty(worksheet.Descendants(Main + "conditionalFormatting"));
        var cell = Assert.Single(worksheet.Descendants(Main + "c"), entry => (string?)entry.Attribute("r") == "B1");
        Assert.Contains("[YELLOW]", Code(zip, cell), StringComparison.Ordinal);
        var dxf = Assert.Single(Read(zip, "xl/styles.xml").Descendants(Main + "dxf"));
        Assert.Equal("[$-409]@", (string?)dxf.Element(Main + "numFmt")?.Attribute("formatCode"));
    }

    [Fact]
    public async Task UnusedColoredPartnersReportVolatilityAndColorInOrder()
    {
        using var source = SpreadsheetStyleTests.Package(ColoredSectionStyles(false, false), "",
            Table("""<table:table-cell office:value-type="float" office:value="0"/>"""));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(6, sink.Diagnostics.Count);
        foreach (var (diagnostic, index) in sink.Diagnostics.Select((diagnostic, index) => (diagnostic, index)))
        {
            Assert.Equal("styles.xml", diagnostic.Part);
            if (index % 2 == 0) { Assert.Contains("volatile", diagnostic.Message, StringComparison.Ordinal); }
            else { Assert.Equal(SpreadsheetNumberFormatsWarning, diagnostic.Message); }
        }
        Assert.Equal(0, budget.Current);
    }

    private const string SpreadsheetNumberFormatsWarning = "Conditional, colored or extended number-format properties are not implemented.";

    private static string ColoredSectionStyles(bool percentage, bool percentageZero)
    {
        var family = percentage ? "percentage" : "number";
        var zeroFamily = percentageZero ? "percentage" : "number";
        var percent = percentage ? "%" : "";
        var zeroPercent = percentageZero ? "<number:text>%</number:text>" : "";
        return $"""
            <office:styles>
              <number:{family}-style style:name="Positive" style:volatile="true" number:language="en" number:country="US">
                <style:text-properties fo:color="#00ffff"/>{DecimalSignField}<number:text>{percent}</number:text>
              </number:{family}-style>
              <number:{family}-style style:name="Negative" style:volatile="true" number:language="en" number:country="US">
                <style:text-properties fo:color="#ff00ff"/><number:text>(</number:text>{DecimalSignField}<number:text>{percent})</number:text>
              </number:{family}-style>
              <number:{zeroFamily}-style style:name="Zero" style:volatile="true" number:language="en" number:country="US">
                <style:text-properties fo:color="#ffff00"/><number:text>zero </number:text>{DecimalSignField}{zeroPercent}
              </number:{zeroFamily}-style>
              <number:text-style style:name="Native" number:language="en" number:country="US">
                <number:text-content/>
                <style:map style:condition="value()&gt;0" style:apply-style-name="Positive"/>
                <style:map style:condition="value()&lt;0" style:apply-style-name="Negative"/>
                <style:map style:condition="value()=0" style:apply-style-name="Zero"/>
              </number:text-style>
            </office:styles>
            """;
    }

    private static string FourSectionStyles(string textPicture, string zeroName)
        => FourSectionStyles(textPicture, zeroName, "en", "US");

    private static string FourSectionStyles(string textPicture, string zeroName, string language, string country) => $"""
        <office:styles>
          <number:number-style style:name="Positive" style:volatile="true" number:language="{language}" number:country="{country}">
            {DecimalSignField}
          </number:number-style>
          <number:number-style style:name="Negative" style:volatile="true" number:language="{language}" number:country="{country}">
            <style:text-properties fo:color="#ff0000"/><number:text>(</number:text>{DecimalSignField}<number:text>)</number:text>
          </number:number-style>
          <number:number-style style:name="Zero" style:volatile="true" number:language="{language}" number:country="{country}">
            <number:text>-</number:text>
          </number:number-style>
          <number:text-style style:name="Native" number:language="{language}" number:country="{country}">
            {textPicture}
            <style:map style:condition="value()&gt;0" style:apply-style-name="Positive"/>
            <style:map style:condition="value()&lt;0" style:apply-style-name="Negative"/>
            <style:map style:condition="value()=0" style:apply-style-name="{zeroName}"/>
          </number:text-style>
        </office:styles>
        """;

    private static Task AssertEditableSignSections(string family, string prefix, string field, string positiveTail, string negativeTail,
        string language, string country,
        bool red, string expected) => AssertEditableSignSections(family, prefix, field, positiveTail, negativeTail, language, country,
            red ? "<style:text-properties fo:color=\"#FF0000\"/>" : "", expected);

    private static async Task AssertEditableSignSections(string family, string prefix, string field, string positiveTail, string negativeTail,
        string language, string country, string color, string expected)
    {
        var named = $"""
            <office:styles>
              <number:{family}-style style:name="Nonnegative" style:volatile="true" number:language="{language}" number:country="{country}">
                {prefix}{field}{positiveTail}
              </number:{family}-style>
            </office:styles>
            """;
        var automatic = $"""
            <office:automatic-styles>
              <number:{family}-style style:name="Negative" number:language="{language}" number:country="{country}">
                {color}<number:text>(</number:text>{prefix}{field}{negativeTail}
                <style:map style:condition="value()&gt;=0" style:apply-style-name="Nonnegative"/>
              </number:{family}-style>
              <style:style style:name="Cell" style:family="table-cell" style:data-style-name="Negative">
                <style:text-properties fo:color="#206020"/>
              </style:style>
            </office:automatic-styles>
            """;
        await WithOutput(named, automatic, Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="1.25"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-1.25" table:formula="of:=-[.A1]"/>
            """), zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var styles = Read(zip, "xl/styles.xml");
            var cells = sheet.Descendants(Main + "c").ToArray();
            Assert.Equal(new[] { "1.25", "0", "-1.25" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
            Assert.Equal("-A1", (string?)cells[2].Element(Main + "f"));
            Assert.All(cells, cell =>
            {
                Assert.Equal(expected, Code(zip, cell));
                var cellStyle = styles.Descendants(Main + "cellXfs").Single().Elements().ElementAt((int?)cell.Attribute("s") ?? 0);
                var font = styles.Descendants(Main + "fonts").Single().Elements().ElementAt((int?)cellStyle.Attribute("fontId") ?? 0);
                Assert.Equal("FF206020", (string?)font.Element(Main + "color")?.Attribute("rgb"));
            });
        });
    }

    [Theory]
    [InlineData("value()&lt;-5", "Nonnegative", "2", "#FF0000", "", 2)]
    [InlineData("value()&gt;=0", "Missing", "2", "#FF0000", "", 2)]
    [InlineData("value()&gt;=0", "Nonnegative", "1", "#FF0000", "", 2)]
    [InlineData("value()&gt;=0", "Nonnegative", "2", "#FF000080", "", 2)]
    [InlineData("value()&gt;=0", "Nonnegative", "2", "#010203", "", 2)]
    [InlineData("value()&gt;=0", "Nonnegative", "2", "#FF0000", "<style:map style:condition=\"value()&gt;=0\" style:apply-style-name=\"Nonnegative\"/>", 3)]
    public async Task OtherSignConditionAndColorProfilesRetainTheSingleSectionFallback(string condition, string target,
        string positivePrecision, string color, string extraMap, int warningCount)
    {
        const string unsupported = "Conditional, colored or extended number-format properties are not implemented.";
        var styles = $"""
            <office:automatic-styles>
              <number:number-style style:name="Negative" number:language="en" number:country="US">
                <style:text-properties fo:color="{color}"/><number:text>(</number:text>
                <number:number number:decimal-places="2"/><number:text>)</number:text>
                <style:map style:condition="{condition}" style:apply-style-name="{target}"/>{extraMap}
              </number:number-style>
              <number:number-style style:name="Nonnegative" number:language="en" number:country="US">
                <number:number number:decimal-places="{positivePrecision}"/>
              </number:number-style>
              <style:style style:name="Cell" style:family="table-cell" style:data-style-name="Negative"/>
            </office:automatic-styles>
            """;
        using var source = SpreadsheetStyleTests.Package("", styles,
            Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>"""));
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, strict, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(unsupported, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, strict.Length);
        source.Position = 0;
        sink.Diagnostics.Clear();
        using var lossy = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(warningCount, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic => Assert.Equal(unsupported, diagnostic.Message));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read);
        Assert.Equal("[$-409]\"(\"0.00\")\"", Code(zip, Cell(zip)));
    }

    [Fact]
    public Task FractionSignMapsRequireMatchingLocales() =>
        AssertSignFallback(("en", "GB", MixedFractionSignField), ("fr", "FR", MixedFractionSignField), "[$-809]\"(\"# ??/??\")\"");

    [Fact]
    public Task FrenchDecimalSignSectionsRequireLossPermission() =>
        AssertSignFallback(("fr", "FR", DecimalSignField), ("fr", "FR", DecimalSignField), "[$-40C]\"(\"0.00\")\"");

    [Fact]
    public Task MatchingFractionSignMapsRequireTheSameFractionPicture() =>
        AssertSignFallback(("en", "US", MixedFractionSignField), ("en", "US", ImproperFractionSignField), "[$-409]\"(\"# ??/??\")\"");

    [Fact]
    public Task FractionSignMapsRequireMatchingLiteralSuffixes() =>
        AssertSignFallback(("en", "GB", MixedFractionSignField + FeetSignText), ("en", "GB", MixedFractionSignField),
            "[$-809]\"(\"# ??/??\" ft\"\")\"");

    [Fact]
    public Task ReorderedFractionLiteralPiecesRequireLossPermission() =>
        AssertSignFallback(("fr", "FR", MixedFractionSignField + "<number:text> t</number:text><number:text>f</number:text>"),
            ("fr", "FR", MixedFractionSignField + FeetSignText), "[$-40C]\"(\"# ??/??\" t\"\"f\"\")\"");

    [Fact]
    public Task LocalizedFractionSuffixDoesNotAdmitADifferentNegativeMask() =>
        AssertSignFallback(("fr", "FR", ImproperFractionSignField + FeetSignText),
            ("fr", "FR", MixedFractionSignField + FeetSignText), "[$-40C]\"(\"??/??\" ft\"\")\"");

    [Theory]
    [InlineData("fr", "FR", "40C")]
    [InlineData("de", "DE", "407")]
    [InlineData("es", "ES", "C0A")]
    public Task RegionalGroupedFractionSignSectionsContinueToRequireLossPermission(string language, string country, string locale) =>
        AssertSignFallback((language, country, GroupedFractionSignField), (language, country, GroupedFractionSignField),
            $"[$-{locale}]\"(\"#,##0 ??/??\")\"");

    [Fact]
    public Task FrenchGroupedFractionWithFeetStillRequiresLossPermission() =>
        AssertSignFallback(("fr", "FR", GroupedFractionSignField + FeetSignText), ("fr", "FR", GroupedFractionSignField + FeetSignText),
            "[$-40C]\"(\"#,##0 ??/??\" ft\"\")\"");

    [Theory]
    [InlineData(false, false, "#ff0000", true)]
    [InlineData(true, true, "#ff0000", true)]
    [InlineData(true, false, "#ff0000", false)]
    [InlineData(false, false, "#0000ff", false)]
    public Task NamedFrenchGroupedOptionalFractionsRequireMatchingRedSections(
        bool negativeFeet, bool nonnegativeFeet, string rgb, bool qualified)
        => AssertNamedFrenchGroupedOptionalFraction(GroupedFractionSignField, GroupedFractionSignField, "#,##0 ??/??",
            negativeFeet, nonnegativeFeet, rgb, qualified);

    [Theory]
    [InlineData(true, false, false, "#ff0000", true)]
    [InlineData(true, true, true, "#ff0000", true)]
    [InlineData(false, false, false, "#ff0000", false)]
    [InlineData(true, true, false, "#ff0000", false)]
    [InlineData(true, false, false, "#0000ff", false)]
    public Task NamedFrenchGroupedThreeDigitSectionsKeepMatchingRedMasks(bool sameCap,
        bool negativeFeet, bool nonnegativeFeet, string rgb, bool qualified)
        => AssertNamedFrenchGroupedOptionalFraction(ThreeDigitGroupedFractionSignField,
            sameCap ? ThreeDigitGroupedFractionSignField : GroupedFractionSignField, "#,##0 ???/???",
            negativeFeet, nonnegativeFeet, rgb, qualified);

    private static async Task AssertNamedFrenchGroupedOptionalFraction(string negativeField, string nonnegativeField, string mask,
        bool negativeFeet, bool nonnegativeFeet, string rgb, bool qualified)
    {
        const string message = "Excel uses its configured grouping separator and can display zero for small nonzero values in this grouped fraction picture.";
        var negative = negativeField + (negativeFeet ? FeetSignText : "");
        var nonnegative = nonnegativeField + (nonnegativeFeet ? FeetSignText : "");
        var styles = AsymmetricFractionStyles(negative, nonnegative, rgb, "fr", "FR")
            .Replace("office:automatic-styles", "office:styles", StringComparison.Ordinal);
        using var source = SpreadsheetStyleTests.Package(styles, "", Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.0078125"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.0078125" table:formula="of:=-[.A1]"/>
            """));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(qualified, Assert.Single(strict.Diagnostics).Message == message);

        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        if (qualified)
        {
            Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
        }
        else
        {
            Assert.Contains(lossy.Diagnostics, diagnostic => diagnostic.Message == SpreadsheetNumberFormatsWarning);
            Assert.DoesNotContain(lossy.Diagnostics, diagnostic => diagnostic.Message == message);
        }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "-0.0078125", "0", "0.0078125" }, cells.Select(cell => (string?)cell.Element(Main + "v")));
        Assert.Equal("-A1", (string?)cells[2].Element(Main + "f"));
        var code = (qualified, negativeFeet) switch
        {
            (true, false) => $"[$-40C]{mask};[RED]\\({mask}\\)",
            (true, true) => $"[$-40C]{mask}\" ft\";[RED]\\({mask}\" ft)\"",
            (false, true) => $"[$-40C]\"(\"{mask}\" ft\"\")\"",
            _ => $"[$-40C]\"(\"{mask}\")\""
        };
        Assert.All(cells, cell => Assert.Equal(code, Code(zip, cell)));
    }

    private const string SingleDigitMixedFractionSignField =
        """<number:fraction number:min-integer-digits="0" number:min-numerator-digits="1" number:min-denominator-digits="1" number:max-denominator-value="9"/>""";

    [Theory]
    [InlineData(true, SingleDigitMixedFractionSignField, "#ff0000", "SA", true, """[$-2000401]# ??/??;[RED][$-2000401]\(# ?/?\)""")]
    [InlineData(true, MixedFractionSignField, "#ff0000", "SA", true, """[$-2000401]# ??/??;[RED][$-2000401]\(# ??/??\)""")]
    [InlineData(false, MixedFractionSignField, "#ff0000", "SA", false, "[$-2010401]\"(\"# ??/??\")\"")]
    [InlineData(true, FixedFractionSignField, "#ff0000", "SA", false, "[$-2010401]\"(\"# ?/16\")\"")]
    [InlineData(true, ThreeDigitMixedFractionSignField, "#ff0000", "SA", false, "[$-2010401]\"(\"# ???/???\")\"")]
    [InlineData(true, MixedFractionSignField, "#0000ff", "SA", false, "[$-2010401]\"(\"# ??/??\")\"")]
    [InlineData(true, MixedFractionSignField, "#ff0000", "EG", false, "[$-2010C01]\"(\"# ??/??\")\"")]
    public async Task NamedSaudiArabicMixedFractionsKeepOnlyMatchingRedNumeralSections(bool named, string negative,
        string color, string country, bool qualified, string expected)
    {
        var message = negative == SingleDigitMixedFractionSignField
            ? "Excel can display Western zero and can round or align this asymmetric Arabic-Indic mixed fraction differently."
            : "Excel can display a Western zero for suppressed fractions and can round small nonzero values differently in this Arabic-Indic mixed fraction picture.";
        var styles = AsymmetricFractionStyles(negative, MixedFractionSignField, color, "ar", country)
            .Replace($"number:country=\"{country}\"",
                $"""
                number:country="{country}" number:transliteration-format="&#x661;" number:transliteration-language="ar"
                number:transliteration-country="{country}" number:transliteration-style="short"
                """,
                StringComparison.Ordinal);
        if (named) { styles = styles.Replace("office:automatic-styles", "office:styles", StringComparison.Ordinal); }
        var cells = Table("""
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="-0.0078125"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>
            <table:table-cell table:style-name="Cell" office:value-type="float" office:value="0.0078125" table:formula="of:=-[.A1]"/>
            """);
        using var source = SpreadsheetStyleTests.Package(named ? styles : "", named ? "" : styles, cells);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(qualified, Assert.Single(sink.Diagnostics).Message == message);

        source.Position = 0;
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        if (qualified) { Assert.Equal(message, Assert.Single(sink.Diagnostics).Message); }
        else { Assert.DoesNotContain(sink.Diagnostics, diagnostic => diagnostic.Message == message); }
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var outputCells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "-0.0078125", "0", "0.0078125" }, outputCells.Select(cell => (string?)cell.Element(Main + "v")));
        Assert.Equal("-A1", (string?)outputCells[2].Element(Main + "f"));
        Assert.All(outputCells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            Assert.Equal(expected, Code(zip, cell));
        });
    }

    [Fact]
    public Task FrenchGroupedThreeDigitFractionStillRequiresLossPermission() =>
        AssertSignFallback(("fr", "FR", ThreeDigitGroupedFractionSignField), ("fr", "FR", ThreeDigitGroupedFractionSignField),
            "[$-40C]\"(\"#,##0 ???/???\")\"");

    [Fact]
    public Task FractionSignMapsRequireMatchingFractionWidths() =>
        AssertSignFallback(("en", "US", MixedFractionSignField), ("en", "US", ThreeDigitMixedFractionSignField),
            "[$-409]\"(\"# ??/??\")\"");

    [Fact]
    public Task GroupedFractionFeetSuffixDoesNotAdmitDifferentUnits() =>
        AssertSignFallback(("en", "US", GroupedFractionSignField + "<number:text> m</number:text>"),
            ("en", "US", GroupedFractionSignField + FeetSignText), "[$-409]\"(\"#,##0 ??/??\" m\"\")\"");

    private static async Task AssertSignFallback((string Language, string Country, string Field) negative,
        (string Language, string Country, string Field) nonnegative, string expected)
    {
        using var source = SpreadsheetStyleTests.Package("", $$"""
            <office:automatic-styles>
              <number:number-style style:name="Negative" number:language="{{negative.Language}}" number:country="{{negative.Country}}">
                <number:text>(</number:text>{{negative.Field}}<number:text>)</number:text>
                <style:map style:condition="value()&gt;=0" style:apply-style-name="Nonnegative"/>
              </number:number-style>
              <number:number-style style:name="Nonnegative" number:language="{{nonnegative.Language}}" number:country="{{nonnegative.Country}}">
                {{nonnegative.Field}}
              </number:number-style>
              <style:style style:name="Cell" style:family="table-cell" style:data-style-name="Negative"/>
            </office:automatic-styles>
            """, Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="-1.25"/>"""));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal("Conditional, colored or extended number-format properties are not implemented.", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal(expected, Code(zip, Cell(zip)));
    }

    [Fact]
    public async Task MatchingDollarGlyphsDoNotIdentifyMatchingCurrencyUnits()
    {
        using var source = SpreadsheetStyleTests.Package("", """
            <office:automatic-styles>
              <number:currency-style style:name="Negative" number:language="en" number:country="US">
                <number:text>(</number:text>
                <number:currency-symbol number:language="en" number:country="US">$</number:currency-symbol>
                <number:number number:decimal-places="2"/><number:text>)</number:text>
                <style:map style:condition="value()&gt;=0" style:apply-style-name="Nonnegative"/>
              </number:currency-style>
              <number:currency-style style:name="Nonnegative" number:language="en" number:country="US">
                <number:currency-symbol number:language="en" number:country="CA">$</number:currency-symbol>
                <number:number number:decimal-places="2"/>
              </number:currency-style>
              <style:style style:name="Cell" style:family="table-cell" style:data-style-name="Negative"/>
            </office:automatic-styles>
            """, Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>"""));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("Conditional, colored or extended", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal("[$-409]\"(\"\"$\"0.00\")\"", Code(zip, Cell(zip)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AVolatilePartnerRequiresARetainedNegativeSection(bool useOnlyPositive)
    {
        using var source = SpreadsheetStyleTests.Package("""
            <office:styles>
              <number:number-style style:name="Nonnegative" style:volatile="true" number:language="en" number:country="US">
                <number:number number:decimal-places="2"/>
              </number:number-style>
              <number:number-style style:name="Negative" number:language="en" number:country="US">
                <number:text>(</number:text><number:number number:decimal-places="2"/><number:text>)</number:text>
                <style:map style:condition="value()&gt;=0" style:apply-style-name="Nonnegative"/>
              </number:number-style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <style:style style:name="Unused" style:family="table-cell" style:data-style-name="Negative"/>
              <style:style style:name="Cell" style:family="table-cell" style:data-style-name="Nonnegative"/>
            </office:automatic-styles>
            """, Table(useOnlyPositive
            ? """<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>"""
            : """<table:table-cell office:value-type="float" office:value="0"/>"""));
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, strict, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("volatile", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Null(error.Diagnostic.Sheet);
        Assert.Null(error.Diagnostic.Cell);
        Assert.Equal(0, budget.Current);
        source.Position = 0;
        sink.Diagnostics.Clear();
        using var lossy = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, warning);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read);
        Assert.Equal(useOnlyPositive ? "[$-409]0.00" : "General", Code(zip, Cell(zip)));
    }

    [Fact]
    public async Task DeferredSignColorRetainsWarningOrderBeforeAnUnsupportedFill()
    {
        using var source = SpreadsheetStyleTests.Package("", """
            <office:automatic-styles>
              <number:number-style style:name="Negative" number:language="en" number:country="US">
                <style:text-properties fo:color="#ff0000"/>
                <number:text>(</number:text><number:number number:decimal-places="2"/><number:text>)</number:text>
                <number:fill-character>ab</number:fill-character>
                <style:map style:condition="value()&gt;=0" style:apply-style-name="Nonnegative"/>
              </number:number-style>
              <number:number-style style:name="Nonnegative" number:language="en" number:country="US">
                <number:number number:decimal-places="2"/>
              </number:number-style>
              <style:style style:name="Cell" style:family="table-cell" style:data-style-name="Negative"/>
            </office:automatic-styles>
            """, Table("""<table:table-cell table:style-name="Cell" office:value-type="float" office:value="0"/>"""));
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, strict, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        const string unsupported = "Conditional, colored or extended number-format properties are not implemented.";
        Assert.Equal(unsupported, error.Diagnostic.Message);
        Assert.Equal(0, strict.Length);
        source.Position = 0;
        sink.Diagnostics.Clear();
        using var lossy = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(new[] { unsupported, "A number-format fill requires one spacing character in a worksheet picture. This fill is omitted.", unsupported },
            sink.Diagnostics.Select(diagnostic => diagnostic.Message));
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read);
        Assert.Equal("[$-409]\"(\"0.00\")\"", Code(zip, Cell(zip)));
    }

    [Theory]
    [InlineData("number-style", "<number:number number:decimal-places=\"4\" number:min-decimal-places=\"2\" number:grouping=\"true\"/>", "#,##0.00##")]
    [InlineData("number-style", "<number:number number:decimal-places=\"0\" number:min-integer-digits=\"4\" number:grouping=\"true\"/>", "#,0,000")]
    [InlineData("number-style", "<number:number number:decimal-places=\"2\" number:min-integer-digits=\"0\"/>", "#.00")]
    [InlineData("number-style", "<number:scientific-number number:decimal-places=\"3\" number:min-exponent-digits=\"2\" number:forced-exponent-sign=\"false\"/>", "0.000E-00")]
    [InlineData("percentage-style", "<number:number number:decimal-places=\"1\"/><number:text> %%</number:text>", "0.0\" \"%\"%\"")]
    [InlineData("time-style", "<number:hours number:style=\"long\"/><number:text>:</number:text><number:minutes number:style=\"long\"/><number:text>:</number:text><number:seconds number:style=\"long\" number:decimal-places=\"3\"/>", "hh\":\"mm\":\"ss.000")]
    [InlineData("text-style", "<number:text>pre;</number:text><number:text-content/><number:text>%post</number:text>", "\"pre;\"@\"%post\"")]
    [InlineData("number-style", "<number:number number:decimal-places=\"0\" number:display-factor=\"1000\"/>", "0,")]
    [InlineData("number-style", "<number:number number:decimal-places=\"4\" number:min-decimal-places=\"2\" number:display-factor=\" +1.000e6 \" number:grouping=\"true\"/><number:text> M</number:text>", "#,##0.00##,,\" M\"")]
    [InlineData("currency-style", "<number:currency-symbol>$</number:currency-symbol><number:number number:decimal-places=\"2\" number:display-factor=\"1000\"/>", "\"$\"0.00,")]
    [InlineData("percentage-style", "<number:number number:decimal-places=\"2\" number:display-factor=\"1000\"/><number:text>%</number:text>", "0.00,%")]
    [InlineData("number-style", "<number:scientific-number number:decimal-places=\"2\" number:exponent-interval=\"3\"/>", "[<>0]##0.00E+0;0.00E+0")]
    [InlineData("number-style", "<number:scientific-number number:decimal-places=\"0\" number:exponent-interval=\"2\" number:min-integer-digits=\"4\"/>", "\"00\"00E+0")]
    [InlineData("number-style", "<number:scientific-number number:decimal-places=\"2\" number:exponent-interval=\"4\" number:grouping=\"true\" number:forced-exponent-sign=\"false\"/>", "[<>0]#,##0.00E-0;0.00E-0")]
    [InlineData("number-style", "<number:text>unit; </number:text><number:scientific-number number:decimal-places=\"2\" number:exponent-interval=\"3\" number:min-integer-digits=\"0\"/>", "[<>0]\"unit; \"###.00E+0;\"unit; \"0.00E+0")]
    [InlineData("number-style", """<number:number number:decimal-places="0" number:min-integer-digits="7"><number:embedded-text number:position="4">-</number:embedded-text></number:number>""", """000"-"0000""")]
    [InlineData("number-style", """<number:number number:decimal-places="2" number:min-integer-digits="2"><number:embedded-text number:position="2">A;</number:embedded-text><number:embedded-text number:position="4">B</number:embedded-text><number:embedded-text number:position="2"> C</number:embedded-text></number:number>""", """#"B"##"A; C"00.00""")]
    [InlineData("number-style", """<number:number number:decimal-places="0" number:min-integer-digits="0"><number:embedded-text number:position="1">-</number:embedded-text></number:number>""", """#"-"#""")]
    [InlineData("number-style", """<number:number number:decimal-places="0"><number:embedded-text number:position="30"/></number:number>""", "0")]
    [InlineData("currency-style", """<number:currency-symbol>$</number:currency-symbol><number:number number:decimal-places="2" number:display-factor="1000"><number:embedded-text number:position="2">/</number:embedded-text></number:number>""", "\"$\"#\"/\"#0.00,")]
    [InlineData("percentage-style", """<number:number number:decimal-places="2" number:min-integer-digits="3"><number:embedded-text number:position="2">:</number:embedded-text></number:number><number:text>%</number:text>""", """0":"00.00%""")]
    [InlineData("number-style", """<number:number number:decimal-places="3" number:decimal-replacement=" "/>""", "0.???")]
    [InlineData("number-style", """<number:number number:decimal-places="3" number:min-decimal-places="1" number:decimal-replacement=" "/>""", "0.0??")]
    [InlineData("number-style", """<number:number number:decimal-places="3" number:min-decimal-places="1" number:decimal-replacement=""/>""", "0.0##")]
    [InlineData("number-style", """<number:number number:decimal-places="0" number:decimal-replacement="-"/>""", "0")]
    public async Task NumberFormatTokensCompileWithoutChangingCachedValues(string family, string fields, string expected)
    {
        var definitions = "<office:automatic-styles><number:" + family + " style:name=\"N\">" + fields + "</number:" + family
            + "><style:style style:name=\"Cell\" style:family=\"table-cell\" style:data-style-name=\"N\"/></office:automatic-styles>";
        var cell = family == "text-style" ? "<table:table-cell table:style-name=\"Cell\" office:value-type=\"string\"><text:p>value</text:p></table:table-cell>"
            : "<table:table-cell table:style-name=\"Cell\" office:value-type=\"float\" office:value=\"1234.567890123456789\"/>";
        await WithOutput("", definitions, Table(cell), zip =>
        {
            var result = Cell(zip);
            Assert.Equal(expected, Code(zip, result));
            if (family != "text-style") { Assert.Equal("1234.567890123456789", result.Element(Main + "v")?.Value); }
        });
    }

    [Theory]
    [InlineData(0, "1e126", 42, false)]
    [InlineData(2, "1e129", 43, false)]
    [InlineData(2, "1e132", 44, true)]
    [InlineData(30, "1e156", 52, false)]
    public async Task ScalingLimitsUseThePicturePrecision(int decimals, string factor, int count, bool percentage)
    {
        var family = percentage ? "percentage-style" : "number-style";
        var fields = $"<number:number number:decimal-places=\"{decimals}\" number:display-factor=\"{factor}\"/>";
        if (percentage) { fields += "<number:text>%</number:text>"; }
        var expected = "0" + (decimals == 0 ? "" : "." + new string('0', decimals))
            + new string(',', count) + (percentage ? "%" : "");
        await NumberFormatTokensCompileWithoutChangingCachedValues(family, fields, expected);
    }

    [Theory]
    [InlineData("", "1e3")]
    [InlineData(" number:decimal-places=\"0\"", "1e129")]
    [InlineData(" number:decimal-places=\"2\"", "1e132")]
    [InlineData(" number:decimal-places=\"2\"", "10")]
    public async Task UnsupportedDisplayFactorsRequireLossPermission(string places, string factor)
    {
        var definitions = "<office:automatic-styles><number:number-style style:name=\"N\"><number:number"
            + places + " number:display-factor=\"" + factor + "\"/></number:number-style></office:automatic-styles>";
        using var input = SpreadsheetStyleTests.Package("", definitions, Table(""));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" number:position=\"1.5\"")]
    public async Task EmbeddedNumberLiteralsRequireAnIntegerPosition(string attribute)
    {
        var definitions = "<office:automatic-styles><number:number-style style:name=\"N\"><number:number number:decimal-places=\"0\"><number:embedded-text"
            + attribute + ">unit</number:embedded-text></number:number></number:number-style></office:automatic-styles>";
        using var input = SpreadsheetStyleTests.Package("", definitions, Table(""));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task AZeroExponentIntervalIsInvalid()
    {
        using var input = SpreadsheetStyleTests.Package("", """
            <office:automatic-styles><number:number-style style:name="N"><number:scientific-number number:decimal-places="2" number:exponent-interval="0"/></number:number-style></office:automatic-styles>
            """, Table(""));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task LongEngineeringPicturesDiagnoseAnUnrepresentableZeroSection()
    {
        var definitions = "<office:automatic-styles><number:number-style style:name=\"N\"><number:text>"
            + new string('x', 140) + """
            </number:text><number:scientific-number number:decimal-places="2" number:exponent-interval="3"/></number:number-style></office:automatic-styles>
            """;
        using var input = SpreadsheetStyleTests.Package("", definitions, Table(""));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task ElapsedTimeFieldsAndMonthMinuteContextsStayDistinct()
    {
        await WithOutput("", """
            <office:automatic-styles>
            <number:time-style style:name="Elapsed" number:truncate-on-overflow="false"><number:hours number:style="long"/><number:text>:</number:text><number:minutes number:style="long"/></number:time-style>
            <number:date-style style:name="Stamp" number:format-source="fixed"><number:year number:style="long"/><number:text>-</number:text><number:month number:style="long"/><number:text>-</number:text><number:day number:style="long"/><number:text> </number:text><number:hours number:style="long"/><number:text>:</number:text><number:minutes number:style="long"/></number:date-style>
            <style:style style:name="Time" style:family="table-cell" style:data-style-name="Elapsed"/>
            <style:style style:name="Date" style:family="table-cell" style:data-style-name="Stamp"/>
            </office:automatic-styles>
            """, Table("""
            <table:table-cell table:style-name="Time" office:value-type="time" office:time-value="PT36H"/>
            <table:table-cell table:style-name="Date" office:value-type="date" office:date-value="2024-02-29T12:30:00"/>
            """), zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal("[hh]\":\"mm", Code(zip, cells[0]));
            Assert.Equal("yyyy\"-\"mm\"-\"dd\" \"hh\":\"mm", Code(zip, cells[1]));
            Assert.Equal("1.5", cells[0].Element(Main + "v")?.Value);
        });
    }

    [Fact]
    public async Task InheritedNumberReferencesRetainTheirOriginatingDocumentScope()
    {
        await WithOutput("""
            <office:styles><number:number-style style:name="N"><number:number number:decimal-places="1"/></number:number-style>
            <style:style style:name="Parent" style:family="table-cell" style:data-style-name="N"/></office:styles>
            """, """
            <office:automatic-styles><number:number-style style:name="N"><number:number number:decimal-places="3"/></number:number-style>
            <style:style style:name="Inherited" style:family="table-cell" style:parent-style-name="Parent"/>
            <style:style style:name="Local" style:family="table-cell" style:parent-style-name="Parent" style:data-style-name="N"/>
            </office:automatic-styles>
            """, Table("""
            <table:table-cell table:style-name="Inherited" office:value-type="float" office:value="42"/>
            <table:table-cell table:style-name="Local" office:value-type="float" office:value="42"/>
            """), zip => Assert.Equal(new[] { "0.0", "0.000" }, Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").Select(c => Code(zip, c))));
    }

    [Theory]
    [InlineData("date", "office:date-value=\"1900-02-29\"", ConversionFailure.InvalidInput)]
    [InlineData("date", "office:date-value=\"2024-02-30\"", ConversionFailure.InvalidInput)]
    [InlineData("date", "office:date-value=\"1899-12-31\"", ConversionFailure.UnsupportedInput)]
    [InlineData("date", "office:date-value=\"10000-01-01\"", ConversionFailure.UnsupportedInput)]
    [InlineData("date", "office:date-value=\"9999-12-31T23:59:59.9999999\"", ConversionFailure.UnsupportedInput)]
    [InlineData("date", "office:date-value=\"2024-02-29T12:00:00Z\"", ConversionFailure.UnsupportedContent)]
    [InlineData("date", "office:date-value=\"2024-02-29T12:00:00+02:00\"", ConversionFailure.UnsupportedContent)]
    [InlineData("time", "office:time-value=\"-PT1H\"", ConversionFailure.UnsupportedInput)]
    [InlineData("time", "office:time-value=\"P1M\"", ConversionFailure.UnsupportedContent)]
    [InlineData("time", "office:time-value=\"PT1M1H\"", ConversionFailure.InvalidInput)]
    [InlineData("time", "office:time-value=\"P1DT\"", ConversionFailure.InvalidInput)]
    [InlineData("time", "office:time-value=\"PT0.12345678S\"", ConversionFailure.UnsupportedInput)]
    [InlineData("currency", "office:value=\"42\"", ConversionFailure.InvalidInput)]
    [InlineData("currency", "office:value=\"42\" office:currency=\"eur\"", ConversionFailure.InvalidInput)]
    [InlineData("percentage", "office:value=\"NaN\"", ConversionFailure.UnsupportedInput)]
    public async Task InvalidAndUnmappedScalarsFailInBothPolicies(string type, string attributes, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetStyleTests.Package("", "", Table("<table:table-cell office:value-type=\"" + type + "\" " + attributes + "/>"));
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget,
                new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(failure, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("<number:minutes/>")]
    [InlineData("<number:hours/><number:month/>")]
    public async Task AmbiguousMonthMinuteFieldsAreDiagnosed(string fields)
    {
        using var input = SpreadsheetStyleTests.Package("", "<office:automatic-styles><number:date-style style:name=\"N\">" + fields + "</number:date-style></office:automatic-styles>", Table(""));
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ExactTemporalSourceRecordsSurviveNativeFloatingPointAndFormatLimits()
    {
        await WithOutput("", "", Table("""
            <table:table-cell office:value-type="date" office:date-value="2024-02-29T12:00:00.1234567000"/>
            <table:table-cell office:value-type="time" office:time-value="PT1.12500000S"/>
            """), zip =>
        {
            var records = Read(zip, "xl/worksheets/sheet1.xml").Descendants(SourceData + "scalar").ToArray();
            Assert.Equal("2024-02-29T12:00:00.1234567", records[0].Attribute(Office + "date-value")?.Value);
            Assert.Equal("PT1.125S", records[1].Attribute(Office + "time-value")?.Value);
        });
    }

    [Fact]
    public async Task RepresentableClockFractionBeforeThe1900GapKeepsItsCalendarDay()
    {
        await WithOutput("", "", Table("<table:table-cell office:value-type=\"date\" office:date-value=\"1900-02-28T23:59:59.9999999\"/>"), zip =>
        {
            var cell = Cell(zip);
            Assert.Equal(59, Math.Floor(double.Parse(cell.Element(Main + "v")?.Value ?? "", CultureInfo.InvariantCulture)));
            Assert.Equal("1900-02-28T23:59:59.9999999", cell.Descendants(SourceData + "scalar").Single().Attribute(Office + "date-value")?.Value);
        });
    }

    [Theory]
    [InlineData("60", "date-style", "<number:year/>")]
    [InlineData("2958466", "date-style", "<number:year/>")]
    [InlineData("-0.5", "time-style", "<number:hours/>")]
    public async Task NumericCalendarAndTimeFormatsRejectUnrepresentableValues(string value, string family, string fields)
    {
        using var input = SpreadsheetStyleTests.Package("", "<office:automatic-styles><number:" + family + " style:name=\"N\">" + fields + "</number:"
            + family + "><style:style style:name=\"S\" style:family=\"table-cell\" style:data-style-name=\"N\"/></office:automatic-styles>",
            Table("<table:table-cell table:style-name=\"S\" office:value-type=\"float\" office:value=\"" + value + "\"/>"));
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task SharedPicturesAndUnusedDefinitionsDoNotUseCustomFormatSlots()
    {
        const int capacity = 200;
        var definitions = CustomNumberStyles(capacity + 1, """
            <number:number-style style:name="Shared"><number:number number:min-integer-digits="1" number:decimal-places="2"/><number:text> ID1</number:text></number:number-style>
            <style:style style:name="Bold" style:family="table-cell" style:data-style-name="Shared">
              <style:text-properties fo:font-weight="bold"/>
            </style:style>
            """);
        await WithOutput("", definitions, Table(CustomNumberCells(capacity) + """
            <table:table-cell office:value-type="float" office:value="2.5" table:style-name="Bold"/>
            <table:table-cell office:value-type="float" office:value="3.75"/>
            """), zip =>
        {
            var expected = Enumerable.Range(1, capacity).Select(i => $"0.00\" ID{i}\"").ToArray();
            var codes = Read(zip, "xl/styles.xml").Descendants(Main + "numFmt");
            Assert.Equal(expected, codes.Select(code => code.Attribute("formatCode")?.Value));
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal(capacity + 2, cells.Length);
            Assert.Equal(expected[0], Code(zip, cells[0]));
            Assert.Equal(expected[^1], Code(zip, cells[capacity - 1]));
            Assert.Equal(expected[0], Code(zip, cells[capacity]));
            Assert.NotEqual(cells[0].Attribute("s")?.Value, cells[capacity].Attribute("s")?.Value);
            Assert.Equal("2.5", cells[capacity].Element(Main + "v")?.Value);
            Assert.Equal("General", Code(zip, cells[^1]));
        });
    }

    [Theory]
    [InlineData(UnsupportedContentHandling.Strict)]
    [InlineData(UnsupportedContentHandling.AllowLossy)]
    public async Task DistinctCustomFormatLimitIsWorkbookWide(UnsupportedContentHandling policy)
    {
        using var input = SpreadsheetStyleTests.Package("", CustomNumberStyles(201, ""), Table(CustomNumberCells(200)) + """
            <table:table table:name="Other"><table:table-row>
              <table:table-cell office:value-type="float" office:value="1.25" table:style-name="C201"/>
            </table:table-row></table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
        Assert.Equal(0, budget.Current);
    }

    private static string CustomNumberStyles(int count, string extraStyles)
    {
        var styles = string.Concat(Enumerable.Range(1, count).Select(i => $"""
            <number:number-style style:name="N{i}"><number:number number:min-integer-digits="1" number:decimal-places="2"/><number:text> ID{i}</number:text></number:number-style>
            <style:style style:name="C{i}" style:family="table-cell" style:data-style-name="N{i}"/>
            """));
        return "<office:automatic-styles>" + styles + extraStyles + "</office:automatic-styles>";
    }

    private static string CustomNumberCells(int count) => string.Concat(Enumerable.Range(1, count).Select(i =>
        $"""<table:table-cell office:value-type="float" office:value="1.25" table:style-name="C{i}"/>"""));

    private static string Table(string cells) => "<table:table table:name=\"Formats\"><table:table-row>" + cells + "</table:table-row></table:table>";
    private static XDocument Read(ZipArchive zip, string name) => SpreadsheetConversionTests.ReadXml(zip, name);
    private static XElement Cell(ZipArchive zip) => Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c"));
    private static string Code(ZipArchive zip, XElement cell) => Code(Read(zip, "xl/styles.xml"), cell);

    private static string Code(XDocument styles, XElement cell)
    {
        var format = styles.Descendants(Main + "cellXfs").Single().Elements().ElementAt((int?)cell.Attribute("s") ?? 0);
        var id = (int?)format.Attribute("numFmtId") ?? 0;
        return id == 0 ? "General" : styles.Descendants(Main + "numFmt").Single(f => (int?)f.Attribute("numFmtId") == id).Attribute("formatCode")?.Value ?? throw new InvalidDataException();
    }
    private static async Task WithOutput(string named, string automatic, string tables, Action<ZipArchive> verify)
    {
        using var input = SpreadsheetStyleTests.Package(named, automatic, tables);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true)) { verify(zip); }
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-number-formats-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            Assert.Empty(TargetValidation.Validate(path));
        }
        finally { File.Delete(path); }
    }
}

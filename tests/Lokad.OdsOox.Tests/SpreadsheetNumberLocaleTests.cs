using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetNumberLocaleFixture() : SemanticFeatureFixture("number-locales.ods.xml", "features/number-locales-expectations.json",
    ["en-US-content", "en-US-locales", "en-US-fractions", "en-GB-content", "en-GB-locales", "en-GB-fractions",
     "fr-FR-content", "fr-FR-locales", "fr-FR-fractions", "de-DE-content", "de-DE-locales", "de-DE-fractions"]) { }

public sealed class RegionalFormatsFixture() : SemanticFeatureFixture("regional-formats.ods.xml",
    "features/regional-formats-expectations.json", ["content", "locales", "fractions"]) { }

public sealed class SpanishFormatsFixture() : SemanticFeatureFixture("spanish-formats.ods.xml",
    "features/spanish-formats-expectations.json", ["content", "locales", "fractions"]) { }

public sealed class TaggedFormatsFixture() : SemanticFeatureFixture("tagged-formats.ods.xml",
    "features/tagged-formats-expectations.json", ["content", "locales"]) { }

public sealed class SpreadsheetTaggedFormatTests(TaggedFormatsFixture fixture) : IClassFixture<TaggedFormatsFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XName FormatCode16 = XName.Get("formatCode16", "http://schemas.microsoft.com/office/spreadsheetml/2015/02/main");

    [Fact]
    public Task CurrencySymbolLocaleLeavesTheLiteralAndParentLocaleIntact() => fixture.WithCopyAsync((path, _) =>
    {
        using var zip = ZipFile.OpenRead(path);
        Assert.Contains(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "numFmt"),
            node => (string?)node.Attribute("formatCode") == "[$-580A]\"US$\"\" \"#,##0.00");
    });

    [Fact]
    public Task ASerbianScriptSwapFailsOnlyTheLocaleIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml";
            var styles = SpreadsheetConversionTests.ReadXml(zip, part);
            var format = styles.Descendants(S + "numFmt").Single(node =>
                ((string?)node.Attribute("formatCode"))?.StartsWith("[$-281A]", StringComparison.Ordinal) == true);
            var code = (string?)format.Attribute("formatCode") ?? "";
            format.SetAttributeValue("formatCode", code.Replace("[$-281A]", "[$-241A]", StringComparison.Ordinal));
            zip.GetEntry(part)?.Delete();
            using var output = zip.CreateEntry(part).Open();
            styles.Save(output);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Single(ContentExpectations.Check(path, expected, "locales"));
    });

    [Theory]
    [InlineData("sr-Cyrl-RS", """number:language="SR" number:script="cYRL" number:country="rs" """)]
    [InlineData("zh-hANS-CN", """number:language="zh" number:country="CN" """)]
    [InlineData("ZH-HANT-hk", """number:language="zh" number:script="Hant" number:country="HK" """)]
    [InlineData("zh-Hant-MO", """number:language="zh" number:country="MO" """)]
    [InlineData("zh-Hans-SG", """number:language="zh" number:country="SG" """)]
    [InlineData("bs-Cyrl-BA", """number:language="bs" number:script="Cyrl" number:country="BA" """)]
    [InlineData(" \t en-GB ", """number:language="en" number:country="GB" """)]
    [InlineData("eN-kE", """number:language="en" number:country="KE" """)]
    [InlineData("CA-ad", """number:language="Ca" number:country="ad" """)]
    public async Task EquivalentLocaleSyntaxProducesIdenticalWorkbooks(string tag, string components)
    {
        using var tagged = NumberWithLocale($"""number:rfc-language-tag="{tag}" """, false);
        using var legacy = NumberWithLocale(components, false);
        using var taggedOutput = await SpreadsheetFormulaTests.Convert(tagged);
        using var legacyOutput = await SpreadsheetFormulaTests.Convert(legacy);
        Assert.Equal(legacyOutput.ToArray(), taggedOutput.ToArray());
    }

    [Theory]
    [InlineData("NZ", "1409")]
    [InlineData("IE", "1809")]
    [InlineData("ZA", "1C09")]
    [InlineData("JM", "2009")]
    [InlineData("BZ", "2809")]
    [InlineData("TT", "2C09")]
    [InlineData("ZW", "3009")]
    [InlineData("PH", "3409")]
    [InlineData("HK", "3C09")]
    [InlineData("IN", "4009")]
    [InlineData("MY", "4409")]
    public Task EnglishRegionsKeepDistinctNumberFormatLocales(string region, string lcid)
        => CheckNumberFormatLocale("en", region, lcid);

    [Theory]
    [InlineData("ca", "403")]
    [InlineData("eu", "42D")]
    [InlineData("gl", "456")]
    public Task IberianLanguagesKeepDistinctNumberFormatLocales(string language, string lcid)
        => CheckNumberFormatLocale(language, "ES", lcid);

    [Fact]
    public async Task ValencianTagTakesPrecedenceOverSplitLocale()
    {
        using var source = NumberWithLocale(
            """number:rfc-language-tag=" CA-eS-VaLeNcIa " number:language="ca" number:country="ES" """, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        CheckSimpleNumberFormat(output, "803");
    }

    [Theory]
    [InlineData("""number:language="hy" number:country="AM" """, "42B")]
    [InlineData("""number:rfc-language-tag="ka-GE" """, "437")]
    [InlineData("""number:language="az" number:country="AZ" """, "42C")]
    [InlineData("""number:language="az" number:script="lAtN" number:country="AZ" """, "42C")]
    [InlineData("""number:rfc-language-tag="az-Cyrl-AZ" number:language="az" number:script="Latn" number:country="AZ" """, "82C")]
    public async Task CaucasusNumberFormatsKeepFixedLocaleIds(string locale, string lcid)
    {
        using var source = NumberWithLocale(locale, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        CheckSimpleNumberFormat(output, lcid);
    }

    [Theory]
    [InlineData("en-029", "2409")]
    [InlineData("en-AE", "4C09")]
    [InlineData("en-SG", "4809")]
    [InlineData("as-IN", "44D")]
    [InlineData("fil-PH", "464")]
    [InlineData("gsw-FR", "484")]
    [InlineData("mn-Mong-MN", "C50")]
    [InlineData("ms-BN", "83E")]
    [InlineData("si-LK", "45B")]
    [InlineData("ta-LK", "849")]
    public async Task RegionalNumberFormatTagsKeepFixedLocaleIds(string tag, string lcid)
    {
        using var source = NumberWithLocale($"""number:rfc-language-tag="{tag}" """, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        CheckSimpleNumberFormat(output, lcid);
    }

    [Theory]
    [InlineData("bn", "BD", "845")]
    [InlineData("bn", "IN", "445")]
    [InlineData("gu", "IN", "447")]
    [InlineData("hi", "IN", "439")]
    [InlineData("id", "ID", "421")]
    [InlineData("km", "KH", "453")]
    [InlineData("kn", "IN", "44B")]
    [InlineData("lo", "LA", "454")]
    [InlineData("ml", "IN", "44C")]
    [InlineData("mr", "IN", "44E")]
    [InlineData("ms", "MY", "43E")]
    [InlineData("my", "MM", "455")]
    [InlineData("ne", "NP", "461")]
    [InlineData("or", "IN", "448")]
    [InlineData("pa", "IN", "446")]
    [InlineData("ta", "IN", "449")]
    [InlineData("te", "IN", "44A")]
    [InlineData("ur", "PK", "420")]
    [InlineData("vi", "VN", "42A")]
    public Task SouthAndSoutheastAsianNumberFormatLocalesKeepTheirIdentity(string language, string region, string lcid)
        => CheckNumberFormatLocale(language, region, lcid);

    [Theory]
    [InlineData("""number:transliteration-format="1" """, "455")]
    [InlineData("""number:transliteration-format="၁" """, "10010455")]
    [InlineData("""number:transliteration-format="၁" number:transliteration-language="my" number:transliteration-country="MM" number:transliteration-style="short" """, "10010455")]
    public async Task MyanmarNumberStylesPreserveTheExplicitDigitSystem(string attributes, string lcid)
    {
        using var source = NumberWithLocale("""number:rfc-language-tag="my-MM" """ + attributes, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        CheckSimpleNumberFormat(output, lcid);
    }

    [Theory]
    [InlineData("""number:transliteration-format="1" """, "429")]
    [InlineData("""number:transliteration-format="۱" """, "3010429")]
    [InlineData("""number:transliteration-format="۱" number:transliteration-language="fa" number:transliteration-country="IR" number:transliteration-style="short" """, "3010429")]
    public async Task PersianNumberStylesPreserveTheExplicitDigitSystem(string attributes, string lcid)
    {
        using var source = NumberWithLocale("""number:rfc-language-tag="fa-IR" """ + attributes, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        CheckSimpleNumberFormat(output, lcid);
    }

    [Theory]
    [InlineData("time", """
        <number:hours number:style="long"/><number:text>:</number:text>
        <number:minutes number:style="long"/><number:text>:</number:text><number:seconds number:style="long"/>
        """, """[$-1D000411]hh":"mm":"ss""")]
    [InlineData("date", """
        <number:year number:style="long"/><number:text>-</number:text>
        <number:month number:style="long"/><number:text>-</number:text><number:day number:style="long"/>
        """, """[$-1D000411]yyyy"-"mm"-"dd""")]
    [InlineData("date", """
        <number:era number:calendar="gengou" number:style="long"/><number:year number:calendar="gengou"/>
        <number:text>/</number:text><number:month number:calendar="gengou" number:style="long"/>
        <number:text>/</number:text><number:day number:calendar="gengou" number:style="long"/>
        """, """[$-1D030411]ggge"/"mm"/"dd""")]
    public async Task JapaneseDateAndClockPicturesKeepFullwidthDigits(string family, string fields, string formatCode)
    {
        using var source = JapaneseFullwidthPicture(family, fields);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal(formatCode, (string?)Assert.Single(
            SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "numFmt")).Attribute("formatCode"));
        Assert.Equal("1234.5678", Assert.Single(
            SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v")).Value);
    }

    [Theory]
    [InlineData("number", """
        <number:number number:min-integer-digits="1" number:decimal-places="2" number:grouping="true"/>
        """, "[$-411]#,##0.00")]
    [InlineData("date", """
        <number:era number:calendar="gengou" number:style="long"/><number:year number:calendar="gengou"/>
        <number:text>/</number:text><number:month number:style="long"/>
        <number:text>/</number:text><number:day number:style="long"/>
        """, """[$-411]ggge"/"mm"/"dd""")]
    public async Task OtherJapaneseFullwidthPicturesRequireDiagnosedLoss(string family, string fields, string fallback)
    {
        await VerifyFallback(family, fields, fallback);
        if (family == "date")
        {
            await VerifyFallback("date", """
                <number:year number:style="long"/><number:text>-</number:text>
                <number:month number:calendar="gengou" number:style="long"/><number:text>-</number:text>
                <number:day number:calendar="gengou" number:style="long"/>
                """, """[$-411]yyyy"-"mm"-"dd""");
        }

        static async Task VerifyFallback(string family, string fields, string fallback)
        {
            using var input = JapaneseFullwidthPicture(family, fields);
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);

            input.Position = 0;
            sink.Diagnostics.Clear();
            await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            Assert.Equal(fallback, (string?)Assert.Single(
                SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "numFmt")).Attribute("formatCode"));
            Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("""
        <number:year number:style="long"/><number:text>年</number:text>
        <number:month number:style="long"/><number:text>月</number:text>
        <number:day number:style="long"/><number:text>日</number:text>
        """, """[$-1D000411]yyyy\年mm\月dd\日""", true)]
    [InlineData("""
        <number:year number:style="long"/><number:text>年</number:text>
        <number:month/><number:text>月</number:text><number:day/><number:text>日</number:text>
        """, """[$-1D000411]yyyy\年m\月d\日""", true)]
    [InlineData("""
        <number:era number:calendar="gengou" number:style="long"/><number:year number:calendar="gengou"/>
        <number:text>年</number:text><number:month number:calendar="gengou" number:style="long"/>
        <number:text>月</number:text><number:day number:calendar="gengou" number:style="long"/><number:text>日</number:text>
        """, """[$-1D030411]ggge\年mm\月dd\日""", true)]
    [InlineData("""
        <number:year number:calendar="gregorian" number:style="long"/><number:text>年</number:text>
        <number:month number:calendar="gengou" number:style="long"/><number:text>月</number:text>
        <number:day number:calendar="gengou" number:style="long"/><number:text>日</number:text>
        """, "[$-411]yyyy\"年\"mm\"月\"dd\"日\"", false)]
    [InlineData("""
        <number:era number:calendar="gengou" number:style="long"/><number:year number:calendar="gengou"/>
        <number:text>年</number:text><number:month number:style="long"/>
        <number:text>月</number:text><number:day number:style="long"/><number:text>日</number:text>
        """, "[$-411]ggge\"年\"mm\"月\"dd\"日\"", false)]
    [InlineData("""
        <number:year number:style="long"/><number:text>年</number:text>
        <number:month/><number:text>月</number:text><number:day/><number:text>日（</number:text>
        <number:day-of-week/><number:text>）</number:text>
        """, """[$-1D000411]yyyy\年m\月d"日（"ddd\）""", true)]
    [InlineData("""
        <number:year number:style="long"/><number:text>年</number:text>
        <number:month number:style="long"/><number:text>月</number:text>
        <number:day number:style="long"/><number:text>日（</number:text>
        <number:day-of-week number:style="long"/><number:text>）</number:text>
        """, """[$-1D000411]yyyy\年mm\月dd"日（"dddd\）""", true)]
    [InlineData("""
        <number:year number:style="long"/><number:text>-</number:text>
        <number:month number:style="long"/><number:text>-</number:text>
        <number:day number:style="long"/><number:text> </number:text><number:day-of-week/>
        """, """[$-1D000411]yyyy\-mm\-dd\ ddd""", true)]
    [InlineData("""
        <number:era number:calendar="gengou" number:style="long"/><number:year number:calendar="gengou"/>
        <number:text>年</number:text><number:month number:calendar="gengou" number:style="long"/>
        <number:text>月</number:text><number:day number:calendar="gengou" number:style="long"/>
        <number:text>日（</number:text><number:day-of-week number:calendar="gengou"/><number:text>）</number:text>
        """, """[$-1D030411]ggge\年mm\月dd"日（"ddd\）""", true)]
    [InlineData("""
        <number:era number:calendar="gengou" number:style="long"/><number:year number:calendar="gengou"/>
        <number:text>年</number:text><number:month number:calendar="gengou" number:style="long"/>
        <number:text>月</number:text><number:day number:calendar="gengou" number:style="long"/>
        <number:text>日（</number:text><number:day-of-week number:calendar="gengou" number:style="long"/>
        <number:text>）</number:text>
        """, """[$-1D030411]ggge\年mm\月dd"日（"dddd\）""", true)]
    [InlineData("""
        <number:era number:calendar="gengou" number:style="long"/><number:year number:calendar="gengou"/>
        <number:text>年</number:text><number:month number:calendar="gengou" number:style="long"/>
        <number:text>月</number:text><number:day number:calendar="gengou" number:style="long"/>
        <number:text>日（</number:text><number:day-of-week number:calendar="gregorian"/><number:text>）</number:text>
        """, "[$-411]ggge\"年\"mm\"月\"dd\"日（\"ddd\"）\"", false)]
    public async Task JapaneseFullwidthDateLiteralsKeepTypedDatesInOneCalendar(string fields, string expected, bool qualified)
    {
        const string sheet = """
            <table:table table:name="Locale"><table:table-row>
              <table:table-cell table:style-name="Cell" office:value-type="date" office:date-value="2019-04-30"/>
              <table:table-cell table:style-name="Cell" office:value-type="date" office:date-value="2019-05-01" table:formula="of:=[.A1]+1"/>
            </table:table-row></table:table>
            """;
        using var source = JapaneseFullwidthPicture("date", fields, sheet);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!qualified)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output, new(qualified ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy),
            budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal(expected, (string?)Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml")
            .Descendants(S + "numFmt")).Attribute("formatCode"));
        var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").ToArray();
        Assert.Equal(new[] { "43585", "43586" }, cells.Select(c => (string?)c.Element(S + "v")));
        Assert.All(cells, cell => Assert.Equal("n", (string?)cell.Attribute("t")));
        Assert.Equal("A1+1", cells[1].Element(S + "f")?.Value);
        if (qualified) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream JapaneseFullwidthPicture(string family, string fields, string? content = null) => WithNumberDefinition($"""
        <number:{family}-style style:name="N" number:language="ja" number:country="JP"
          number:transliteration-format="１" number:transliteration-language="ja"
          number:transliteration-country="JP" number:transliteration-style="short">
          {fields}
        </number:{family}-style>
        """, content);

    [Theory]
    [InlineData("hi", "IN", "१", "IN", "gregorian", false, "4000439")]
    [InlineData("mr", "IN", "१", "IN", "gregorian", false, "400044E")]
    [InlineData("ne", "NP", "१", "NP", "gregorian", false, "4000461")]
    [InlineData("bn", "IN", "১", "IN", "gregorian", false, "5000445")]
    [InlineData("bn", "BD", "১", "BD", "gregorian", false, "5000845")]
    [InlineData("gu", "IN", "૧", "IN", "gregorian", false, "7000447")]
    [InlineData("hi", "IN", "१", "NP", "gregorian", false, null)]
    [InlineData("hi", "IN", "१", "IN", null, false, null)]
    [InlineData("hi", "IN", "१", "IN", "gregorian", true, null)]
    public Task IndicGregorianDateNumeralsRequireTheExactCalendarAndDateOnlyPicture(string language, string country,
        string digit, string transliterationCountry, string? monthCalendar, bool timestamp, string? selector)
    {
        const string clockFields = """
            <number:text> </number:text><number:hours number:style="long"/><number:text>:</number:text>
            <number:minutes number:style="long"/><number:text>:</number:text><number:seconds number:style="long" number:decimal-places="3"/>
            """;
        var monthAttribute = monthCalendar is null ? "" : $"number:calendar=\"{monthCalendar}\"";
        var fields = $"""
            <number:year number:calendar="gregorian" number:style="long"/><number:text>-</number:text>
            <number:month {monthAttribute} number:style="long"/><number:text>-</number:text>
            <number:day number:calendar="gregorian" number:style="long"/>
            {(timestamp ? clockFields : "")}
            """;
        const string westernDate = """[$-439]yyyy"-"mm"-"dd""";
        const string westernClock = "\" \"hh\":\"mm\":\"ss.000";
        var expected = selector is null ? westernDate + (timestamp ? westernClock : "") : $@"[$-{selector}]yyyy\-mm\-dd";
        return AssertNativeDigitGregorianDatePicture(language, country, digit, transliterationCountry, fields, expected, selector is not null, null, false);
    }

    [Theory]
    [InlineData("hi", "IN", "१", true, true, "gregorian", "/", """[$-4000439]dd\/mm\/yyyy""", true)]
    [InlineData("bn", "IN", "১", true, true, "gregorian", "/", """[$-5000445]dd\/mm\/yyyy""", true)]
    [InlineData("gu", "IN", "૧", false, false, "gregorian", "/", """[$-7000447]d\/m\/yyyy""", true)]
    [InlineData("bn", "BD", "১", false, false, "gregorian", "/", """[$-5000845]d\/m\/yyyy""", true)]
    [InlineData("hi", "IN", "१", true, true, null, "/", """[$-439]dd"/"mm"/"yyyy""", false)]
    [InlineData("gu", "IN", "૧", true, false, "gregorian", "/", """[$-447]dd"/"m"/"yyyy""", false)]
    [InlineData("hi", "IN", "१", true, true, "gregorian", ".", """[$-439]dd"."mm"."yyyy""", false)]
    [InlineData("mr", "IN", "१", true, true, "gregorian", "/", """[$-44E]dd"/"mm"/"yyyy""", false)]
    public Task IndicDayFirstDatesRequireQualifiedWidthsLocaleAndExplicitGregorianFields(string language, string country,
        string digit, bool paddedDay, bool paddedMonth, string? monthCalendar, string separator, string expected, bool qualified)
    {
        static string Width(bool padded) => padded ? "number:style=\"long\"" : "";
        var monthAttribute = monthCalendar is null ? "" : $"number:calendar=\"{monthCalendar}\"";
        var fields = $"""
            <number:day number:calendar="gregorian" {Width(paddedDay)}/><number:text>{separator}</number:text>
            <number:month {monthAttribute} {Width(paddedMonth)}/><number:text>{separator}</number:text>
            <number:year number:calendar="gregorian" number:style="long"/>
            """;
        return AssertNativeDigitGregorianDatePicture(language, country, digit, country, fields, expected, qualified, null, false);
    }

    [Theory]
    [InlineData("gu", "૧", false, true, "gregorian", true, """[$-7000447]d\ mmmm\ yyyy""")]
    [InlineData("gu", "૧", false, false, "gregorian", false, """[$-447]d" "mmm" "yyyy""")]
    [InlineData("gu", "૧", false, true, null, false, """[$-447]d" "mmmm" "yyyy""")]
    [InlineData("gu", "૧", true, true, "gregorian", false, """[$-447]dd" "mmmm" "yyyy""")]
    public Task GujaratiLongMonthNamesRequireTheExactGregorianPicture(string language, string digit, bool paddedDay,
        bool longMonth, string? monthCalendar, bool qualified, string expected)
        => AssertIndicLongMonthPicture(language, digit, paddedDay, longMonth, monthCalendar, expected, qualified,
            "Excel can spell Gregorian month names differently in this Gujarati date picture.", false);

    [Theory]
    [InlineData(false, "gregorian", true, """[$-7000447]d\ mmm\ yyyy""")]
    [InlineData(true, "gregorian", false, """[$-447]dd" "mmm" "yyyy""")]
    [InlineData(false, null, false, """[$-447]d" "mmm" "yyyy""")]
    public Task GujaratiAbbreviatedMonthNamesRequireTheExactNamedGregorianPicture(bool paddedDay,
        string? monthCalendar, bool qualified, string expected)
        => AssertIndicLongMonthPicture("gu", "૧", paddedDay, false, monthCalendar, expected, qualified,
            "Excel can spell Gregorian month names differently in this Gujarati date picture.", true);

    [Theory]
    [InlineData(false, true, "gregorian", true, """[$-4000439]d\ mmmm\ yyyy""")]
    [InlineData(false, false, "gregorian", false, """[$-439]d" "mmm" "yyyy""")]
    [InlineData(false, true, null, false, """[$-439]d" "mmmm" "yyyy""")]
    [InlineData(true, true, "gregorian", false, """[$-439]dd" "mmmm" "yyyy""")]
    public Task HindiLongMonthNamesRequireTheExactGregorianPicture(bool paddedDay, bool longMonth, string? monthCalendar,
        bool qualified, string expected)
        => AssertIndicLongMonthPicture("hi", "१", paddedDay, longMonth, monthCalendar, expected, qualified,
            "Excel can spell Gregorian month names differently in this Hindi date picture.", false);

    private static Task AssertIndicLongMonthPicture(string language, string digit, bool paddedDay, bool longMonth,
        string? monthCalendar, string expected, bool qualified, string monthNameLoss, bool named)
    {
        static string Width(bool padded) => padded ? "number:style=\"long\"" : "";
        var calendar = monthCalendar is null ? "" : $"number:calendar=\"{monthCalendar}\"";
        var fields = $"""
            <number:day number:calendar="gregorian" {Width(paddedDay)}/><number:text> </number:text>
            <number:month {calendar} {Width(longMonth)} number:textual="true"/><number:text> </number:text>
            <number:year number:calendar="gregorian" number:style="long"/>
            """;
        return AssertNativeDigitGregorianDatePicture(language, "IN", digit, "IN", fields, expected, qualified, qualified ? monthNameLoss : null, named);
    }

    private static async Task AssertNativeDigitGregorianDatePicture(string language, string country, string digit,
        string transliterationCountry, string fields, string expected, bool qualified, string? displayLoss, bool named)
    {
        const string sheet = """
            <table:table table:name="Locale"><table:table-row>
              <table:table-cell table:style-name="Cell" office:value-type="date" office:date-value="2024-02-28"/>
              <table:table-cell table:style-name="Cell" office:value-type="date" office:date-value="2024-02-29" table:formula="of:=[.A1]+1"/>
            </table:table-row></table:table>
            """;
        using var source = WithNumberDefinition($"""
            <number:date-style style:name="N" number:language="{language}" number:country="{country}"
              number:transliteration-format="{digit}" number:transliteration-language="{language}"
              number:transliteration-country="{transliterationCountry}" number:transliteration-style="short">
              {fields}
            </number:date-style>
            """, sheet, named);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var requiresLoss = !qualified || displayLoss is not null;
        if (requiresLoss)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            var diagnostic = Assert.Single(sink.Diagnostics);
            if (displayLoss is not null) { Assert.Equal(displayLoss, diagnostic.Message); }
            else { Assert.Contains("Western digits", diagnostic.Message, StringComparison.Ordinal); }
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output,
            new(requiresLoss ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict),
            budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        var format = Assert.Single(styles.Descendants(S + "numFmt"));
        Assert.Equal(expected, (string?)format.Attribute("formatCode"));
        var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").ToArray();
        var xfs = styles.Root!.Element(S + "cellXfs")!.Elements(S + "xf").ToArray();
        Assert.Equal(new[] { "45350", "45351" }, cells.Select(c => (string?)c.Element(S + "v")));
        Assert.All(cells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            Assert.Equal((string?)format.Attribute("numFmtId"), (string?)xfs[(int)cell.Attribute("s")!].Attribute("numFmtId"));
        });
        Assert.Equal("A1+1", cells[1].Element(S + "f")?.Value);
        if (displayLoss is not null) { Assert.Equal(displayLoss, Assert.Single(sink.Diagnostics).Message); }
        else if (!qualified) { Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
        else { Assert.Empty(sink.Diagnostics); }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false, 2, false, "IN", "", "[$-7000447]0.00")]
    [InlineData(true, 2, false, "IN", "", "[$-7000447]0.00%")]
    [InlineData(false, 2, true, "IN", "", "[$-447]#,##0.00")]
    [InlineData(false, 3, false, "IN", "", "[$-447]0.000")]
    [InlineData(true, 1, false, "IN", "", "[$-447]0.0%")]
    [InlineData(false, 2, false, "IN", "<number:text> કિગ્રા</number:text>", "[$-447]0.00\" કિગ્રા\"")]
    [InlineData(false, 2, false, "US", "", "[$-447]0.00")]
    public async Task GujaratiDecimalNumeralsRequireTheExactUngroupedTwoPlacePicture(bool percent, int places, bool grouping,
        string transliterationCountry, string suffix, string expected)
    {
        var family = percent ? "percentage" : "number";
        var valueType = percent ? "percentage" : "float";
        var isQualified = expected.StartsWith("[$-7000447]", StringComparison.Ordinal);
        using var source = WithNumberDefinition($"""
            <number:{family}-style style:name="N" number:language="gu" number:country="IN"
              number:transliteration-format="૧" number:transliteration-language="gu"
              number:transliteration-country="{transliterationCountry}" number:transliteration-style="short">
              <number:number number:decimal-places="{places}" number:grouping="{(grouping ? "true" : "false")}"/>
              {(percent ? "<number:text>%</number:text>" : suffix)}
            </number:{family}-style>
            """, $"""
            <table:table table:name="Locale"><table:table-row>
              <table:table-cell table:style-name="Cell" office:value-type="{valueType}" office:value="0.03125"/>
              <table:table-cell table:style-name="Cell" office:value-type="{valueType}" office:value="-0.000030517578125" table:formula="of:=[.A1]/(-1024)"/>
            </table:table-row></table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!isQualified)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output,
            new(isQualified ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        var format = Assert.Single(styles.Descendants(S + "numFmt"));
        Assert.Equal(expected, (string?)format.Attribute("formatCode"));
        var xfs = styles.Root!.Element(S + "cellXfs")!.Elements(S + "xf").ToArray();
        var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").ToArray();
        Assert.Equal(new[] { 0.03125, -0.000030517578125 }, cells.Select(cell => (double)cell.Element(S + "v")!));
        Assert.Equal("A1/(-1024)", cells[1].Element(S + "f")?.Value);
        Assert.All(cells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            Assert.Equal((string?)format.Attribute("numFmtId"), (string?)xfs[(int)cell.Attribute("s")!].Attribute("numFmtId"));
        });
        if (isQualified) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("gregorian", "TW", true)]
    [InlineData("ROC", "TW", false)]
    [InlineData("gregorian", "CN", false)]
    public async Task TaiwaneseFullwidthGregorianDatesRequireMatchingCalendarAndDigits(string monthCalendar,
        string transliterationCountry, bool qualified)
    {
        using var source = WithNumberDefinition($"""
            <number:date-style style:name="N" number:language="zh" number:country="TW"
              number:transliteration-format="１" number:transliteration-language="zh"
              number:transliteration-country="{transliterationCountry}" number:transliteration-style="short">
              <number:year number:calendar="gregorian" number:style="long"/><number:text>-</number:text>
              <number:month number:calendar="{monthCalendar}" number:style="long"/><number:text>-</number:text>
              <number:day number:calendar="gregorian" number:style="long"/>
            </number:date-style>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!qualified)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output, new(qualified ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy),
            budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        const string native = """[$-23000404]yyyy\-mm\-dd""";
        const string fallback = """[$-404]yyyy"-"mm"-"dd""";
        Assert.Equal(qualified ? native : fallback, (string?)Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "numFmt")).Attribute("formatCode"));
        Assert.Equal("1234.5678", Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v")).Value);
        if (qualified) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(true, true, "gregorian", "TW", true, """[$-23000404]yyyy\年mm\月dd\日""", true)]
    [InlineData(false, false, "gregorian", "TW", true, """[$-23000404]yyyy\年m\月d\日""", true)]
    [InlineData(true, true, "gregorian", "TW", false, """[$-23000404]yyyy\年mm\月dd\日""", true)]
    [InlineData(true, true, "ROC", "TW", true, "[$-404]yyyy\"年\"mm\"月\"dd\"日\"", false)]
    [InlineData(true, true, null, "TW", true, "[$-404]yyyy\"年\"mm\"月\"dd\"日\"", false)]
    [InlineData(true, true, "gregorian", "CN", true, "[$-404]yyyy\"年\"mm\"月\"dd\"日\"", false)]
    [InlineData(true, false, "gregorian", "TW", false, """[$-23000404]yyyy\年mm\月d\日""", true)]
    [InlineData(false, true, "gregorian", "TW", true, """[$-23000404]yyyy\年m\月dd\日""", true)]
    [InlineData(true, false, "ROC", "TW", true, "[$-404]yyyy\"年\"mm\"月\"d\"日\"", false)]
    public Task TaiwaneseFullwidthGregorianDateLiteralsKeepTypedDates(bool paddedMonth, bool paddedDay,
        string? monthCalendar, string transliterationCountry, bool named, string expected, bool qualified)
    {
        static string Width(bool padded) => padded ? "number:style=\"long\"" : "";
        var calendar = monthCalendar is null ? "" : $"number:calendar=\"{monthCalendar}\"";
        var fields = $"""
            <number:year number:calendar="gregorian" number:style="long"/><number:text>年</number:text>
            <number:month {calendar} {Width(paddedMonth)}/><number:text>月</number:text>
            <number:day number:calendar="gregorian" {Width(paddedDay)}/><number:text>日</number:text>
            """;
        return AssertNativeDigitGregorianDatePicture("zh", "TW", "１", transliterationCountry, fields, expected,
            qualified, null, named);
    }

    [Theory]
    [InlineData("ja", "JP", false, 3, true, """[$-1D000411]hh\:mm\:ss.000""", true)]
    [InlineData("zh", "TW", false, 3, true, """[$-23000404]hh\:mm\:ss.000""", true)]
    [InlineData("zh", "TW", true, 3, true, """[$-23000404]AM/PM\ hh\:mm\:ss.000""", true)]
    [InlineData("ja", "JP", true, 3, true, """[$-411]AM/PM" "hh":"mm":"ss.000""", false)]
    [InlineData("ja", "JP", false, 2, true, """[$-411]hh":"mm":"ss.00""", false)]
    [InlineData("zh", "TW", false, 3, false, """[$-404][hh]":"mm":"ss.000""", false)]
    [InlineData("ja", "JP", false, null, true, """[$-411]hh":"mm""", false)]
    public async Task FullwidthMillisecondWallClocksRequireTheExactPicture(string language, string country,
        bool meridiem, int? precision, bool truncate, string expected, bool qualified)
    {
        const string sheet = """
            <table:table table:name="Locale"><table:table-row>
              <table:table-cell table:style-name="Cell" office:value-type="time" office:time-value="PT00H00M42.1875S"/>
              <table:table-cell table:style-name="Cell" office:value-type="time" office:time-value="PT00H00M52.734375S"
                table:formula="of:=[.A1]+(0.0001220703125)"/>
            </table:table-row></table:table>
            """;
        const string period = """<number:am-pm/><number:text> </number:text>""";
        var seconds = precision is { } digits
            ? $"""<number:text>:</number:text><number:seconds number:style="long" number:decimal-places="{digits}"/>"""
            : "";
        using var source = WithNumberDefinition($"""
            <number:time-style style:name="N" number:language="{language}" number:country="{country}"
              number:truncate-on-overflow="{(truncate ? "true" : "false")}" number:transliteration-format="１"
              number:transliteration-language="{language}" number:transliteration-country="{country}" number:transliteration-style="short">
              {(meridiem ? period : "")}
              <number:hours number:style="long"/><number:text>:</number:text><number:minutes number:style="long"/>
              {seconds}
            </number:time-style>
            """, sheet);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!qualified)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output,
            new(qualified ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        var format = Assert.Single(styles.Descendants(S + "numFmt"));
        Assert.Equal(expected, (string?)format.Attribute("formatCode"));
        var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").ToArray();
        var xfs = styles.Root!.Element(S + "cellXfs")!.Elements(S + "xf").ToArray();
        Assert.Equal(new[] { "0.00048828125", "0.0006103515625" }, cells.Select(c => (string?)c.Element(S + "v")));
        Assert.All(cells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            Assert.Equal((string?)format.Attribute("numFmtId"), (string?)xfs[(int)cell.Attribute("s")!].Attribute("numFmtId"));
        });
        Assert.Equal("A1+(0.0001220703125)", cells[1].Element(S + "f")?.Value);
        if (qualified) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("before", "long", "true", "TW", """[$-23000404]AM/PM\ hh\:mm\:ss""", true)]
    [InlineData("none", "long", "1", "TW", """[$-23000404]hh\:mm\:ss""", true)]
    [InlineData("none", "long", "false", "TW", """[$-23000404][hh]\:mm\:ss""", false)]
    [InlineData("none", "short", "false", "TW", """[$-404][h]":"mm":"ss""", false)]
    [InlineData("none", "short", "true", "TW", """[$-404]h":"mm":"ss""", false)]
    [InlineData("after", "long", "true", "TW", """[$-404]hh":"mm":"ss" "AM/PM""", false)]
    [InlineData("before", "long", "true", "CN", """[$-404]AM/PM" "hh":"mm":"ss""", false)]
    public async Task TaiwaneseFullwidthClocksRequireTheQualifiedTimePicture(string meridiem, string hours,
        string truncate, string transliterationCountry, string expected, bool qualified)
    {
        const string period = "<number:am-pm/>";
        const string space = "<number:text> </number:text>";
        using var source = WithNumberDefinition($"""
            <number:time-style style:name="N" number:language="zh" number:country="TW"
              number:truncate-on-overflow="{truncate}" number:transliteration-format="１"
              number:transliteration-language="zh" number:transliteration-country="{transliterationCountry}"
              number:transliteration-style="short">
              {(meridiem == "before" ? period + space : "")}
              <number:hours number:style="{hours}"/><number:text>:</number:text>
              <number:minutes number:style="long"/><number:text>:</number:text><number:seconds number:style="long"/>
              {(meridiem == "after" ? space + period : "")}
            </number:time-style>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var expectedWarning = truncate == "false" && hours == "long"
            ? "Excel can display elapsed hours with Chinese numeral-unit characters in this Taiwanese fullwidth time picture."
            : "This numeral transliteration has no qualified mapping; Western digits are used.";
        if (!qualified)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            Assert.Equal(expectedWarning, Assert.Single(sink.Diagnostics).Message);
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output, new(qualified ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy),
            budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var format = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "numFmt"));
        Assert.Equal(expected, (string?)format.Attribute("formatCode"));
        var cell = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c"));
        Assert.Equal("n", (string?)cell.Attribute("t"));
        Assert.Equal("1234.5678", cell.Element(S + "v")?.Value);
        if (qualified) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Equal(expectedWarning, Assert.Single(sink.Diagnostics).Message); }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""number:rfc-language-tag="FR-dz" number:language="en" number:country="US" """, "fr-DZ", "40C")]
    [InlineData("""number:language="fr" number:country="DZ" """, "fr-DZ", "40C")]
    [InlineData("""number:language="sw" number:country="TZ" """, "sw-TZ", "441")]
    [InlineData("""number:rfc-language-tag="gsw-CH" """, "gsw-CH", "807")]
    [InlineData("""number:rfc-language-tag="EN-ke" """, "en-KE", "809")]
    [InlineData("""number:language="ca" number:country="AD" """, "ca-AD", "403")]
    public async Task NamedNumberFormatTagsCarryTheRegionalFallback(string attributes, string tag, string lcid)
    {
        using var source = NumberWithLocale(attributes, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        var number = Assert.Single(styles.Descendants(S + "numFmt"));
        XNamespace compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        var extensionPrefix = (string?)styles.Root?.Attribute(compatibility + "Ignorable");
        Assert.Equal("x16r2", extensionPrefix);
        Assert.Equal($"[$-{lcid}]0.00", (string?)number.Attribute("formatCode"));
        Assert.Equal($"[$-{tag}]0.00", (string?)number.Attribute(FormatCode16));
    }

    [Fact]
    public async Task NamedLocaleQualifiesBothEngineeringSectionsAndLeavesLiteralsUntouched()
    {
        using var source = WithNumberDefinition("""
            <number:number-style style:name="N" number:rfc-language-tag="fr-DZ">
              <number:text>[$-40C]</number:text>
              <number:scientific-number number:decimal-places="2" number:exponent-interval="3"/>
            </number:number-style>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var format = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "numFmt"));
        Assert.Equal("""[<>0][$-40C]"[$-40C]"##0.00E+0;[$-40C]"[$-40C]"0.00E+0""", (string?)format.Attribute("formatCode"));
        Assert.Equal("""[<>0][$-fr-DZ]"[$-40C]"##0.00E+0;[$-fr-DZ]"[$-40C]"0.00E+0""", (string?)format.Attribute(FormatCode16));
    }

    [Theory]
    [InlineData("fr-DZ", "40C")]
    [InlineData("en-KE", "809")]
    [InlineData("ca-AD", "403")]
    public async Task NamedLocaleNumberFormatIsRetainedInItsDifferentialStyle(string tag, string lcid)
    {
        var styles = $"""
            <office:styles>
              <number:number-style style:name="Picture" number:rfc-language-tag="{tag}">
                <number:number number:decimal-places="2"/>
              </number:number-style>
              <style:style style:name="Target" style:family="table-cell" style:data-style-name="Picture"/>
            </office:styles>
            """;
        var automatic = "<office:automatic-styles>" + SpreadsheetConditionalTests.Style("Guard",
            SpreadsheetConditionalTests.Map("cell-content()>0", "Target")) + "</office:automatic-styles>";
        var table = SpreadsheetConditionalTests.Table("<table:table-column/>", SpreadsheetConditionalTests.Row("",
            SpreadsheetConditionalTests.Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"12.5\"")));
        using var source = SpreadsheetStyleTests.Package(styles, automatic, table);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var native = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        var differential = Assert.Single(native.Descendants(S + "dxf")).Element(S + "numFmt");
        Assert.NotNull(differential);
        Assert.Equal($"[$-{lcid}]0.00", (string?)differential.Attribute("formatCode"));
        Assert.Equal($"[$-{tag}]0.00", (string?)differential.Attribute(FormatCode16));
    }

    [Theory]
    [InlineData("en-KE", "809", "KSh")]
    [InlineData("ca-AD", "403", "€")]
    public async Task NamedCurrencyFormatCarriesTheExplicitSymbol(string tag, string lcid, string symbol)
    {
        using var source = WithNumberDefinition($"""
            <number:currency-style style:name="N" number:rfc-language-tag="{tag}">
              <number:currency-symbol number:rfc-language-tag="{tag}">{symbol}</number:currency-symbol>
              <number:text> </number:text><number:number number:decimal-places="2" number:grouping="true"/>
            </number:currency-style>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var number = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "numFmt"));
        Assert.Equal($"[$-{lcid}]\"{symbol}\"\" \"#,##0.00", (string?)number.Attribute("formatCode"));
        Assert.Equal($"[$-{tag}]\"{symbol}\"\" \"#,##0.00", (string?)number.Attribute(FormatCode16));
    }

    [Theory]
    [InlineData("BD", "BDT", "৳", "prefix", """[$-5000845]\৳#,##0.00""", true)]
    [InlineData("BD", "BDT", "৳", "suffix", "[$-5000845]#,##0.00\" ৳\"", true)]
    [InlineData("BD", "BDT", "৳", "spaced", """[$-845]"৳"" "#,##0.00""", false)]
    [InlineData("BD", "BDT", "৳", "literal", """[$-845]"৳"#,##0.00""", false)]
    [InlineData("IN", "INR", "₹", "prefix", """[$-445]"₹"#,##0.00""", false)]
    public async Task BengaliGroupedCurrencyPreservesOnlyTheQualifiedTakaPictures(string country, string currency,
        string symbol, string placement, string expected, bool qualified)
    {
        const string number = """
            <number:number number:decimal-places="2" number:min-decimal-places="2"
              number:min-integer-digits="1" number:grouping="true"/>
            """;
        const string space = "<number:text> </number:text>";
        var currencyField = $"""<number:currency-symbol number:language="bn" number:country="{country}">{symbol}</number:currency-symbol>""";
        var fields = placement switch
        {
            "prefix" => currencyField + number,
            "spaced" => currencyField + space + number,
            "literal" => $"<number:text>{symbol}</number:text>" + number,
            _ => number + space + currencyField
        };
        using var source = WithNumberDefinition($"""
            <number:currency-style style:name="N" number:language="bn" number:country="{country}"
              number:transliteration-format="১" number:transliteration-language="bn"
              number:transliteration-country="{country}" number:transliteration-style="short">
              {fields}
            </number:currency-style>
            """, $"""
            <table:table table:name="Amounts"><table:table-row>
              <table:table-cell table:style-name="Cell" office:value-type="currency" office:currency="{currency}" office:value="99999.875"/>
              <table:table-cell table:style-name="Cell" office:value-type="currency" office:currency="{currency}" office:value="100000"
                table:formula="of:=[.A1]+0.125"/>
            </table:table-row></table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!qualified)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, output.Length);
            Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            source.Position = 0;
            sink.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output,
            new(qualified ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy), budget, sink,
            CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        var format = Assert.Single(styles.Descendants(S + "numFmt"));
        Assert.Equal(expected, (string?)format.Attribute("formatCode"));
        var xfs = styles.Root!.Element(S + "cellXfs")!.Elements(S + "xf").ToArray();
        var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").ToArray();
        Assert.Equal(new[] { "99999.875", "100000" }, cells.Select(c => (string?)c.Element(S + "v")));
        Assert.All(cells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            Assert.Equal((string?)format.Attribute("numFmtId"), (string?)xfs[(int)cell.Attribute("s")!].Attribute("numFmtId"));
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
            var scalar = Assert.Single(cell.Descendants(XName.Get("scalar", "urn:lokad:odsoox:source-data:1")));
            Assert.Equal("currency", (string?)scalar.Attribute(office + "value-type"));
            Assert.Equal(currency, (string?)scalar.Attribute(office + "currency"));
        });
        Assert.Equal("A1+0.125", cells[1].Element(S + "f")?.Value);
        if (qualified) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Contains("Western digits", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
        Assert.Equal(0, budget.Current);
    }

    private static async Task CheckNumberFormatLocale(string language, string region, string lcid)
    {
        using var source = NumberWithLocale($"""number:rfc-language-tag="{language}-{region}" """, false);
        using var split = NumberWithLocale($"""number:language="{language}" number:country="{region}" """, false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var splitOutput = await SpreadsheetFormulaTests.Convert(split);
        Assert.Equal(output.ToArray(), splitOutput.ToArray());
        CheckSimpleNumberFormat(output, lcid);
    }

    private static void CheckSimpleNumberFormat(MemoryStream output, string lcid)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal($"[$-{lcid}]0.00", (string?)Assert.Single(
            SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "numFmt")).Attribute("formatCode"));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("sr__RS", true)]
    [InlineData("es--419", false)]
    public async Task InvalidLanguageTagSyntaxFailsEvenWithLossPermission(string tag, bool currencySymbol)
    {
        using var input = NumberWithLocale($"""number:rfc-language-tag="{tag}" """, currencySymbol);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("""number:rfc-language-tag="fr-FR-u-nu-arab" number:language="fr" number:country="FR" """)]
    [InlineData("""number:rfc-language-tag="es" """)]
    [InlineData("""number:rfc-language-tag="en-ID" """)]
    [InlineData("""number:language="zh" number:script="Hans" number:country="TW" """)]
    [InlineData("""number:language="sr" number:country="RS" """)]
    public async Task UnmappedLocaleIdentityRequiresDiagnosedLoss(string attributes)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using (var strict = NumberWithLocale(attributes, false))
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(strict, output,
                new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        }
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);

        output.SetLength(0);
        sink.Diagnostics.Clear();
        using var input = NumberWithLocale(attributes, false);
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal("[$-409]0.00", (string?)Assert.Single(
            SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "numFmt")).Attribute("formatCode"));
        Assert.Equal("1234.5678", Assert.Single(
            SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v")).Value);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false, """number:language="pt" number:country="AO" """, "0.00")]
    [InlineData(true, """number:rfc-language-tag="PT-ao" """, "0.00%")]
    public async Task AngolanPortugueseUngroupedPicturesKeepLiveNumericValues(bool percentage, string locale, string picture)
    {
        var family = percentage ? "percentage-style" : "number-style";
        var suffix = percentage ? "<number:text>%</number:text>" : "";
        var type = percentage ? "percentage" : "float";
        using var source = WithNumberDefinition($"""
            <number:{family} style:name="N" {locale}>
              <number:number number:decimal-places="2" number:min-decimal-places="2" number:min-integer-digits="1"/>
              {suffix}
            </number:{family}>
            """, $"""
            <table:table table:name="Angola"><table:table-row>
              <table:table-cell table:style-name="Cell" office:value-type="{type}" office:value="0.125"/>
              <table:table-cell table:style-name="Cell" office:value-type="{type}" office:value="-0.125"
                table:formula="of:=-[.A1]"/>
            </table:table-row></table:table>
            """, percentage);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        var format = Assert.Single(styles.Descendants(S + "numFmt"));
        Assert.Equal($"[$-816]{picture}", (string?)format.Attribute("formatCode"));
        Assert.Equal($"[$-pt-AO]{picture}", (string?)format.Attribute(FormatCode16));
        var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c").ToArray();
        Assert.Equal(new[] { "0.125", "-0.125" }, cells.Select(cell => (string?)cell.Element(S + "v")));
        Assert.Equal("-A1", cells[1].Element(S + "f")?.Value);
        var formats = Assert.Single(styles.Descendants(S + "cellXfs")).Elements(S + "xf").ToArray();
        Assert.All(cells, cell =>
        {
            Assert.Equal("n", (string?)cell.Attribute("t"));
            var index = (int?)cell.Attribute("s") ?? 0;
            Assert.Equal((string?)format.Attribute("numFmtId"), (string?)formats[index].Attribute("numFmtId"));
        });
    }

    [Theory]
    [InlineData("number-style", """<number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>""", "#,##0.00")]
    [InlineData("percentage-style", """<number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/><number:text>%</number:text>""", "#,##0.00%")]
    [InlineData("date-style", """<number:day-of-week number:style="long"/><number:text> </number:text><number:month number:textual="true" number:style="long"/>""", "dddd\" \"mmmm")]
    public async Task AngolanPortugueseGroupingAndDateNamesRetainDiagnosedFallback(string family, string fields, string picture)
    {
        using var source = WithNumberDefinition($"""
            <number:{family} style:name="N" number:rfc-language-tag="pt-AO">{fields}</number:{family}>
            """);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        const string diagnostic = "This number-format locale has no preservation mapping; en-US formatting is retained in lossy mode.";
        Assert.Equal(diagnostic, Assert.Single(sink.Diagnostics).Message);
        sink.Diagnostics.Clear();
        source.Position = 0;
        await SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(diagnostic, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var format = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "numFmt"));
        Assert.Equal("[$-409]" + picture, (string?)format.Attribute("formatCode"));
        Assert.Null(format.Attribute(FormatCode16));
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream NumberWithLocale(string attributes, bool currencySymbol)
    {
        var definition = currencySymbol
            ? $"""<number:currency-style style:name="N"><number:currency-symbol {attributes}>US$</number:currency-symbol><number:number number:decimal-places="2"/></number:currency-style>"""
            : $"""<number:number-style style:name="N" {attributes}><number:number number:decimal-places="2"/></number:number-style>""";
        return WithNumberDefinition(definition);
    }

    private static MemoryStream WithNumberDefinition(string definition, string? content = null)
        => WithNumberDefinition(definition, content, false);

    private static MemoryStream WithNumberDefinition(string definition, string? content, bool named)
    {
        var styles = $"""
            <office:automatic-styles>
              {(named ? "" : definition)}
              <style:style style:name="Cell" style:family="table-cell" style:data-style-name="N"/>
            </office:automatic-styles>
            """;
        const string table = """
            <table:table table:name="Locale"><table:table-row>
              <table:table-cell table:style-name="Cell" office:value-type="float" office:value="1234.5678"/>
            </table:table-row></table:table>
            """;
        return SpreadsheetStyleTests.Package(named ? $"<office:styles>{definition}</office:styles>" : "", styles, content ?? table);
    }
}

public sealed class SpreadsheetRegionalFormatTests(RegionalFormatsFixture fixture) : IClassFixture<RegionalFormatsFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("locales")]
    [InlineData("norwegian")]
    [InlineData("swedish")]
    [InlineData("chinese")]
    [InlineData("korean")]
    [InlineData("austrian")]
    [InlineData("canadian-french")]
    [InlineData("swiss-italian")]
    [InlineData("belgian-dutch")]
    [InlineData("bosnian-cyrillic")]
    [InlineData("fractions")]
    [InlineData("content")]
    public Task RegionalFormatAndValueChecksAreIndependent(string intent) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string sheet = "xl/worksheets/sheet1.xml";
            const string styles = "xl/styles.xml";
            var part = intent == "content" ? sheet : styles;
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            if (intent == "content")
            {
                var cell = document.Descendants(S + "c").Single(node => (string?)node.Attribute("r") == "D8");
                cell.SetElementValue(S + "v", "2.625");
            }
            else
            {
                var (source, replacement) = intent switch
                {
                    "norwegian" => ("[$-414]", "[$-814]"),
                    "swedish" => ("[$-81D]", "[$-41D]"),
                    "chinese" => ("[$-804]", "[$-404]"),
                    "korean" => ("[$-412]", "[$-411]"),
                    "austrian" => ("[$-C07]", "[$-407]"),
                    "canadian-french" => ("[$-C0C]", "[$-40C]"),
                    "swiss-italian" => ("[$-810]", "[$-410]"),
                    "belgian-dutch" => ("[$-813]", "[$-413]"),
                    "bosnian-cyrillic" => ("[$-201A]", "[$-141A]"),
                    _ => ("[$-416]", "[$-816]")
                };
                var code = document.Descendants(S + "numFmt").Single(node => Code(node).StartsWith(source, StringComparison.Ordinal) && Code(node).EndsWith("/16", StringComparison.Ordinal));
                var original = Code(code);
                var updated = intent == "fractions" ? original[..^2] + "8" : original.Replace(source, replacement, StringComparison.Ordinal);
                code.SetAttributeValue("formatCode", updated);
            }
            zip.GetEntry(part)?.Delete();
            using var stream = zip.CreateEntry(part).Open();
            document.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path));
        var affected = intent is "content" or "fractions" ? intent : "locales";
        foreach (var name in new[] { "content", "locales", "fractions" })
        {
            var differences = ContentExpectations.Check(path, expected, name);
            if (name == affected) { Assert.Single(differences); }
            else { Assert.Empty(differences); }
        }

        static string Code(XElement node) => (string?)node.Attribute("formatCode") ?? "";
    });
}

public sealed class SpreadsheetSpanishFormatTests(SpanishFormatsFixture fixture) : IClassFixture<SpanishFormatsFixture>
{
    [Fact]
    public Task ReplacingPeruWithMexicoInTheLiveStylesPartFailsOnlyTheLocaleIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml";
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var styles = SpreadsheetConversionTests.ReadXml(zip, part);
            var format = styles.Descendants(s + "numFmt").Single(node =>
                ((string?)node.Attribute("formatCode"))?.StartsWith("[$-280A]dddd", StringComparison.Ordinal) == true);
            var code = Assert.IsType<XAttribute>(format.Attribute("formatCode"));
            code.Value = code.Value.Replace("[$-280A]", "[$-80A]", StringComparison.Ordinal);
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/spanish-styles.xml", "styles", styles);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "fractions"));
        Assert.Contains("B13", Assert.Single(ContentExpectations.Check(path, expected, "locales")), StringComparison.Ordinal);
    });
}

public sealed class SpreadsheetNumberLocaleTests(SpreadsheetNumberLocaleFixture fixture) : IClassFixture<SpreadsheetNumberLocaleFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("locale")] [InlineData("literal")] [InlineData("escaped")] [InlineData("apply")]
    [InlineData("binding")] [InlineData("live-style")] [InlineData("live-sheet")] [InlineData("live-workbook")]
    public Task LocaleChangesFailTheirIndependentIntentWithoutChangingValues(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using var file = new MemoryStream();
        file.Write(File.ReadAllBytes(path)); file.Position = 0;
        {
            if (mutation == "live-style") { NativeDocumentMutation.RedirectSpreadsheet(file, "styles.xml", "selected-styles.xml", "styles"); }
            if (mutation == "live-sheet") { NativeDocumentMutation.RedirectRelatedPart(file, "xl/workbook.xml", "xl/worksheets/sheet3.xml", "xl/worksheets/selected.xml", "worksheet"); }
            if (mutation == "live-workbook") { NativeDocumentMutation.RedirectSpreadsheet(file, "workbook.xml", "selected-workbook.xml", "officeDocument"); }
            using var zip = new ZipArchive(file, ZipArchiveMode.Update, true);
            var part = mutation == "live-style" ? "xl/selected-styles.xml" : "xl/styles.xml";
            var sheetPart = mutation == "live-sheet" ? "xl/worksheets/selected.xml" : "xl/worksheets/sheet3.xml";
            var styles = Read(zip, part); var sheet = Read(zip, sheetPart);
            var cell = sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "B1");
            var format = styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt((int?)cell.Attribute("s") ?? 0) ?? throw new InvalidDataException();
            if (mutation == "apply") { format.SetAttributeValue("applyNumberFormat", "0"); }
            else if (mutation == "binding") { cell.SetAttributeValue("s", "0"); }
            else
            {
                var picture = styles.Descendants(S + "numFmt").Single(n => (string?)n.Attribute("numFmtId") == (string?)format.Attribute("numFmtId"));
                var code = (string?)picture.Attribute("formatCode") ?? "";
                picture.SetAttributeValue("formatCode", code.Replace("[$-40C]", mutation switch { "literal" => "\"[$-40C]\"", "escaped" => "\\[$-40C]", _ => "[$-409]" }, StringComparison.Ordinal));
            }
            Write(zip, part, styles); Write(zip, sheetPart, sheet);
        }
        File.WriteAllBytes(path, file.ToArray());
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "fr-FR-content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "fr-FR-locales"));
        Assert.Empty(ContentExpectations.Check(path, expected, "de-DE-locales"));
    });

    [Fact]
    public Task NumericChangesFailValuesWithoutChangingTheDeclaredLocale() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet3.xml"; var sheet = Read(zip, part);
            sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "B3").Element(S + "v")?.SetValue("2345.6789"); Write(zip, part, sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "fr-FR-content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "fr-FR-locales"));
    });

    [Theory]
    [InlineData("hex")] [InlineData("parent")] [InlineData("row")]
    public Task EquivalentLocaleDeclarationsAndStyleBindingsPass(string equivalent) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/styles.xml"; var styles = Read(zip, part); var sheet = Read(zip, "xl/worksheets/sheet3.xml");
            if (equivalent == "hex")
            {
                foreach (var picture in styles.Descendants(S + "numFmt"))
                { picture.SetAttributeValue("formatCode", ((string?)picture.Attribute("formatCode") ?? "").Replace("[$-40C]", "[$-0000040c]", StringComparison.Ordinal)); }
            }
            else
            {
                var cell = sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "B1"); var index = (int?)cell.Attribute("s") ?? 0;
                if (equivalent == "row")
                { cell.Attribute("s")?.Remove(); cell.Parent?.SetAttributeValue("s", index); cell.Parent?.SetAttributeValue("customFormat", "1"); }
                else
                {
                    var format = styles.Root?.Element(S + "cellXfs")?.Elements().ElementAt(index) ?? throw new InvalidDataException();
                    var parents = styles.Root?.Element(S + "cellStyleXfs") ?? throw new InvalidDataException();
                    var parent = new XElement(parents.Elements().First()); parent.SetAttributeValue("numFmtId", (string?)format.Attribute("numFmtId"));
                    format.SetAttributeValue("xfId", parents.Elements().Count()); format.SetAttributeValue("applyNumberFormat", "0"); parents.Add(parent); parents.SetAttributeValue("count", parents.Elements().Count());
                }
            }
            Write(zip, part, styles); Write(zip, "xl/worksheets/sheet3.xml", sheet);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "fr-FR-content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "fr-FR-locales"));
    });

    [Theory]
    [InlineData("fr", null)] [InlineData(null, "FR")]
    [InlineData("de", "BE")] [InlineData("en", "FR")]
    [InlineData("nb", "SE")] [InlineData("sv", null)] [InlineData("nn", null)]
    [InlineData("zh", null)] [InlineData("ko", "CN")]
    public async Task UnknownAndIncompleteNewLocalesStillRequireDiagnosedLoss(string? language, string? country)
    {
        var locale = (language is null ? "" : " number:language=\"" + language + "\"") + (country is null ? "" : " number:country=\"" + country + "\"");
        foreach (var currency in new[] { false, true })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                var definition = currency ? "<number:currency-style style:name=\"N\"><number:currency-symbol" + locale + ">€</number:currency-symbol><number:number number:decimal-places=\"2\"/></number:currency-style>"
                    : "<number:number-style style:name=\"N\"" + locale + "><number:number number:decimal-places=\"2\"/></number:number-style>";
                using var input = SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + definition + "</office:automatic-styles>", "<table:table table:name=\"Unused\"><table:table-row><table:table-cell office:value-type=\"float\" office:value=\"1234.5678\"/></table:table-row></table:table>");
                using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
                if (policy == UnsupportedContentHandling.Strict)
                {
                    var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
                    Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
                }
                else
                {
                    await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
                    using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                    Assert.Equal("1234.5678", Read(zip, "xl/worksheets/sheet1.xml").Descendants(S + "v").Single().Value);
                }
                Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Fact]
    public async Task NumberLocalesUseTheExistingAdmissionAndCancellationLifecycle()
    {
        var source = await FeatureFixtureSource.ReadInputAsync("number-locales.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(PackLifecycleRows(source), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static byte[] PackLifecycleRows(byte[] source)
    {
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        using var output = new MemoryStream();
        output.Write(source);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("content.xml") ?? throw new InvalidDataException("Locale fixture content is missing.");
            XDocument content;
            using (var stream = entry.Open()) { content = XDocument.Load(stream, LoadOptions.PreserveWhitespace); }
            foreach (var sheet in content.Descendants(table + "table"))
            {
                // Keep every formatted value and one label per sheet while removing repeated row admissions.
                var rows = sheet.Elements(table + "table-row").ToArray();
                var first = rows[0];
                foreach (var row in rows.Skip(1))
                {
                    first.Add(row.Elements(table + "table-cell").Skip(1));
                    row.Remove();
                }
                var columns = Assert.Single(sheet.Elements(table + "table-column"));
                columns.SetAttributeValue(table + "number-columns-repeated", first.Elements(table + "table-cell").Count());
            }
            using var rewritten = entry.Open();
            rewritten.SetLength(0);
            content.Save(rewritten, SaveOptions.DisableFormatting);
        }
        return output.ToArray();
    }

    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output); }
}

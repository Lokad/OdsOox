using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetHeaderTests
{
    internal const string Prefix = "&C&\"Arial,Regular\"&10&K000000";
    internal const string Geometry = "<style:header-style><style:header-footer-properties svg:height=\"0.5in\" fo:margin-bottom=\"0.1in\" style:dynamic-spacing=\"false\"/></style:header-style><style:footer-style><style:header-footer-properties svg:height=\"0.25in\" fo:margin-top=\"0.05in\" style:dynamic-spacing=\"false\"/></style:footer-style>";
    internal static MemoryStream Source(string stories, string geometry, string definitions)
        => Source(stories, geometry, definitions, SpreadsheetPrintTests.Letter);

    private static MemoryStream Source(string stories, string geometry, string definitions, string page)
    {
        var styles = "<office:styles>" + definitions + "</office:styles><office:automatic-styles><style:page-layout style:name=\"Page\"><style:page-layout-properties "
            + page + "/>" + geometry + "</style:page-layout></office:automatic-styles><office:master-styles><style:master-page style:name=\"Master\" style:page-layout-name=\"Page\">"
            + stories + "</style:master-page></office:master-styles>";
        return SpreadsheetStyleTests.Package(styles, "", "<table:table table:name=\"Sheet\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p>body</text:p></table:table-cell></table:table-row></table:table>");
    }

    [Fact]
    public async Task RegionsFieldsWhitespaceAndLiteralControlLikeTextKeepTheirMeaning()
    {
        using var input = Source("<style:header><style:region-right><text:p>Page <text:page-number text:select-page=\"current\">8</text:page-number>/<text:page-count>9</text:page-count></text:p></style:region-right><style:region-center><text:p> A <text:span> B </text:span>C<text:s text:c=\"2\"/>&amp;P _x0041_ 🧮<text:line-break/>next</text:p><text:p>end</text:p></style:region-center><style:region-left><text:p><text:sheet-name>old</text:sheet-name> <text:file-name text:display=\"name-and-extension\">old.ods</text:file-name></text:p></style:region-left></style:header>", Geometry, "");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var header = SpreadsheetPrintTests.Sheet(zip).Element(SpreadsheetPrintTests.S + "headerFooter");
        var text = header?.Element(SpreadsheetPrintTests.S + "oddHeader")?.Value ?? "";
        Assert.Contains("Page &P/&N", text, StringComparison.Ordinal);
        Assert.Contains("A B C  &&P _x005F_x0041_ 🧮\nnext\nend", text, StringComparison.Ordinal);
        Assert.EndsWith("&A &F", text, StringComparison.Ordinal);
        Assert.Equal("1", (string?)header?.Attribute("scaleWithDoc"));
        var margins = SpreadsheetPrintTests.Sheet(zip).Element(SpreadsheetPrintTests.S + "pageMargins");
        Assert.Equal(1.0, (double?)margins?.Attribute("top")); Assert.Equal(.5, (double?)margins?.Attribute("header"));
        Assert.Equal(.75, (double?)margins?.Attribute("bottom")); Assert.Equal(.5, (double?)margins?.Attribute("footer"));
    }

    [Fact]
    public async Task BlankFixedHeaderReservesItsScaledHeightAndDisabledFooterDoesNot()
    {
        using var input = Source("<style:header/><style:footer style:display=\"false\"/>", Geometry, "",
            SpreadsheetPrintTests.Letter + " style:scale-to=\"80%\"");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        var margins = sheet.Element(SpreadsheetPrintTests.S + "pageMargins");
        Assert.Equal(.9, (double?)margins?.Attribute("top"));
        Assert.Equal(.5, (double?)margins?.Attribute("bottom"));
        Assert.Equal(.5, (double?)margins?.Attribute("header"));
        Assert.Equal(0, (double?)margins?.Attribute("footer"));
        var story = sheet.Element(SpreadsheetPrintTests.S + "headerFooter");
        Assert.Equal("", story?.Element(SpreadsheetPrintTests.S + "oddHeader")?.Value);
    }

    [Fact]
    public async Task FixedPrintStoryWithFitToPageRequiresLossPermission()
    {
        using var input = Source("<style:header/><style:footer style:display=\"false\"/>", Geometry, "",
            SpreadsheetPrintTests.Letter + " style:scale-to-pages=\"1\"");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task RichSpansRestoreFontsAndToggleUnderlineAndStrikeWithoutLeaking()
    {
        using var input = Source("<style:header><text:p>2<text:span text:style-name=\"Rich\">B</text:span>3</text:p></style:header>", Geometry,
            "<style:style style:name=\"Rich\" style:family=\"text\"><style:text-properties fo:font-family=\"Calibri\" fo:font-size=\"12pt\" fo:font-weight=\"bold\" fo:font-style=\"italic\" fo:color=\"#123456\" style:text-underline-style=\"solid\" style:text-underline-type=\"double\" style:text-line-through-style=\"solid\"/></style:style>");
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var actual = SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value;
        Assert.Equal(Prefix + "2&\"Calibri,Bold Italic\"&12&K123456&E&SB&\"Arial,Regular\"&10&K000000&E&S3", actual);
    }

    [Fact]
    public async Task CalcPrintTextPositionKeepsNativeFieldsAndRestoresNestedDefaults()
    {
        using var input = PrintPositionSource("101% 58%", "LibreOffice/26.8.2.2", true);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var actual = SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value;
        Assert.Equal(Prefix + "A&XB&P&XD&XE&X&YC&YF", actual);
    }

    [Theory]
    [InlineData("40% 75%", "LibreOffice/26.8.2.2", true)]
    [InlineData("101% 58%", "LibreOffice/26.8.2.2", false)]
    [InlineData("101% 58%", "Other producer", true)]
    public async Task UnqualifiedPrintTextPositionsStillRequireLossPermission(string position, string producer, bool automatic)
    {
        using var input = PrintPositionSource(position, producer, automatic);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    private static MemoryStream PrintPositionSource(string position, string producer, bool automatic)
    {
        var formats = $"""
            <style:style style:name="Up" style:family="text"><style:text-properties style:text-position="{position}"/></style:style>
            <style:style style:name="Down" style:family="text"><style:text-properties style:text-position="-101% 58%"/></style:style>
            <style:style style:name="Flat" style:family="text"><style:text-properties style:text-position="0% 100%"/></style:style>
            """;
        var styles = $"""
            <office:styles>{(automatic ? "" : formats)}</office:styles>
            <office:automatic-styles>{(automatic ? formats : "")}
              <style:page-layout style:name="Page"><style:page-layout-properties {SpreadsheetPrintTests.Letter}/>{Geometry}</style:page-layout>
            </office:automatic-styles>
            <office:master-styles><style:master-page style:name="Master" style:page-layout-name="Page">
              <style:header><text:p>A<text:span text:style-name="Up">B<text:page-number>3</text:page-number><text:span text:style-name="Flat">D</text:span>E</text:span><text:span text:style-name="Down">C</text:span>F</text:p></style:header>
            </style:master-page></office:master-styles>
            """;
        var input = SpreadsheetStyleTests.Package(styles, "", "<table:table table:name=\"Sheet\"><table:table-column/><table:table-row/></table:table>");
        MetadataTestPackages.WithMetadata(input, $"<meta:generator>{producer}</meta:generator>");
        return input;
    }

    [Fact]
    public async Task VariantFlagsDuplicateMissingPartnerStoriesAndKeepExplicitBlankVariants()
    {
        using var input = Source("<style:header><text:p>odd</text:p></style:header><style:header-left style:display=\"false\"/><style:footer><text:p>footer</text:p></style:footer><style:footer-first><text:p>first</text:p></style:footer-first>", Geometry, "");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var h = SpreadsheetPrintTests.Sheet(zip).Element(SpreadsheetPrintTests.S + "headerFooter") ?? throw new InvalidDataException();
        Assert.Equal("1", (string?)h.Attribute("differentOddEven")); Assert.Equal("1", (string?)h.Attribute("differentFirst"));
        Assert.Equal("", h.Element(SpreadsheetPrintTests.S + "evenHeader")?.Value);
        Assert.Equal(Prefix + "footer", h.Element(SpreadsheetPrintTests.S + "evenFooter")?.Value);
        Assert.Equal(Prefix + "odd", h.Element(SpreadsheetPrintTests.S + "firstHeader")?.Value);
        Assert.Equal(Prefix + "first", h.Element(SpreadsheetPrintTests.S + "firstFooter")?.Value);
    }

    [Theory]
    [InlineData("LibreOffice/26.8.2.2", false, false)]
    [InlineData("Other producer", true, true)]
    public async Task CalcEmptyDisabledPairsUseTheOrdinaryPrintStories(string producer, bool first, bool even)
    {
        using var input = Source("<style:header><text:p>header</text:p></style:header>"
            + "<style:header-left style:display=\"false\"/><style:header-first style:display=\"false\"/>"
            + "<style:footer><text:p>footer</text:p></style:footer><style:footer-first style:display=\"false\"/>", Geometry, "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>" + producer + "</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var header = SpreadsheetPrintTests.Sheet(zip).Element(SpreadsheetPrintTests.S + "headerFooter") ?? throw new InvalidDataException();
        Assert.Equal(Prefix + "header", header.Element(SpreadsheetPrintTests.S + "oddHeader")?.Value);
        Assert.Equal(Prefix + "footer", header.Element(SpreadsheetPrintTests.S + "oddFooter")?.Value);
        Assert.Equal(first ? "1" : null, (string?)header.Attribute("differentFirst"));
        Assert.Equal(even ? "1" : null, (string?)header.Attribute("differentOddEven"));
        Assert.Equal(first ? "" : null, header.Element(SpreadsheetPrintTests.S + "firstHeader")?.Value);
        Assert.Equal(even ? "" : null, header.Element(SpreadsheetPrintTests.S + "evenHeader")?.Value);
        Assert.Equal(first ? "" : null, header.Element(SpreadsheetPrintTests.S + "firstFooter")?.Value);
        Assert.Equal(even ? Prefix + "footer" : null, header.Element(SpreadsheetPrintTests.S + "evenFooter")?.Value);
    }

    [Fact]
    public async Task CalcEnabledBlankAndMixedVariantsKeepTheirExistingBindings()
    {
        using var input = Source("<style:header><text:p>header</text:p></style:header>"
            + "<style:header-left style:display=\"true\"/><style:header-first style:display=\"false\"/>"
            + "<style:footer><text:p>footer</text:p></style:footer>"
            + "<style:footer-left style:display=\"false\"/><style:footer-first><text:p>first footer</text:p></style:footer-first>", Geometry, "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var header = SpreadsheetPrintTests.Sheet(zip).Element(SpreadsheetPrintTests.S + "headerFooter") ?? throw new InvalidDataException();
        Assert.Equal("1", (string?)header.Attribute("differentFirst"));
        Assert.Equal("1", (string?)header.Attribute("differentOddEven"));
        Assert.Equal("", header.Element(SpreadsheetPrintTests.S + "firstHeader")?.Value);
        Assert.Equal(Prefix + "first footer", header.Element(SpreadsheetPrintTests.S + "firstFooter")?.Value);
        Assert.Equal("", header.Element(SpreadsheetPrintTests.S + "evenHeader")?.Value);
        Assert.Equal("", header.Element(SpreadsheetPrintTests.S + "evenFooter")?.Value);
    }

    [Theory]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Edited A&amp;B &amp;P 2026</dc:title>", "", "???", "Edited A&&B &&P 2026", true)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Échéances réglées &amp; prévisions</dc:title>", "", "???", "Échéances réglées && prévisions", true)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Öffentliche Fälle &amp; Québec</dc:title>", "", "???", "Öffentliche Fälle && Québec", true)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Přehled – Łódź &amp; roční</dc:title>", "", "???", "Přehled – Łódź && roční", true)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Ước tính &amp; kiểm toán</dc:title>", "", "???", "Ước tính && kiểm toán", true)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>“Raport” — dữ liệu… &amp; přehled</dc:title>", "", "???", "“Raport” — dữ liệu… && přehled", true)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Pe\u0301c\u030Ce &amp; audit</dc:title>", "", "???", "???", false)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>+12 – roční přehled</dc:title>", "", "???", "???", false)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Ετήσια &amp; Σχέδιο</dc:title>", "", "???", "???", false)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Dépôt 世界</dc:title>", "", "???", "???", false)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Année × volume</dc:title>", "", "???", "???", false)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Live</dc:title>", " text:fixed=\"false\"", "???", "Live", true)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Live</dc:title>", " text:fixed=\"true\"", "???", "???", false)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title>Live</dc:title>", "", "Authored cache", "Authored cache", true)]
    [InlineData("LibreOffice/26.8.2.2", "<dc:title/>", "", "???", "???", false)]
    [InlineData("LibreOffice/26.8.2.2", "", "", "???", "???", false)]
    [InlineData("Other ODF editor", "<dc:title>Live</dc:title>", "", "???", "???", false)]
    public async Task CalcLivePrintTitleUsesCurrentMetadataOnlyForItsGeneratedCache(string generator, string metadata,
        string fieldAttributes, string cache, string expected, bool titleDiagnostic)
    {
        using var input = Source($"<style:header><text:p>??? (<text:title{fieldAttributes}>{cache}</text:title>)</text:p></style:header>",
            Geometry, "");
        MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>{metadata}");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal(titleDiagnostic, Assert.Single(sink.Diagnostics).Message.Contains("live document title", StringComparison.Ordinal));
        input.Position = 0; output.SetLength(0); sink = new();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(titleDiagnostic, Assert.Single(sink.Diagnostics).Message.Contains("live document title", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(Prefix + "??? (" + expected + ")", SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Fact]
    public async Task OverlengthTitleReplacementKeepsTheOriginalStoryWithinTheNativeBound()
    {
        var longTitle = new string('a', 240);
        using var input = Source("<style:header><text:p><text:title>???</text:title></text:p></style:header>", Geometry, "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator><dc:title>" + longTitle + "</dc:title>");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(Prefix + "???", SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Theory]
    [InlineData("full", "&Z&F")]
    [InlineData("path", "&Z")]
    [InlineData("name-and-extension", "&F")]
    public async Task FileFieldsRemainLive(string display, string native)
    {
        using var input = Source("<style:header><text:p><text:file-name text:display=\"" + display + "\">old</text:file-name></text:p></style:header>", Geometry, "");
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(Prefix + native, SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Theory]
    [InlineData("<text:page-number text:select-page=\"previous\">cached</text:page-number>")]
    [InlineData("<text:page-number text:select-page=\"next\" text:page-adjust=\"0\">cached</text:page-number>")]
    [InlineData("<text:page-number text:page-adjust=\"-1\">cached</text:page-number>")]
    [InlineData("<text:page-number style:num-format=\"i\">cached</text:page-number>")]
    [InlineData("<text:page-count text:fixed=\"true\">cached</text:page-count>")]
    [InlineData("<text:file-name text:display=\"name\">cached</text:file-name>")]
    [InlineData("<text:date text:fixed=\"true\">cached</text:date>")]
    [InlineData("<text:date style:data-style-name=\"DateFormat\">cached</text:date>")]
    [InlineData("<text:date text:date-value=\"2001-02-03\">cached</text:date>")]
    [InlineData("<text:time text:time-adjust=\"PT1H\">cached</text:time>")]
    [InlineData("<text:time text:time-value=\"12:00:00\">cached</text:time>")]
    [InlineData("<text:title>cached</text:title>")]
    public async Task UnrepresentableFieldsRequireLossPermissionAndRetainTheirCache(string field)
    {
        using var input = Source("<style:header><text:p>" + field + "</text:p></style:header>", Geometry, "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(Prefix + "cached", SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Theory]
    [InlineData("LibreOffice/26.8.2.2", "13:03:48.353040594", "", false, true)]
    [InlineData("LibreOffice/26.8.2.2", "00:00:00.000000000", " text:fixed=\"false\"", false, true)]
    [InlineData("Other producer", "13:03:48.353040594", "", false, false)]
    [InlineData("LibreOffice/26.8.2.2", "24:03:48.353040594", "", false, false)]
    [InlineData("LibreOffice/26.8.2.2", "13:03:48.35304059Z", "", false, false)]
    [InlineData("LibreOffice/26.8.2.2", "13:03:48.353040594", " text:fixed=\"true\"", false, false)]
    [InlineData("LibreOffice/26.8.2.2", "13:03:48.353040594", " text:time-adjust=\"PT1H\"", false, false)]
    [InlineData("LibreOffice/26.8.2.2", "13:03:48.353040594", "", true, false)]
    public async Task CalcCurrentPrintTimeUsesOnlyItsGeneratedNumericClockCache(string producer, string time, string attributes, bool timePicture, bool live)
    {
        var picture = timePicture ? "<number:time-style style:name=\"N\"><number:hours/></number:time-style>"
            : "<number:number-style style:name=\"N\"><number:number number:decimal-places=\"2\" number:min-integer-digits=\"1\"/></number:number-style>";
        using var input = Source("<style:header><text:p><text:time style:data-style-name=\"N\" text:time-value=\"" + time + "\""
            + attributes + ">00:00:00</text:time></text:p></style:header>", Geometry, picture);
        await VerifyCalcPrintClockAsync(input, producer, live, live ? "&T" : "00:00:00");
    }

    [Theory]
    [InlineData("LibreOffice/26.8.2.2", "2001-02-03", "", false, true)]
    [InlineData("LibreOffice/26.8.2.2", "2026-11-14", " text:fixed=\"false\"", false, true)]
    [InlineData("Other producer", "2001-02-03", "", false, false)]
    [InlineData("LibreOffice/26.8.2.2", "2026-02-30", "", false, false)]
    [InlineData("LibreOffice/26.8.2.2", "2001-02-03", " text:fixed=\"true\"", false, false)]
    [InlineData("LibreOffice/26.8.2.2", "2001-02-03", " text:date-adjust=\"P1D\"", false, false)]
    [InlineData("LibreOffice/26.8.2.2", "2001-02-03", "", true, false)]
    public async Task CalcCurrentPrintDateUsesOnlyTheOrdinaryNumericCache(string producer, string date, string attributes, bool datePicture, bool live)
    {
        var picture = datePicture ? "<number:date-style style:name=\"N\"><number:year/></number:date-style>"
            : "<number:number-style style:name=\"N\"><number:number number:decimal-places=\"2\" number:min-integer-digits=\"1\"/></number:number-style>";
        using var input = Source("<style:header><text:p><text:date style:data-style-name=\"N\" text:date-value=\"" + date + "\""
            + attributes + ">00/00/0000</text:date>, <text:time>00:00:00</text:time></text:p></style:header>", Geometry, picture);
        await VerifyCalcPrintClockAsync(input, producer, live, (live ? "&D" : "00/00/0000") + ", &T");
    }

    private static async Task VerifyCalcPrintClockAsync(MemoryStream input, string producer, bool live, string header)
    {
        MetadataTestPackages.WithMetadata(input, "<meta:generator>" + producer + "</meta:generator>");
        if (!live)
        {
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
            input.Position = 0;
        }
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(live ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy),
            budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        if (live) { Assert.Empty(sink.Diagnostics); }
        else
        {
            var diagnostic = Assert.Single(sink.Diagnostics);
            Assert.Equal("styles.xml", diagnostic.Part);
            Assert.Equal("This fixed, formatted or adjusted print field retains its literal cache.", diagnostic.Message);
        }
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(Prefix + header, SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Fact]
    public async Task ExplicitZeroPageAdjustmentsKeepCurrentPageFieldsLive()
    {
        using var input = Source("<style:header><text:p><text:page-number text:page-adjust=\" +00 \">cache</text:page-number>/"
            + "<text:page-number text:page-adjust=\"-0\" text:select-page=\"current\">cache</text:page-number></text:p></style:header>", Geometry, "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(Prefix + "&P/&P", SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<style:header-style><style:header-footer-properties fo:min-height=\"0.5in\"/></style:header-style>")]
    [InlineData("<style:header-style><style:header-footer-properties svg:height=\"0.5in\" style:dynamic-spacing=\"true\"/></style:header-style>")]
    public async Task UnmappedAutomaticGeometryRequiresLossPermission(string geometry)
    { using var input = Source("<style:header><text:p>header</text:p></style:header>", geometry, ""); await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); }

    [Theory]
    [InlineData("LibreOffice/26.8.2.2", .875, .75)]
    [InlineData("Other ODF producer", 1, .875)]
    public async Task AutomaticPrintStoryFallbackRespectsTheCalcMinimumAndIndependentGap(string generator, double top, double bottom)
    {
        using var source = Source("""
            <style:header><text:p><text:sheet-name>cached</text:sheet-name></text:p></style:header>
            <style:footer><text:p><text:page-number>1</text:page-number></text:p></style:footer>
            """, """
            <style:header-style><style:header-footer-properties fo:min-height="0.375in" fo:margin-bottom="0.125in"/></style:header-style>
            <style:footer-style><style:header-footer-properties fo:min-height="0.125in" fo:margin-top="0.25in"/></style:footer-style>
            """, "");
        MetadataTestPackages.WithMetadata(source, $"<meta:generator>{generator}</meta:generator>");
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("Automatic or minimum header/footer height", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetPrintTests.Sheet(zip); var ns = SpreadsheetPrintTests.S;
        var margins = sheet.Element(ns + "pageMargins");
        Assert.Equal(top, (double?)margins?.Attribute("top"));
        Assert.Equal(bottom, (double?)margins?.Attribute("bottom"));
        Assert.Equal(.5, (double?)margins?.Attribute("header"));
        Assert.Equal(.5, (double?)margins?.Attribute("footer"));
        Assert.Equal(Prefix + "&A", Assert.Single(sheet.Descendants(ns + "oddHeader")).Value);
        Assert.Equal(Prefix + "&P", Assert.Single(sheet.Descendants(ns + "oddFooter")).Value);
    }

    [Theory]
    [InlineData("LibreOffice/26.8.2.2", "0in", "0in", "header", 12, 18)]
    [InlineData("LibreOffice/26.8.2.2", "0in", "0in", "header<text:line-break/>next", 0, 18)]
    [InlineData("LibreOffice/26.8.2.2", "0in", "0.125in", "header", 9, 18)]
    [InlineData("Other ODF producer", "0in", "0in", "header", 0, 0)]
    public async Task CalcSingleLineAutomaticPrintStoriesKeepAnEditableInitialExtent(
        string generator, string minimum, string gap, string header, double headerPoints, double footerPoints)
    {
        using var source = Source($"""
            <style:header><text:p text:style-name="Header">{header}</text:p></style:header>
            <style:footer><text:p text:style-name="Footer">footer</text:p></style:footer>
            """, $"""
            <style:header-style><style:header-footer-properties fo:min-height="{minimum}" fo:margin-bottom="{gap}"/></style:header-style>
            <style:footer-style><style:header-footer-properties fo:min-height="0in" fo:margin-top="0in"/></style:footer-style>
            """, """
            <style:style style:name="Header" style:family="paragraph"><style:text-properties fo:font-size="12pt"/></style:style>
            <style:style style:name="Footer" style:family="paragraph"><style:text-properties fo:font-size="18pt"/></style:style>
            """);
        MetadataTestPackages.WithMetadata(source, $"<meta:generator>{generator}</meta:generator>");
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("Automatic or minimum header/footer height", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetPrintTests.Sheet(zip); var ns = SpreadsheetPrintTests.S;
        var margins = sheet.Element(ns + "pageMargins");
        Assert.Equal(.5 + headerPoints / 72, (double?)margins?.Attribute("top"));
        Assert.Equal(.5 + footerPoints / 72, (double?)margins?.Attribute("bottom"));
        Assert.Equal(.5, (double?)margins?.Attribute("header"));
        Assert.Equal(.5, (double?)margins?.Attribute("footer"));
    }

    [Theory]
    [InlineData("<style:header><text:p><text:s text:c=\"0\"/></text:p></style:header>")]
    [InlineData("<style:header><style:region-left/><style:region-left/></style:header>")]
    [InlineData("<style:header/><style:header/>")]
    [InlineData("<style:header><text:p>x</text:p><style:region-right/></style:header>")]
    [InlineData("<style:header style:display=\"maybe\"/>")]
    [InlineData("<style:header><text:p><text:time text:fixed=\"maybe\"/></text:p></style:header>")]
    [InlineData("<style:header><text:p><text:page-number text:page-adjust=\"1.0\">cached</text:page-number></text:p></style:header>")]
    public async Task MalformedStoriesFailAndRefund(string story)
    { using var input = Source(story, Geometry, ""); await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput); }

    [Fact]
    public async Task ExactNativeCharacterBoundIncludesEscapingAndFormatCommands()
    {
        using var input = Source("<style:header><text:p>" + new string('n', 255 - Prefix.Length) + "</text:p></style:header>", Geometry, "");
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(255, SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value.Length);
        using var tooLong = Source("<style:header><text:p>" + new string('n', 256 - Prefix.Length) + "</text:p></style:header>", Geometry, "");
        await SpreadsheetPrintTests.Reject(tooLong, ConversionFailure.UnsupportedInput);
    }

    [Theory]
    [InlineData("&amp;tail", 1)]
    [InlineData("🧮tail", 1)]
    [InlineData("<text:file-name text:display=\"full\">cached</text:file-name>tail", 3)]
    [InlineData("<text:span text:style-name=\"Rich\">tail</text:span>", 5)]
    public async Task LossyOverflowKeepsCompleteCommandsAndScalars(string tail, int free)
    {
        const string style = "<style:style style:name=\"Rich\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style>";
        var fill = new string('n', 255 - Prefix.Length - free);
        using var input = Source("<style:header><text:p>" + fill + tail + "</text:p></style:header>"
            + "<style:footer><text:p>footer <text:page-number>9</text:page-number></text:p></style:footer>", Geometry, style);
        var sheet = await ClipStory(input);
        Assert.Equal(Prefix + fill, sheet.Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
        Assert.Equal(Prefix + "footer &P", sheet.Descendants(SpreadsheetPrintTests.S + "oddFooter").Single().Value);
        Assert.Contains("body", sheet.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ScriptAwareOverflowKeepsEarlierEscapesAndLiveFields()
    {
        const string style = "<style:style style:name=\"Scripts\" style:family=\"paragraph\"><style:text-properties style:font-family-asian=\"Arial\"/></style:style>";
        const string page = "<text:page-number text:select-page=\"current\">9</text:page-number>";
        const string encodedStart = "&P&&";
        var fill = new string('漢', 255 - Prefix.Length - encodedStart.Length + 1);
        using var input = Source("<style:header><text:p text:style-name=\"Scripts\">" + page + "&amp;" + fill
            + "<text:page-count>99</text:page-count></text:p></style:header>", Geometry, style);
        var sheet = await ClipStory(input);
        Assert.Equal(Prefix + encodedStart + new string('漢', 255 - Prefix.Length - encodedStart.Length),
            sheet.Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Fact]
    public async Task InvalidContentAfterTheFittingPrefixStillFails()
    {
        using var input = Source("<style:header><text:p>" + new string('a', 500) + "<text:s text:c=\"0\"/></text:p></style:header>", Geometry, "");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        using var result = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, result,
            new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        Assert.Equal(0, budget.Current);
    }

    private static async Task<XElement> ClipStory(Stream input)
    {
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        using var result = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, result, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("255-character bound", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(result);
        using var zip = new ZipArchive(result, ZipArchiveMode.Read, true);
        return SpreadsheetPrintTests.Sheet(zip);
    }

    [Fact]
    public async Task ParagraphAndSpanStylesResolveInTheirDeclaringPartAndInheritNamedParents()
    {
        const string named = "<style:style style:name=\"Base\" style:family=\"paragraph\"><style:text-properties fo:font-weight=\"bold\"/></style:style>";
        using var input = Source("<style:header><text:p text:style-name=\"Base\">styled</text:p></style:header>", Geometry, named);
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Contains("&\"Arial,Bold\"", SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("0")]
    public async Task DisabledNonemptyContentRequiresExplicitLossPermission(string flag)
    {
        using var input = Source("<style:header style:display=\"" + flag + "\"><text:p>hidden</text:p><text:p/></style:header>", Geometry, "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData("<style:style style:name=\"Missing\" style:family=\"paragraph\" style:parent-style-name=\"absent\"/>")]
    [InlineData("<style:style style:name=\"Missing\" style:family=\"paragraph\" style:parent-style-name=\"Missing\"/>")]
    public async Task HeaderStyleMissingParentsAndCyclesFailAndRefund(string definitions)
    {
        using var input = Source("<style:header><text:p text:style-name=\"Missing\">text</text:p></style:header>", Geometry, definitions);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task StylesAutomaticParagraphsUseTheirOwnFontFacesDespiteContentScopeCollisions()
    {
        var definitions = "<office:font-face-decls><style:font-face style:name=\"Face\" svg:font-family=\"Arial\"/></office:font-face-decls>"
            + "<office:styles><style:style style:name=\"Parent\" style:family=\"paragraph\"><style:text-properties fo:font-weight=\"bold\"/></style:style></office:styles>"
            + "<office:automatic-styles><style:style style:name=\"P\" style:family=\"paragraph\" style:parent-style-name=\"Parent\"><style:text-properties style:font-name=\"Face\"/></style:style><style:page-layout style:name=\"Page\"><style:page-layout-properties "
            + SpreadsheetPrintTests.Letter + "/>" + Geometry + "</style:page-layout></office:automatic-styles><office:master-styles><style:master-page style:name=\"Master\" style:page-layout-name=\"Page\"><style:header><text:p text:style-name=\"P\">scope</text:p></style:header></style:master-page></office:master-styles>";
        using var input = SpreadsheetStyleTests.Package(definitions, "<office:font-face-decls><style:font-face style:name=\"Face\" svg:font-family=\"Calibri\"/></office:font-face-decls><office:automatic-styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties style:font-name=\"Face\" fo:font-style=\"italic\"/></style:style></office:automatic-styles>", "<table:table table:name=\"Sheet\"><table:table-column/><table:table-row/></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("&C&\"Arial,Bold\"&10&K000000scope", SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Fact]
    public async Task PartialHeaderLayoutInheritsFixedHeightFromTheDefaultPageLayout()
    {
        using var original = Source("<style:header><text:p>header</text:p></style:header>", "<style:header-style><style:header-footer-properties fo:margin-bottom=\"0.1in\"/></style:header-style>", "");
        using (var zip = new ZipArchive(original, ZipArchiveMode.Update, true))
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, "styles.xml"); XNamespace o = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
            XNamespace s = "urn:oasis:names:tc:opendocument:xmlns:style:1.0"; XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
            doc.Root?.Element(o + "styles")?.Add(new XElement(s + "default-page-layout", new XElement(s + "header-style", new XElement(s + "header-footer-properties", new XAttribute(svg + "height", "0.5in")))));
            zip.GetEntry("styles.xml")?.Delete(); using var stream = zip.CreateEntry("styles.xml").Open(); doc.Save(stream);
        }
        original.Position = 0; using var output = await SpreadsheetFormulaTests.Convert(original); using var result = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(1.0, (double?)SpreadsheetPrintTests.Sheet(result).Element(SpreadsheetPrintTests.S + "pageMargins")?.Attribute("top"));
    }

    [Theory]
    [InlineData("left")]
    [InlineData("right")]
    [InlineData("justify")]
    public async Task ConflictingParagraphAlignmentRequiresLossPermission(string alignment)
    {
        using var input = Source("<style:header><text:p text:style-name=\"P\">header</text:p></style:header>", Geometry,
            "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:text-align=\"" + alignment + "\"/></style:style>");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData("+2")]
    [InlineData("-2")]
    public async Task LiteralSignedNumbersAfterFieldsCannotBecomeNativeFieldAdjustments(string suffix)
    {
        using var input = Source("<style:header><text:p><text:page-count>1</text:page-count>" + suffix + "</text:p></style:header>", Geometry, "");
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(Prefix + "&N&K000000" + suffix, SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Theory]
    [InlineData("256")]
    [InlineData("999999999999999999999999999999999")]
    public async Task ValidSpaceCountsBeyondTheNativeBoundFailAsFormatLimits(string count)
    {
        using var input = Source("<style:header><text:p><text:s text:c=\"" + count + "\"/></text:p></style:header>", Geometry, "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedInput);
        input.Position = 0;
        var sheet = await ClipStory(input);
        Assert.Equal(Prefix + new string(' ', 255 - Prefix.Length), sheet.Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }
}

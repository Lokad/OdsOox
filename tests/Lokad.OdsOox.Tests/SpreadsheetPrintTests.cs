using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPrintTests
{
    internal static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    internal const string Letter = "fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"0.5in\"";
    internal static string Definitions(string properties) => "<office:styles><style:style style:name=\"Base\" style:family=\"table\" style:master-page-name=\"Master\"/></office:styles><office:automatic-styles><style:page-layout style:name=\"Page\"><style:page-layout-properties " + properties + "/></style:page-layout></office:automatic-styles><office:master-styles><style:master-page style:name=\"Master\" style:page-layout-name=\"Page\"/></office:master-styles>";
    internal static MemoryStream Input(string properties, string attributes, string automatic) => SpreadsheetStyleTests.Package(Definitions(properties),
        "<office:automatic-styles><style:style style:name=\"Sheet\" style:family=\"table\" style:parent-style-name=\"Base\">" + automatic + "</style:style></office:automatic-styles>",
        "<table:table table:name=\"Plan O'Brien 🧮\" table:style-name=\"Sheet\" " + attributes + "><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p>value</text:p></table:table-cell></table:table-row></table:table>");

    [Theory]
    [InlineData("header")]
    [InlineData("footer")]
    public async Task TransparentPrintStoryBackgroundsMatchOmissionAndKeepIndependentPaintDiagnostics(string story)
    {
        const string clear = " fo:background-color=\"transparent\"";
        using var omitted = Source("", "");
        using var explicitClear = Source(clear, "<style:background-image/>");
        using var expected = await SpreadsheetFormulaTests.Convert(omitted);
        using var transparent = await SpreadsheetFormulaTests.Convert(explicitClear);
        Assert.Equal(expected.ToArray(), transparent.ToArray());

        using var opaque = Source(" fo:background-color=\"#c0c0c0\"", "");
        await Reject(opaque, ConversionFailure.UnsupportedContent);
        using var layered = Source(clear + " fo:border=\"1pt solid #000000\" fo:padding=\"1pt\"",
            "<style:background-image xlink:href=\"Pictures/paint.png\"/>");
        await Reject(layered, ConversionFailure.UnsupportedContent);
        layered.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(layered, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Collection(sink.Diagnostics,
            d => Assert.Contains("}border on element", d.Message, StringComparison.Ordinal),
            d => Assert.Contains("}padding on element", d.Message, StringComparison.Ordinal),
            d => Assert.Contains("background images", d.Message, StringComparison.Ordinal));
        Assert.Equal(expected.ToArray(), output.ToArray());
        Assert.Equal(0, budget.Current);

        MemoryStream Source(string paint, string image)
        {
            var styles = Definitions(Letter).Replace("</style:page-layout>",
                $"<style:{story}-style><style:header-footer-properties svg:height=\"0.3in\"{paint}>{image}</style:header-footer-properties></style:{story}-style></style:page-layout>", StringComparison.Ordinal)
                .Replace("style:page-layout-name=\"Page\"/>",
                    $"style:page-layout-name=\"Page\"><style:{story}><text:p>Page <text:page-number>1</text:page-number></text:p></style:{story}></style:master-page>", StringComparison.Ordinal);
            return SpreadsheetStyleTests.Package(styles, "", "<table:table table:name=\"Orders\" table:style-name=\"Base\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p>Body</text:p></table:table-cell></table:table-row></table:table>");
        }
    }

    [Theory]
    [InlineData("8.5in", "11in", "portrait", "1")]
    [InlineData("11in", "8.5in", "landscape", "1")]
    [InlineData("21cm", "29.7cm", "portrait", "9")]
    [InlineData("14in", "8.5in", "landscape", "5")]
    [InlineData("297mm", "420mm", "portrait", "8")]
    [InlineData("182mm", "257mm", "portrait", "13")]
    [InlineData("3.875in", "8.875in", "portrait", "19")]
    [InlineData("9.5in", "4.125in", "landscape", "20")]
    [InlineData("4.5in", "10.375in", "portrait", "21")]
    [InlineData("4.75in", "11in", "portrait", "22")]
    [InlineData("5in", "11.5in", "portrait", "23")]
    public async Task RecognizedPaperSizesAndOrientationRetainPhysicalGeometry(string width, string height, string orientation, string paper)
    {
        using var input = Input("fo:page-width=\"" + width + "\" fo:page-height=\"" + height + "\" fo:margin=\"0.5in\" style:print-orientation=\"" + orientation + "\"", "", "");
        await Check(input, zip => { var setup = Sheet(zip).Element(S + "pageSetup"); Assert.Equal(paper, (string?)setup?.Attribute("paperSize")); Assert.Equal(orientation, (string?)setup?.Attribute("orientation")); });
    }

    [Theory]
    [InlineData("8.2681in", "11.6929in", "portrait", "9")]
    [InlineData("11.6929in", "8.2681in", "landscape", "9")]
    [InlineData("11.6929in", "16.5354in", "portrait", "8")]
    [InlineData("8.2681in", "5.8272in", "landscape", "11")]
    [InlineData("7.1654in", "10.1181in", "portrait", "13")]
    [InlineData("6.9291in", "9.8425in", "portrait", "34")]
    [InlineData("16.5354in", "23.3862in", "portrait", "66")]
    [InlineData("4.1339in", "5.8272in", "portrait", "70")]
    [InlineData("5.8272in", "4.1339in", "landscape", "70")]
    [InlineData("9.8425in", "13.898in", "portrait", "33")]
    [InlineData("13.898in", "9.8425in", "landscape", "33")]
    [InlineData("5.0398in", "7.1654in", "portrait", "88")]
    [InlineData("6.378in", "9.0161in", "portrait", "28")]
    [InlineData("8.661in", "4.3307in", "landscape", "27")]
    [InlineData("12.7563in", "18.0311in", "portrait", "29")]
    [InlineData("12.7563in", "9.0161in", "landscape", "30")]
    [InlineData("4.4882in", "6.378in", "portrait", "31")]
    [InlineData("9.0161in", "4.4882in", "landscape", "32")]
    [InlineData("3.8752in", "8.8752in", "portrait", "19")]
    [InlineData("9.5in", "4.1252in", "landscape", "20")]
    [InlineData("4.5in", "10.3752in", "portrait", "21")]
    public async Task CalcPaperAliasesPreserveNamedPageSizes(string width, string height, string orientation, string paper)
    {
        using var input = Input($"fo:page-width=\"{width}\" fo:page-height=\"{height}\" style:print-orientation=\"{orientation}\"", "", "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await Check(input, zip =>
        {
            var setup = Sheet(zip).Element(S + "pageSetup");
            Assert.Equal(paper, (string?)setup?.Attribute("paperSize"));
            Assert.Equal(orientation, (string?)setup?.Attribute("orientation"));
            Assert.Null(setup?.Attribute("paperWidth")); Assert.Null(setup?.Attribute("paperHeight"));
        });
    }

    [Theory]
    [InlineData("8.2681in", "11.6929in", false)]
    [InlineData("8.2717in", "11.6929in", true)]
    [InlineData("8.2680in", "11.6929in", true)]
    [InlineData("4.1252in", "9.5in", false)]
    public async Task CustomPaperDoesNotUseUnqualifiedCalcAliases(string width, string height, bool calc)
    {
        using var input = Input($"fo:page-width=\"{width}\" fo:page-height=\"{height}\"", "", "");
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        await Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData("4.1374in", "5.8272in")]
    [InlineData("9.839in", "13.898in")]
    [InlineData("6.3819in", "9.0161in")]
    [InlineData("9.0193in", "12.7563in")]
    [InlineData("4.4917in", "6.378in")]
    [InlineData("10.1181in", "14.3307in")]
    [InlineData("9.8425in", "13.9366in")]
    [InlineData("4.1283in", "9.5in")]
    public async Task CalcPaperAliasesDoNotRoundNearbyOrAmbiguousPaperSizes(string width, string height)
    {
        using var input = Input($"fo:page-width=\"{width}\" fo:page-height=\"{height}\"", "", "");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData("1in")]
    [InlineData("72pt")]
    [InlineData("6pc")]
    [InlineData("2.54cm")]
    [InlineData("25.4mm")]
    public async Task SpecificMarginsOverrideShorthandIndependentlyOfAttributeOrder(string length)
    {
        using var input = Input(Letter + " fo:margin-left=\"" + length + "\"", "", "");
        await Check(input, zip => { var margin = Sheet(zip).Element(S + "pageMargins"); Assert.Equal(1, (double?)margin?.Attribute("left")); Assert.Equal(.5, (double?)margin?.Attribute("right")); Assert.Equal(0, (double?)margin?.Attribute("header")); Assert.Equal(0, (double?)margin?.Attribute("footer")); });
    }

    [Theory]
    [InlineData("LibreOffice/26.8.2.2", "", false, CalcMargin, CalcMargin, CalcMargin, CalcMargin)]
    [InlineData("LibreOffice/26.8.2.2", "fo:margin-top=\"0in\"", false, CalcMargin, CalcMargin, 0, CalcMargin)]
    [InlineData("LibreOffice/26.8.2.2", "fo:margin=\"0in\"", false, 0, 0, 0, 0)]
    [InlineData("LibreOffice/26.8.2.2", "fo:margin-top=\"0in\"", true, 0, .5, 0, .3)]
    [InlineData("Other ODF producer", "", false, 0, 0, 0, 0)]
    public async Task CalcPageMarginDefaultsRespectExplicitAndInheritedEdges(string generator, string properties,
        bool inherited, double left, double right, double top, double bottom)
    {
        var styles = Definitions(properties);
        if (inherited)
        {
            styles = styles.Replace("<office:styles>", """
                <office:styles><style:default-page-layout>
                  <style:page-layout-properties fo:margin-top="0.4in" fo:margin-right="0.5in" fo:margin-bottom="0.3in"/>
                </style:default-page-layout>
                """, StringComparison.Ordinal);
        }
        using var input = SpreadsheetStyleTests.Package(styles, "",
            "<table:table table:name=\"Sheet\" table:style-name=\"Base\"/>");
        MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>");
        await Check(input, zip =>
        {
            var margins = Sheet(zip).Element(S + "pageMargins");
            Assert.Equal(left, (double?)margins?.Attribute("left"));
            Assert.Equal(right, (double?)margins?.Attribute("right"));
            Assert.Equal(top, (double?)margins?.Attribute("top"));
            Assert.Equal(bottom, (double?)margins?.Attribute("bottom"));
            Assert.Equal(0, (double?)margins?.Attribute("header"));
            Assert.Equal(0, (double?)margins?.Attribute("footer"));
        });
    }

    private const double CalcMargin = 2.0 / 2.54;

    [Theory]
    [InlineData("style:scale-to=\"85%\"", "0", "85", null, null)]
    [InlineData("style:scale-to-X=\"1\" style:scale-to-Y=\"2\"", "1", "100", "1", "2")]
    [InlineData("style:scale-to-X=\"3\"", "1", "100", "3", "0")]
    [InlineData("style:scale-to-Y=\"4\"", "1", "100", "0", "4")]
    [InlineData("style:scale-to-pages=\"1\"", "1", "100", "1", "1")]
    public async Task ScalingModesPreserveNativeModeAndIndependentAxisLimits(string properties, string fit, string scale, string? width, string? height)
    {
        using var input = Input(Letter + " " + properties, "", "");
        await Check(input, zip =>
        {
            var sheet = Sheet(zip); var setup = sheet.Element(S + "pageSetup");
            Assert.Equal(fit, (string?)sheet.Element(S + "sheetPr")?.Element(S + "pageSetUpPr")?.Attribute("fitToPage"));
            Assert.Equal(scale, (string?)setup?.Attribute("scale")); Assert.Equal(width, (string?)setup?.Attribute("fitToWidth")); Assert.Equal(height, (string?)setup?.Attribute("fitToHeight"));
            Assert.Null(setup?.Attribute("usePrinterDefaults"));
        });
    }

    [Theory]
    [InlineData(Letter, "A1:A104", "", true)]
    [InlineData(Letter, "A1:B104", "", false)]
    [InlineData(Letter, "A1:A50 A51:A104", "", false)]
    [InlineData(Letter, null, "", false)]
    [InlineData(Letter, "A1:A104", "style:print=\"annotations objects charts drawings zero-values\"", false)]
    [InlineData("fo:page-width=\"21cm\" fo:page-height=\"29.7cm\"", "A1:A104", "", false)]
    public async Task TwoPageTotalKeepsDiagnosedFittingOnlyForItsQualifiedPrintArea(string paper, string? range, string other, bool fit)
    {
        var attributes = range is null ? "" : $"table:print-ranges=\"{range}\"";
        using var source = Input($"{paper} style:scale-to-pages=\"2\" {other}", attributes, "");
        await Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("styles.xml", diagnostic.Part);
        Assert.Contains("two-page total", diagnostic.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = Sheet(zip); var setup = sheet.Element(S + "pageSetup");
        Assert.Equal(fit ? "1" : "0", (string?)sheet.Element(S + "sheetPr")?.Element(S + "pageSetUpPr")?.Attribute("fitToPage"));
        Assert.Equal(fit ? "1" : null, (string?)setup?.Attribute("fitToWidth"));
        Assert.Equal(fit ? "2" : null, (string?)setup?.Attribute("fitToHeight"));
        Assert.Equal("100", (string?)setup?.Attribute("scale"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task PrintOptionsAndTablePageNumberOverrideTheirInheritedPageLayout()
    {
        using var input = Input(Letter + " style:print-page-order=\"ltr\" style:table-centering=\"horizontal\" style:first-page-number=\"9\" style:print=\"headers grid annotations objects charts drawings zero-values\"", "table:print=\"true\"", "<style:table-properties style:page-number=\"auto\"/>");
        await Check(input, zip =>
        {
            var sheet = Sheet(zip); var options = sheet.Element(S + "printOptions"); var setup = sheet.Element(S + "pageSetup");
            foreach (var name in new[] { "headings", "gridLines", "gridLinesSet", "horizontalCentered" }) { Assert.Equal("1", (string?)options?.Attribute(name)); }
            Assert.Equal("0", (string?)options?.Attribute("verticalCentered")); Assert.Equal("overThenDown", (string?)setup?.Attribute("pageOrder")); Assert.Equal("atEnd", (string?)setup?.Attribute("cellComments"));
            Assert.Equal("0", (string?)setup?.Attribute("useFirstPageNumber")); Assert.Null(setup?.Attribute("firstPageNumber")); Assert.Equal("value", sheet.Descendants(S + "t").Single().Value);
        });
    }

    [Fact]
    public async Task ATableMayOverrideTheFirstPageWithZero()
    {
        using var input = Input(Letter + " style:first-page-number=\"9\"", "", "<style:table-properties style:page-number=\"0\"/>");
        await Check(input, zip =>
        {
            var setup = Sheet(zip).Element(S + "pageSetup"); Assert.Equal("0", (string?)setup?.Attribute("firstPageNumber"));
            Assert.Equal("1", (string?)setup?.Attribute("useFirstPageNumber"));
        });
    }

    [Fact]
    public async Task PrintAreaUnionsQuoteSheetIdentityAndRetainCellsOutsideTheArea()
    {
        using var input = Input(Letter, "table:print-ranges=\"$'Plan O''Brien 🧮'.$C$9:$'Plan O''Brien 🧮'.$B$2 'Plan O''Brien 🧮'.E1\"", "");
        await Check(input, zip =>
        {
            var defined = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "definedName").Single();
            Assert.Equal("_xlnm.Print_Area", (string?)defined.Attribute("name")); Assert.Equal("0", (string?)defined.Attribute("localSheetId"));
            Assert.Equal("'Plan O''Brien 🧮'!$B$2:$C$9,'Plan O''Brien 🧮'!$E$1", defined.Value); Assert.Equal("value", Sheet(zip).Descendants(S + "t").Single().Value);
        });
    }

    [Theory]
    [InlineData("fo:page-width=\"0in\"")]
    [InlineData("fo:margin-left=\"-1in\"")]
    [InlineData("style:print-orientation=\"sideways\"")]
    [InlineData("style:scale-to=\"85%\" style:scale-to-X=\"1\"")]
    [InlineData("style:scale-to-X=\"0\"")]
    [InlineData("style:scale-to-X=\"++1\"")]
    [InlineData("style:first-page-number=\"auto\"")]
    [InlineData("style:first-page-number=\"0\"")]
    public async Task MalformedPrintPropertiesFailAndRefund(string property)
    { using var input = Input(property, "", ""); await Reject(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("A0")]
    [InlineData("A1:B")]
    [InlineData("'unclosed.A1")]
    [InlineData("A1:B2:C3")]
    public async Task MalformedPrintRangesFailAndRefund(string range)
    { using var input = Input(Letter, "table:print-ranges=\"" + range + "\"", ""); await Reject(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("XFE1")]
    [InlineData("A1048577")]
    public async Task PrintRangeTargetBoundsRemainFormatFailures(string range)
    { using var input = Input(Letter, "table:print-ranges=\"" + range + "\"", ""); await Reject(input, ConversionFailure.UnsupportedInput); }

    [Theory]
    [InlineData("style:scale-to-X=\"32768\"")]
    [InlineData("style:first-page-number=\"999999999999999999999\"")]
    public async Task PrintCountsBeyondTheNativeRangeFailAsFormatLimits(string properties)
    { using var input = Input(Letter + " " + properties, "", ""); await Reject(input, ConversionFailure.UnsupportedInput); }

    [Theory]
    [InlineData("style:scale-to-pages=\"2\"")]
    [InlineData("style:scale-to=\"85.5%\"")]
    [InlineData("style:print=\"objects charts drawings\"")]
    public async Task UnrepresentablePrintPoliciesRequireLossPermissionAndKeepCellData(string properties)
    {
        using var input = Input(Letter + " " + properties, "", ""); await Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal("value", Sheet(zip).Descendants(S + "t").Single().Value);
    }

    [Fact]
    public async Task CustomPaperRetainsStandardMeasurementsOnlyWithExplicitLossPermission()
    {
        using var input = Input("fo:page-width=\"+9.in\" fo:page-height=\"6in\" style:print-orientation=\"landscape\"", "", "");
        await Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, d => d.Message.Contains("Excel ignores", StringComparison.Ordinal)); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var setup = Sheet(zip).Element(S + "pageSetup");
        Assert.Null(setup?.Attribute("paperSize")); Assert.Equal("6in", (string?)setup?.Attribute("paperWidth")); Assert.Equal("9in", (string?)setup?.Attribute("paperHeight"));
        Assert.Equal("value", Sheet(zip).Descendants(S + "t").Single().Value);
        // The published transitional XSD permits these attributes; the SDK's
        // legacy pageSetup model rejects them. Independent XSD evidence is separate.
    }

    internal static XElement Sheet(ZipArchive zip) => SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Root ?? throw new InvalidDataException();
    internal static async Task Reject(MemoryStream input, ConversionFailure failure)
    {
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var output = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(failure, error.Failure); Assert.Equal(0, budget.Current);
    }
    private static async Task Check(MemoryStream input, Action<ZipArchive> verify)
    {
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); verify(zip);
    }
}

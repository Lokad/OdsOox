using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetViewTests;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetGridColorTests
{
    [Theory]
    [InlineData(-1, false)] [InlineData(-1, true)]
    [InlineData(0, false)] [InlineData(0, true)]
    [InlineData(16777215, false)] [InlineData(16777215, true)]
    [InlineData(12632256, false)] [InlineData(12632256, true)]
    [InlineData(1193046, false)] [InlineData(1193046, true)]
    public async Task ConfigurationAndWindowColorsRetainAutomaticOrExactRgbState(int color, bool window)
    {
        using var input = Source(window ? "" : Item("GridColor", "int", color.ToString(System.Globalization.CultureInfo.InvariantCulture)), window ? Views(View(Item("GridColor", "int", color.ToString(System.Globalization.CultureInfo.InvariantCulture)), "")) : "");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var view = Read(zip).Descendants(S + "sheetView").Single(); var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        if (color == -1) { Assert.Null(view.Attribute("defaultGridColor")); Assert.Null(view.Attribute("colorId")); Assert.Null(styles.Root?.Element(S + "colors")); }
        else
        {
            Assert.Equal("0", (string?)view.Attribute("defaultGridColor"));
            var palette = styles.Descendants(S + "indexedColors").Single().Elements().ToArray(); Assert.Equal(64, palette.Length);
            Assert.Equal("00" + color.ToString("X6", System.Globalization.CultureInfo.InvariantCulture), (string?)palette[(int?)view.Attribute("colorId") ?? -1].Attribute("rgb"));
        }
        CheckCells(zip);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ViewOverridesAutomaticResetsAndSharedColorsIgnoreSettingsOrder(bool configurationFirst)
    {
        var configuration = Item("GridColor", "int", "1193046");
        var views = Views(View("", "") + View(Item("GridColor", "int", "-1"), "") + View(Item("GridColor", "int", "654321"), "") + View("", ""));
        using var input = Source(configuration, views, configurationFirst); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var native = Read(zip).Descendants(S + "sheetView").ToArray();
        Assert.Equal(new string?[] { "0", null, "1", "0" }, native.Select(v => (string?)v.Attribute("colorId")));
        Assert.Equal("00123456", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "rgbColor").First().Attribute("rgb")); CheckCells(zip);
    }

    [Fact]
    public async Task NativePaletteLimitCountsDistinctFinalViewColors()
    {
        var distinct = string.Concat(Enumerable.Range(0, 64).Select(n => View(Item("GridColor", "int", n.ToString(System.Globalization.CultureInfo.InvariantCulture)), "")));
        var views = Views(distinct + View(Item("GridColor", "int", "0"), ""));
        using var input = Source(Item("GridColor", "int", "2000000"), views); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(65, Read(zip).Descendants(S + "sheetView").Count()); Assert.Equal("63", (string?)Read(zip).Descendants(S + "sheetView").ElementAt(63).Attribute("colorId"));
        input.Position = 0;
        var settings = Views(distinct + View(Item("GridColor", "int", "64"), ""));
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var oversized = Source(Item("GridColor", "int", "2000000"), settings); using var bytes = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(oversized, bytes, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("")] [InlineData("1.5")] [InlineData("2147483648")] [InlineData("-2147483649")] [InlineData("&#xA0;0")]
    public async Task MalformedIntegerColorsFailUnderBothPolicies(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(Item("GridColor", "int", value), ""); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("settings.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("type")] [InlineData("duplicate-configuration")] [InlineData("duplicate-view")] [InlineData("nested")]
    public async Task TypedUniqueScalarContractsApplyToColors(string mutation)
    {
        var item = Item("GridColor", "int", "123");
        using var input = Source(mutation == "type" ? Item("GridColor", "string", "123") : mutation == "nested" ? Item("GridColor", "int", "<c:config-item/>") : mutation == "duplicate-configuration" ? item + item : "", mutation == "duplicate-view" ? Views(View(item + item, "")) : "");
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("-2")] [InlineData("16777216")]
    public async Task UnqualifiedAlphaColorsNeedLossAndDoNotDiscardCellData(string color)
    {
        using var input = Source(Item("GridColor", "int", color), ""); await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("alpha", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); CheckCells(zip);
        using var baseline = Source("", ""); using var expected = await SpreadsheetFormulaTests.Convert(baseline); Assert.Equal(expected.ToArray(), output.ToArray());
    }

    [Fact]
    public async Task HiddenGridsRetainTheirColorForLaterDisplay()
    {
        using var input = Source(Item("GridColor", "int", "1193046") + Item("ShowGrid", "boolean", "false"), "");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var view = Read(zip).Descendants(S + "sheetView").Single();
        Assert.Equal("0", (string?)view.Attribute("showGridLines")); Assert.Equal("0", (string?)view.Attribute("defaultGridColor")); Assert.Equal("0", (string?)view.Attribute("colorId")); CheckCells(zip);
    }

    [Fact]
    public async Task AnUnqualifiedPerSheetSourceColorDoesNotHideTheQualifiedWindowColor()
    {
        using var input = Source(Item("GridColor", "int", "1193046"), Views(View("", Item("GridColor", "int", "654321"))));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("00123456", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml").Descendants(S + "rgbColor").First().Attribute("rgb")); CheckCells(zip);
    }

    [Fact]
    public async Task GridColorAdmissionsAndCancellationRefundTheBorrowedRoot()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("grid-colors.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    internal static string Views(string entries) => "<c:config-item-set c:name=\"v:view-settings\"><c:config-item-map-indexed c:name=\"Views\">" + entries + "</c:config-item-map-indexed></c:config-item-set>";
    private static MemoryStream Source(string configuration, string views) => Source(configuration, views, true);
    private static MemoryStream Source(string configuration, string views, bool configurationFirst)
    {
        var group = "<c:config-item-set c:name=\"v:configuration-settings\">" + configuration + "</c:config-item-set>";
        return SpreadsheetConfigurationTests.Source(configurationFirst ? group + views : views + group, true);
    }
    private static void CheckCells(ZipArchive zip)
    {
        var cells = Read(zip).Descendants(S + "c").ToArray(); Assert.Equal("7", cells[0].Element(S + "v")?.Value);
        Assert.Equal("A1*2", cells[1].Element(S + "f")?.Value); Assert.Equal("99", cells[1].Element(S + "v")?.Value);
    }
}

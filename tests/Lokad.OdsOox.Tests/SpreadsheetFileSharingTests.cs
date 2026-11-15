using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SpreadsheetViewTests;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFileSharingTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReadOnlyRecommendationAndModifyPasswordRemainIndependent(bool recommended, bool password)
    {
        using var input = Source(Item("LoadReadonly", "boolean", recommended ? "true" : "false")
            + Item("ModifyPasswordHash", "int", password ? "55975" : "0"));
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var workbook = Read(zip);
        Assert.Empty(FileSharingExpectations.Check(workbook, Expected(recommended, password)));
        Assert.Null(workbook.Root?.Element(S + "workbookProtection")); Assert.Null(workbook.Root?.Element(S + "bookViews"));
        var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").ToArray();
        Assert.Equal("7", cells[0].Element(S + "v")?.Value); Assert.Equal("A1*2", cells[1].Element(S + "f")?.Value); Assert.Equal("99", cells[1].Element(S + "v")?.Value);
        Assert.Null(SpreadsheetPrintTests.Sheet(zip).Element(S + "sheetProtection"));
    }

    [Theory]
    [InlineData(1, "0001")]
    [InlineData(255, "00FF")]
    [InlineData(256, "0100")]
    [InlineData(65535, "FFFF")]
    public async Task LegacyVerifierRetainsEveryBitWithoutByteReversal(int source, string expected)
    {
        using var input = Source(Item("ModifyPasswordHash", "int", source.ToString(CultureInfo.InvariantCulture)));
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sharing = Read(zip).Descendants(S + "fileSharing").Single();
        Assert.Equal(expected, (string?)sharing.Attribute("reservationPassword")); Assert.Equal("Unknown", (string?)sharing.Attribute("userName"));
    }

    [Fact]
    public async Task AbsentAndExplicitInactiveSettingsProduceTheSameBytes()
    {
        using var missing = Source(""); using var baseline = await SpreadsheetFormulaTests.Convert(missing);
        foreach (var flags in new[] { Item("LoadReadonly", "boolean", "false"), Item("ModifyPasswordHash", "int", "0"),
            Item("ModifyPasswordHash", "int", " +000 ") + Item("LoadReadonly", "boolean", " 0 ") })
        {
            using var input = Source(flags); using var output = await SpreadsheetFormulaTests.Convert(input);
            Assert.Equal(baseline.ToArray(), output.ToArray());
        }
    }

    [Fact]
    public async Task XmlWhitespaceAliasesAndPropertyOrderProduceIdenticalBytes()
    {
        using var first = Source(Item("LoadReadonly", "boolean", "true") + Item("ModifyPasswordHash", "int", "55975"));
        using var second = Source(Item("ModifyPasswordHash", "int", " &#x9;+055975&#xD; ") + Item("LoadReadonly", "boolean", " &#xA;1 &#x9;"));
        using var left = await SpreadsheetFormulaTests.Convert(first); using var right = await SpreadsheetFormulaTests.Convert(second);
        Assert.Equal(left.ToArray(), right.ToArray());
    }

    [Theory]
    [InlineData("LoadReadonly", "int", "1")]
    [InlineData("LoadReadonly", "boolean", "True")]
    [InlineData("LoadReadonly", "boolean", "&#xA0;true")]
    [InlineData("ModifyPasswordHash", "short", "1")]
    [InlineData("ModifyPasswordHash", "int", "")]
    [InlineData("ModifyPasswordHash", "int", "1.0")]
    [InlineData("ModifyPasswordHash", "int", "0xDAA7")]
    [InlineData("ModifyPasswordHash", "int", "2147483648")]
    [InlineData("ModifyPasswordHash", "int", "&#xA0;55975")]
    [InlineData("LoadReadonly", "boolean", "<c:config-item/>")]
    public async Task MalformedTypedValuesFailUnderBothPolicies(string name, string type, string value)
    {
        using var input = Source(Item(name, type, value)); await Invalid(input);
    }

    [Theory]
    [InlineData("LoadReadonly", "boolean", "true")]
    [InlineData("ModifyPasswordHash", "int", "55975")]
    public async Task DuplicatePropertiesAreInvalidEvenWhenValuesAgree(string name, string type, string value)
    {
        using var input = Source(Item(name, type, value) + Item(name, type, value)); await Invalid(input);
    }

    [Theory]
    [InlineData("AutoCalculate")]
    [InlineData("ShowGrid")]
    [InlineData("ShowZeroValues")]
    [InlineData("HasColumnRowHeaders")]
    [InlineData("HasSheetTabs")]
    [InlineData("IsOutlineSymbolsSet")]
    public async Task ExistingConfigurationBooleansAlsoRequireXmlWhitespace(string name)
    {
        using var input = Source(Item(name, "boolean", "&#xA0;true")); await Invalid(input);
    }

    [Theory]
    [InlineData("ZoomValue", "int", "100")]
    [InlineData("ActiveSplitRange", "short", "0")]
    [InlineData("ShowGrid", "boolean", "true")]
    public async Task ExistingViewScalarsAlsoRequireXmlWhitespace(string name, string type, string value)
    {
        using var input = Input(Settings(View("", Item(name, type, "&#xA0;" + value))), 1);
        await Invalid(input);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("65536")]
    [InlineData("2147483647")]
    [InlineData("modern")]
    public async Task IncompatibleVerifiersRequireExplicitLossAndRetainTheRecommendation(string value)
    {
        var verifier = value == "modern" ? "<c:config-item-set c:name=\"ModifyPasswordInfo\"><c:config-item c:name=\"algorithm-name\" c:type=\"string\">PBKDF2</c:config-item></c:config-item-set>"
            : Item("ModifyPasswordHash", "int", value);
        using var input = Source(verifier + Item("LoadReadonly", "boolean", "true"));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics); Assert.Contains("password-to-modify verifier", warning.Message, StringComparison.Ordinal);
        Assert.Equal("settings.xml", warning.Part); Assert.Equal(0, budget.Current); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Empty(FileSharingExpectations.Check(Read(zip), Expected(true, false)));
        Assert.Equal("99", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Last().Element(S + "v")?.Value);
    }

    [Fact]
    public async Task UnmappedConfigurationDoesNotHideLaterFileSharingProperties()
    {
        using var input = Source(Item("Unknown", "boolean", "true") + Item("LoadReadonly", "boolean", "true") + Item("ModifyPasswordHash", "int", "55975"));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Empty(FileSharingExpectations.Check(Read(zip), Expected(true, true)));
    }

    [Fact]
    public async Task FileSharingAdmissionRefusalAndCancellationRefundTheBorrowedRoot()
    {
        using var input = Source(Item("LoadReadonly", "boolean", "true") + Item("ModifyPasswordHash", "int", "55975"));
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    internal static MemoryStream Source(string properties) => SpreadsheetConfigurationTests.Source(SpreadsheetConfigurationTests.Configuration(properties), true);
    private static XDocument Read(ZipArchive zip) => SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
    private static JsonElement Expected(bool recommended, bool password) => password
        ? JsonSerializer.SerializeToElement(new { readOnlyRecommended = recommended, modifyPassword = "secret" })
        : JsonSerializer.SerializeToElement(new { readOnlyRecommended = recommended });
    private static async Task Invalid(MemoryStream input)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("settings.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
        }
    }
}

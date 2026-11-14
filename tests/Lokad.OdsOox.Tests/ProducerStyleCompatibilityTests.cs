using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class ProducerStyleCompatibilityTests
{
    [Theory]
    [InlineData("header", "<style:background-image/>")]
    [InlineData("header", "<style:background-image></style:background-image>")]
    [InlineData("footer", "<style:background-image/>")]
    [InlineData("footer", "<style:background-image></style:background-image>")]
    public async Task EmptyPrintBackgroundsKeepTheExactNativePackageWithoutWarnings(string kind, string background)
    {
        using var plain = Header(kind, "");
        using var reset = Header(kind, background);
        using var expected = await SpreadsheetFormulaTests.Convert(plain);
        using var actual = await SpreadsheetFormulaTests.Convert(reset);
        Assert.Equal(expected.ToArray(), actual.ToArray());
        await SpreadsheetFormulaTests.Validate(actual);
        using var zip = new ZipArchive(actual, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Equal(SpreadsheetHeaderTests.Prefix + "keep", sheet.Descendants(SpreadsheetPrintTests.S + (kind == "header" ? "oddHeader" : "oddFooter")).Single().Value);
        Assert.Equal("body", sheet.Descendants(SpreadsheetPrintTests.S + "t").Single().Value);
    }

    [Theory]
    [InlineData("<style:background-image xlink:href=\"https://example.invalid/background.png\"/>")]
    [InlineData("<style:background-image><office:binary-data>AA==</office:binary-data></style:background-image>")]
    [InlineData("<style:background-image style:repeat=\"stretch\"/>")]
    public async Task BackgroundImageContentAndControlsRequireAnExplicitLossDiagnostic(string background)
    {
        using var input = Header("header", background);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, warning.Code);
        Assert.Equal("styles.xml", warning.Part);
        Assert.Equal("Print header/footer background images or image controls have no preservation mapping and are omitted.", warning.Message);
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(SpreadsheetHeaderTests.Prefix + "keep", SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Theory]
    [InlineData("<style:background-image/><style:background-image/>")]
    [InlineData("bad")]
    [InlineData("<style:background-image>bad</style:background-image>")]
    public async Task MalformedPrintBackgroundStructureFailsEvenWithLossPermission(string background)
    {
        using var input = Header("header", background);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.InvalidContent, error.Diagnostic.Code);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task OmittedNonnativeOutlineDefinitionsDoNotChangeNativeHeadingCountersOrBodyText()
    {
        using var input = Package("<text:h text:outline-level=\"1\">one</text:h><text:h text:outline-level=\"1\">two</text:h><text:p>keep</text:p>", "", Outline(true));
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal("Outline numbering definitions above level nine have no native DOCX mapping and are omitted.", warning.Message);
        await TextDocumentHeadingTests.Inspect(output.ToArray(), path =>
        {
            Assert.Equal(new[] { "1.", "2.", null }, DocumentNumbering.Labels(path));
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal(new[] { "one", "two", "keep" }, Read(zip, "word/document.xml").Descendants(W + "p").Select(Text));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActiveHeadingTenIsNeverLoweredOrOmittedInLossyMode(bool extraDefinition)
    {
        using var input = Package("<text:h text:outline-level=\"10\">retain-or-fail</text:h>", "", Outline(extraDefinition));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(extraDefinition ? 2 : 1, sink.Diagnostics.Count);
        Assert.Same(error.Diagnostic, sink.Diagnostics[^1]);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-10")]
    [InlineData("ten")]
    public async Task OutlineDefinitionsStillRequirePositiveIntegerLevels(string level)
    {
        using var input = Package("<text:p>keep</text:p>", "", "<office:styles><text:outline-style style:name=\"O\"><text:outline-level-style text:level=\"" + level + "\" style:num-format=\"1\"/></text:outline-style></office:styles>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Header(string kind, string background)
    {
        var geometry = "<style:" + kind + "-style><style:header-footer-properties svg:height=\"0.5in\" fo:" + (kind == "header" ? "margin-bottom" : "margin-top")
            + "=\"0.1in\" style:dynamic-spacing=\"false\">" + background + "</style:header-footer-properties></style:" + kind + "-style>";
        return SpreadsheetHeaderTests.Source("<style:" + kind + "><text:p>keep</text:p></style:" + kind + ">", geometry, "");
    }

    private static string Outline(bool extraDefinition) => "<office:styles><text:outline-style style:name=\"O\"><text:outline-level-style text:level=\"1\" style:num-format=\"1\" style:num-suffix=\".\"/>"
        + (extraDefinition ? "<text:outline-level-style text:level=\"10\" style:num-format=\"1\"/>" : "") + "</text:outline-style></office:styles>";
}

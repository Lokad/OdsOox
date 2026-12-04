using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentPageBackgroundTests
{
    private const string First = """<text:p text:style-name="First">First page</text:p>""";
    private const string Second = """<text:p text:style-name="Second">Second page</text:p>""";
    private const string Writer = "LibreOffice/26.8.2.2";
    private const string DefaultShading = """
        <style:default-style style:family="paragraph"><style:paragraph-properties fo:background-color="#c194d5"/></style:default-style>
        """;

    [Theory]
    [InlineData("#a1B2c3", "#A1B2C3", null, true, "A1B2C3")]
    [InlineData(null, null, "#a1B2c3", true, "A1B2C3")]
    [InlineData("#a1B2c3", "#4e859c", null, false, "A1B2C3")]
    [InlineData("transparent", "transparent", "#a1B2c3", true, null)]
    [InlineData("#ffffff", null, null, false, "FFFFFF")]
    public async Task OnlySelectedEffectiveColorsChooseTheDocumentBackground(
        string? first, string? second, string? fallback, bool useSecond, string? expected)
    {
        using var source = Input(first, second, fallback, useSecond ? First + Second : First);
        using var zip = Open(await ConvertBytes(source));
        var document = Read(zip, "word/document.xml");
        Assert.Equal(useSecond ? new[] { "First page", "Second page" } : ["First page"], document.Descendants(W + "p").Select(Text));
        Assert.Equal(useSecond ? 2 : 1, document.Descendants(W + "sectPr").Count());
        AssertBackground(zip, document, expected);
    }

    [Theory]
    [InlineData("#a1B2c3", "#4e859c")]
    [InlineData(null, "#4e859c")]
    [InlineData("#a1B2c3", "transparent")]
    public async Task MixedPageFillsWarnOnceAndKeepTheOriginalPages(string? first, string? second)
    {
        using var source = Input(first, second, null, First + Second + First);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("different background colors", error.Diagnostic.Message);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));

        source.Position = 0;
        sink.Diagnostics.Clear();
        using var zip = Open(await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        var document = Read(zip, "word/document.xml");
        Assert.Equal(new[] { "First page", "Second page", "First page" }, document.Descendants(W + "p").Select(Text));
        Assert.Equal(new int?[] { 12240, 12960, 12240 }, document.Descendants(W + "pgSz").Select(n => (int?)n.Attribute(W + "w")));
        AssertBackground(zip, document, null);
    }

    [Fact]
    public async Task AnEmptyDocumentUsesTheSelectedStandardMasterColor()
    {
        using var source = Input("#a1B2c3", "#4e859c", null, "");
        using var zip = Open(await ConvertBytes(source));
        AssertBackground(zip, Read(zip, "word/document.xml"), "A1B2C3");
    }

    [Fact]
    public async Task AnExplicitPageSequenceIncludesItsBlankPageColors()
    {
        const string pages = """
            <text:page-sequence><text:page text:master-page-name="Standard"/><text:page text:master-page-name="Other"/></text:page-sequence>
            """;
        using var source = Input("#a1B2c3", "#4e859c", null, pages);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var zip = Open(await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("different background colors", Assert.Single(sink.Diagnostics).Message);
        var document = Read(zip, "word/document.xml");
        Assert.Equal(2, document.Descendants(W + "sectPr").Count());
        AssertBackground(zip, document, null);
    }

    [Fact]
    public async Task MalformedColorFailsEvenOnAnUnselectedMaster()
    {
        using var source = Input(null, "#invalid", null, First);
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("page background color", error.Diagnostic.Message);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("#123456", "123456")]
    public async Task EmptyImageResetsOnlyTheInheritedPageColor(string? local, string? expected)
    {
        const string empty = """
            <style:background-image style:repeat="stretch">
              <!-- An explicit reset has no image source. -->
            </style:background-image>
            """;
        using var source = Input(local, null, "#abcdef", First, empty, "");
        using var zip = Open(await ConvertBytes(source));
        AssertBackground(zip, Read(zip, "word/document.xml"), expected);
    }

    [Theory]
    [InlineData("#a1B2c3", """draw:fill="solid" draw:fill-color="#A1B2C3" draw:opacity="100%" """, "", "A1B2C3")]
    [InlineData(null, """draw:fill-color="#a1b2c3" draw:fill="solid" """, "<style:background-image/>", "A1B2C3")]
    [InlineData("#a1B2c3", """draw:fill="solid" """, "", "A1B2C3")]
    [InlineData("#a1B2c3", """draw:fill-color="#a1b2c3" """, "", "A1B2C3")]
    [InlineData(null, """draw:fill="none" draw:fill-color="#a1b2c3" """, "", null)]
    public async Task WriterDrawingFillsResolveToTheEditablePageColor(string? legacy, string attributes, string content, string? expected)
    {
        using var source = Input(legacy, null, "#abcdef", First, content, attributes);
        using var zip = Open(await ConvertBytes(source));
        AssertBackground(zip, Read(zip, "word/document.xml"), expected);
    }

    [Theory]
    [InlineData("#a1B2c3", """draw:fill="solid" draw:fill-color="#123456" """, "Conflicting legacy and drawing", "123456")]
    [InlineData("#a1B2c3", """draw:fill="none" """, "Conflicting legacy and drawing", null)]
    [InlineData("#a1B2c3", """draw:opacity="50%" """, "cannot retain drawing fill opacity", "A1B2C3")]
    [InlineData("#a1B2c3", """draw:fill="solid" draw:fill-color="#123456" draw:opacity="0%" """, "cannot retain drawing fill opacity", null)]
    [InlineData("#a1B2c3", """draw:fill="gradient" """, "no qualified solid color", "A1B2C3")]
    [InlineData(null, """draw:fill-color="#123456" """, "no qualified solid color", "ABCDEF")]
    public async Task UnrepresentableWriterFillsDiagnoseTheChosenFallback(string? legacy, string attributes, string message, string? expected)
    {
        using var source = Input(legacy, null, "#abcdef", First, "", attributes);
        await AssertBackgroundLoss(source, message, expected);
    }

    [Theory]
    [InlineData(null, "#3162A9", "50%", "98B1D4", "blends the color against white")]
    [InlineData("#ac3c18", "#AC3C18", "25%", "EACEC5", "blends the color against white")]
    [InlineData("#449922", "#3162A9", "50%", "3162A9", "keeps the drawing color")]
    public async Task ExplicitTranslucentPageColorsBlendOnlyWithoutCompetingPaint(string? legacy, string color, string opacity, string expected, string message)
    {
        var attributes = $"""draw:fill="solid" draw:fill-color="{color}" draw:opacity="{opacity}" """;
        using var source = Input(legacy, null, null, First, "", attributes);
        await AssertBackgroundLoss(source, message, expected);
    }

    [Theory]
    [InlineData("""<style:background-image xmlns:l="http://www.w3.org/1999/xlink" l:href="https://example.invalid/background.png"/>""")]
    [InlineData("""<style:background-image><office:binary-data>AQID</office:binary-data></style:background-image>""")]
    public async Task ActiveImageLossPreservesTheInheritedSolidFallback(string image)
    {
        using var source = Input(null, null, "#abcdef", First, image, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("background-image", error.Diagnostic.Message);

        source.Position = 0;
        sink.Diagnostics.Clear();
        using var zip = Open(await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        AssertBackground(zip, Read(zip, "word/document.xml"), "ABCDEF");
    }

    [Theory]
    [InlineData("", """draw:fill="solid" draw:fill-color="#168654" """, "168654")]
    [InlineData("#168654", """draw:fill="solid" draw:fill-color="#168654" draw:background-size="full" """, "168654")]
    [InlineData("#168654", """draw:background-size="full" """, "168654")]
    [InlineData("transparent", """draw:fill="none" draw:fill-color="#168654" """, null)]
    public async Task ALinkedFullPageFillResolvesToTheNativeBackground(string legacy, string attributes, string? expected)
    {
        using var source = BoundInput(legacy, "Fill", null, DrawingPage("Fill", attributes), "", First);
        using var zip = Open(await ConvertBytes(source));
        AssertBackground(zip, Read(zip, "word/document.xml"), expected);
    }

    [Theory]
    [InlineData("""draw:fill="solid" draw:fill-color="#168654" """, "Conflicting layout and master-page", "168654")]
    [InlineData("""draw:fill="none" """, "Conflicting layout and master-page", null)]
    [InlineData("""draw:background-size="border" """, "inside the page borders", null)]
    [InlineData("""draw:opacity="50%" """, "cannot retain drawing fill opacity", "D44638")]
    public async Task LinkedFallbacksFollowTheBoundStyle(string attributes, string message, string? expected)
    {
        using var source = BoundInput("#d44638", "Fill", null, DrawingPage("Fill", attributes), "", First + First);
        await AssertBackgroundLoss(source, message, expected);
    }

    [Fact]
    public async Task MastersSharingOneLayoutKeepDistinctResolvedFills()
    {
        var fills = DrawingPage("Warm", """draw:fill="solid" draw:fill-color="#F5CE8D" """)
            + DrawingPage("Green", """draw:fill="solid" draw:fill-color="#168654" """);
        using var source = BoundInput("", "Warm", "Green", fills, "", First + Second);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var zip = Open(await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("different background colors", Assert.Single(sink.Diagnostics).Message);
        var document = Read(zip, "word/document.xml");
        Assert.Equal(new[] { "First page", "Second page" }, document.Descendants(W + "p").Select(Text));
        Assert.Equal(2, document.Descendants(W + "sectPr").Count());
        AssertBackground(zip, document, null);
    }

    [Fact]
    public async Task ALinkedFillInTheNamedScopeDiagnosesTheLayoutFallback()
    {
        var named = DrawingPage("Fill", """draw:fill="solid" draw:fill-color="#168654" """);
        using var source = BoundInput("#d44638", "Fill", null, "", named, First);
        await AssertBackgroundLoss(source, "outside the automatic style scope", "D44638");
    }

    [Theory]
    [InlineData("", "missing or outside")]
    [InlineData("""<style:style style:name="Fill" style:family="paragraph"/>""", "missing or outside")]
    [InlineData("""
        <style:style style:name="Fill" style:family="drawing-page"/>
        <style:style style:name="Fill" style:family="drawing-page"/>
        """, "identity is duplicated")]
    public async Task InvalidDrawingPageBindingsAreErrors(string definitions, string message)
    {
        using var source = BoundInput("", "Fill", null, definitions, "", First);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains(message, error.Diagnostic.Message);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData(Writer, "", """draw:background-size="full" """, "C194D5")]
    [InlineData("OtherEditor", "", """draw:background-size="full" """, null)]
    [InlineData(Writer, "transparent", """draw:fill="none" """, "C194D5")]
    [InlineData(Writer, "#168654", """draw:background-size="full" """, "168654")]
    public async Task WriterParagraphDefaultPaintFillsThePageBehindParagraphShading(string generator, string legacy,
        string attributes, string? expected)
    {
        using var source = BoundInput(legacy, "Fill", null, DrawingPage("Fill", attributes), DefaultShading, First);
        MetadataTestPackages.WithMetadata(source, $"<meta:generator>{generator}</meta:generator>");
        using var zip = Open(await ConvertBytes(source));
        AssertBackground(zip, Read(zip, "word/document.xml"), expected);
        Assert.Contains(Read(zip, "word/styles.xml").Descendants(W + "shd"), shd => (string?)shd.Attribute(W + "fill") == "C194D5");
    }

    [Fact]
    public async Task WriterParagraphDefaultPaintAlsoAppliesWithoutPageLayouts()
    {
        using var source = Package("<text:p>Body</text:p>", "", "<office:styles>" + DefaultShading + "</office:styles>");
        MetadataTestPackages.WithMetadata(source, $"<meta:generator>{Writer}</meta:generator>");
        using var zip = Open(await ConvertBytes(source));
        AssertBackground(zip, Read(zip, "word/document.xml"), "C194D5");
    }

    [Theory]
    [InlineData("""draw:opacity="0%" """, "cannot retain drawing fill opacity")]
    [InlineData("""draw:background-size="border" """, "inside the page borders")]
    public async Task ADrawnFillCanSuppressWriterParagraphDefaultPaint(string attributes, string diagnostic)
    {
        using var source = BoundInput("", "Fill", null, DrawingPage("Fill", """draw:fill="solid" draw:fill-color="#168654" """ + attributes), DefaultShading, First);
        MetadataTestPackages.WithMetadata(source, $"<meta:generator>{Writer}</meta:generator>");
        await AssertBackgroundLoss(source, diagnostic, null);
    }

    [Theory]
    [InlineData("true")]
    [InlineData(" 0 ")]
    public async Task BackgroundPrintFlagsAreDormantWhenOnlyAnUnusedMasterPaints(string value)
    {
        var fills = DrawingPage("Clear", """draw:fill="none" """) + DrawingPage("Unused", """draw:fill="solid" draw:fill-color="#168654" """);
        using var baseline = BoundInput("", "Clear", "Unused", fills, "", First);
        using var source = BoundInput("", "Clear", "Unused", fills, "", First);
        SetPrintSettings(baseline, "");
        SetPrintSettings(source, PrintFlag(value));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await DocumentSettingsTests.Convert(baseline, UnsupportedContentHandling.Strict, sink),
            await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("true", "#ffffff", "", "FFFFFF")]
    [InlineData("false", "transparent", DefaultShading, "C194D5")]
    public async Task NativePagePaintKeepsThePrintPolicyDiagnostic(string value, string legacy, string named, string color)
    {
        using var source = BoundInput(legacy, "Fill", null, DrawingPage("Fill", """draw:background-size="full" """), named, First);
        SetPrintSettings(source, PrintFlag(value));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("PrintPageBackground", error.Diagnostic.Message);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
        source.Position = 0;
        sink.Diagnostics.Clear();
        using var zip = Open(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        AssertBackground(zip, Read(zip, "word/document.xml"), color);
    }

    [Theory]
    [InlineData("""draw:background-size="border" """, "inside the page borders", true)]
    [InlineData("""draw:opacity="0%" """, "cannot retain drawing fill opacity", false)]
    public async Task AnOmittedWordFillCanStillHaveSourcePrintPaint(string attributes, string firstDiagnostic, bool prints)
    {
        using var source = BoundInput("", "Fill", null, DrawingPage("Fill", """draw:fill="solid" draw:fill-color="#168654" """ + attributes), DefaultShading, First);
        SetPrintSettings(source, PrintFlag("true"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var zip = Open(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(prints ? 2 : 1, sink.Diagnostics.Count);
        Assert.Contains(firstDiagnostic, sink.Diagnostics[0].Message);
        if (prints) { Assert.Contains("PrintPageBackground", sink.Diagnostics[1].Message); }
        AssertBackground(zip, Read(zip, "word/document.xml"), null);
    }

    [Fact]
    public async Task AnOmittedImageKeepsThePrintPolicyDiagnostic()
    {
        const string image = """<style:background-image><office:binary-data>AQID</office:binary-data></style:background-image>""";
        using var source = Input(null, null, null, First, image, "");
        SetPrintSettings(source, PrintFlag("false"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var zip = Open(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Collection(sink.Diagnostics,
            d => Assert.Contains("background-image", d.Message),
            d => Assert.Contains("PrintPageBackground", d.Message));
        AssertBackground(zip, Read(zip, "word/document.xml"), null);
    }

    [Fact]
    public async Task ReachableAutomaticMasterPaintKeepsThePrintPolicyDiagnostic()
    {
        using var source = Package("<text:p>Body</text:p>", "", """
            <office:automatic-styles>
              <style:page-layout style:name="Blank"><style:page-layout-properties/></style:page-layout>
              <style:page-layout style:name="Green"><style:page-layout-properties fo:background-color="#168654"/></style:page-layout>
            </office:automatic-styles>
            <office:master-styles>
              <style:master-page style:name="Standard" style:page-layout-name="Blank" style:next-style-name="Other"/>
              <style:master-page style:name="Other" style:page-layout-name="Green" style:next-style-name="Standard"/>
            </office:master-styles>
            """);
        SetPrintSettings(source, PrintFlag("true"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var zip = Open(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains(sink.Diagnostics, d => d.Part == "settings.xml" && d.Message.Contains("PrintPageBackground", StringComparison.Ordinal));
        AssertBackground(zip, Read(zip, "word/document.xml"), null);
    }

    [Theory]
    [InlineData("string", "true", false)]
    [InlineData("boolean", "sometimes", false)]
    [InlineData("boolean", "true", true)]
    public async Task DormantPrintFlagsMustStillBeValidAndUnique(string type, string value, bool duplicate)
    {
        using var source = Package("<text:p>Body</text:p>", "", "");
        var item = DocumentSettingsTests.Item("PrintPageBackground", type, value);
        SetPrintSettings(source, duplicate ? item + item : item);
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, new()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static string PrintFlag(string value) => DocumentSettingsTests.Item("PrintPageBackground", "boolean", value);

    private static void SetPrintSettings(MemoryStream source, string flag) => DocumentSettingsTests.AddSettings(source,
        DocumentSettingsTests.Group("configuration-settings", DocumentSettingsTests.Item("ChartAutoUpdate", "boolean", "false") + flag));

    private static async Task AssertBackgroundLoss(MemoryStream source, string message, string? expected)
    {
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains(message, error.Diagnostic.Message);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));

        source.Position = 0;
        sink.Diagnostics.Clear();
        using var zip = Open(await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        AssertBackground(zip, Read(zip, "word/document.xml"), expected);
    }

    private static string DrawingPage(string name, string attributes) => $"""
        <style:style style:name="{name}" style:family="drawing-page"><style:drawing-page-properties {attributes}/></style:style>
        """;

    private static MemoryStream BoundInput(string legacy, string first, string? second, string automatic, string named, string body)
    {
        const string styles = """
            <style:style style:name="First" style:family="paragraph" style:master-page-name="Standard"/>
            <style:style style:name="Second" style:family="paragraph" style:master-page-name="Other"/>
            """;
        var background = legacy.Length == 0 ? "" : $"""fo:background-color="{legacy}" """;
        var other = second is null ? "" : $"""draw:style-name="{second}" """;
        return Package(body, styles, $"""
            <office:styles>{named}</office:styles>
            <office:automatic-styles>
              {automatic}
              <style:page-layout style:name="Letter"><style:page-layout-properties {background}/></style:page-layout>
            </office:automatic-styles>
            <office:master-styles>
              <style:master-page style:name="Standard" style:page-layout-name="Letter" draw:style-name="{first}"/>
              <style:master-page style:name="Other" style:page-layout-name="Letter" {other}/>
            </office:master-styles>
            """);
    }

    private static MemoryStream Input(string? first, string? second, string? fallback, string body) =>
        Input(first, second, fallback, body, "", "");

    private static MemoryStream Input(string? first, string? second, string? fallback, string body, string firstLayoutContent,
        string firstLayoutAttributes)
    {
        const string styles = """
            <style:style style:name="First" style:family="paragraph" style:master-page-name="Standard"/>
            <style:style style:name="Second" style:family="paragraph" style:master-page-name="Other"/>
            """;
        var defaults = fallback is null ? "" :
            $"""<office:styles><style:default-page-layout><style:page-layout-properties {Color(fallback)}/></style:default-page-layout></office:styles>""";
        return Package(body, styles, $"""
            {defaults}
            <office:automatic-styles>
              <style:page-layout style:name="Letter"><style:page-layout-properties {Color(first)}{firstLayoutAttributes}>{firstLayoutContent}</style:page-layout-properties></style:page-layout>
              <style:page-layout style:name="Wide"><style:page-layout-properties fo:page-width="9in" {Color(second)}/></style:page-layout>
            </office:automatic-styles>
            <office:master-styles>
              <style:master-page style:name="Standard" style:page-layout-name="Letter"/>
              <style:master-page style:name="Other" style:page-layout-name="Wide"/>
            </office:master-styles>
            """);

        static string Color(string? color) => color is null ? "" : $"""fo:background-color="{color}" """;
    }

    private static ZipArchive Open(byte[] bytes) => new(new MemoryStream(bytes));

    private static void AssertBackground(ZipArchive zip, XDocument document, string? color)
    {
        var root = Assert.IsType<XElement>(document.Root);
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        const string settingsRelationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings";
        var links = Read(zip, "word/_rels/document.xml.rels").Descendants(rel + "Relationship");
        if (color is null)
        {
            Assert.Null(root.Element(W + "background"));
            Assert.DoesNotContain(links, node => (string?)node.Attribute("Type") == settingsRelationship);
            return;
        }
        Assert.Equal(new[] { W + "background", W + "body" }, root.Elements().Select(node => node.Name));
        Assert.Equal(color, (string?)root.Element(W + "background")?.Attribute(W + "color"));
        var target = (string?)Assert.Single(links, node => (string?)node.Attribute("Type") == settingsRelationship).Attribute("Target");
        Assert.Equal("settings.xml", target);
        var settings = Read(zip, "word/settings.xml");
        Assert.Equal("1", (string?)Assert.Single(settings.Descendants(W + "displayBackgroundShape")).Attribute(W + "val"));
    }
}

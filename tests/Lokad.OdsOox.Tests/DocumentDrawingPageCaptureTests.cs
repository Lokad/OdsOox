using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentDrawingPageCaptureTests
{
    private const string CaptureSetting = "DoNotCaptureDrawObjsOnPage";
    private const string PagePlacement = "style:horizontal-rel=\"page\" style:vertical-rel=\"page\"";
    internal const string Mode15 = """
        <office:styles><style:default-style style:family="paragraph">
          <style:paragraph-properties fo:hyphenation-keep="page"/>
          <style:text-properties fo:hyphenate="true"/>
        </style:default-style></office:styles>
        """;

    [Theory]
    [InlineData("none", false)]
    [InlineData("none", true)]
    [InlineData("page", false)]
    [InlineData("as-char", false)]
    public async Task CaptureSettingIsInactiveWithoutAnEligibleAnchor(string anchor, bool unbounded)
    {
        var content = anchor == "none" ? "<text:p>Text</text:p>" : Place(anchor, 570, 140, false);
        var styles = GraphicProperties(anchor == "as-char" ? "" : PagePlacement);
        using var baseline = Package(content, styles, "");
        using var authored = Package(content, styles, "");
        AddFlag(authored, unbounded);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(authored));
    }

    [Theory]
    [InlineData("paragraph", 320)]
    [InlineData("char", 570)]
    public Task CaptureEnabledCanAffectDrawingsEvenWhenTheyStartOnThePage(string anchor, int x)
        => AssertDrawingLoss(Place(anchor, x, 140, false), GraphicProperties(PagePlacement), "", false, "inside the page, including after edits");

    [Theory]
    [InlineData("page")]
    [InlineData("page-content")]
    [InlineData("paragraph")]
    public async Task UnboundedNativeOriginsKeepTheAuthoredCoordinates(string horizontalReference)
    {
        var content = Place("paragraph", 570, 140, false);
        var styles = GraphicProperties($"style:horizontal-rel=\"{horizontalReference}\" style:vertical-rel=\"page\"");
        using var baseline = Package(content, styles, "");
        using var authored = Package(content, styles, "");
        AddFlag(authored, true);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(authored));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnboundedTableDrawingUsesTheNativeOutsideCellLayout(bool header)
    {
        var graphic = GraphicProperties(PagePlacement);
        using var source = header
            ? Package("<text:p text:style-name=\"A\">Text</text:p>", TextDocumentHeaderFooterTests.BodyStyles,
                TextDocumentHeaderFooterTests.Styles("<style:header>" + Place("paragraph", 570, 140, false) + "</style:header>", graphic, ""))
            : Package(Place("paragraph", 570, 140, true), graphic, "");
        AddFlag(source, true);
        AssertOutsideCellDrawing(await ConvertBytes(source), header ? "word/header1.xml" : "word/document.xml");
    }

    [Fact]
    public async Task HistoricalConfigurationDefaultsToUnboundedTablePlacement()
    {
        using var source = Package(Place("paragraph", 570, 140, true), GraphicProperties(PagePlacement), "");
        AddSettings(source, Group("configuration-settings", Item("ChartAutoUpdate", "boolean", "false")));
        AssertOutsideCellDrawing(await ConvertBytes(source), "word/document.xml");
    }

    [Theory]
    [InlineData(false, "content.xml")]
    [InlineData(true, "settings.xml")]
    public async Task WriterWithoutConfigurationUsesPageCapture(bool viewSettings, string diagnosticPart)
    {
        using var source = MetadataTestPackages.WithMetadata(Package(Place("paragraph", 570, 140, false), GraphicProperties(PagePlacement), ""),
            "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        if (viewSettings)
        {
            AddSettings(source, Group("view-settings", Item("ViewAreaTop", "long", "0") + Item("ViewAreaLeft", "long", "0")
                + Item("ViewAreaWidth", "long", "0") + Item("ViewAreaHeight", "long", "0")));
        }
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(diagnosticPart, error.Diagnostic.Part);
        Assert.Contains("inside the page, including after edits", error.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task WrappingFlagPresenceSelectsCaptureRegardlessOfItsValue(string wrap)
    {
        using var source = Package(Place("paragraph", 570, 140, false), GraphicProperties(PagePlacement), "");
        AddSettings(source, Group("configuration-settings", Item("ConsiderTextWrapOnObjPos", "boolean", wrap)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Collection(sink.Diagnostics,
            diagnostic => Assert.Contains("ConsiderTextWrapOnObjPos", diagnostic.Message, StringComparison.Ordinal),
            diagnostic => Assert.Contains("inside the page, including after edits", diagnostic.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("character", "character-relative origin")]
    [InlineData("flow", "constrained to the text flow")]
    [InlineData("modern-table", "in table cells in Word layout mode 15")]
    [InlineData("modern-negative", "clamp the negative paragraph-relative offset")]
    public Task IncompatibleNativeBoundaryRemainsDiagnosed(string layout, string diagnostic)
    {
        var content = layout switch
        {
            "character" => Place("char", 400, 140, false),
            "modern-table" => Place("paragraph", 570, 140, true),
            "modern-negative" => Place("paragraph", 210, -30, false),
            _ => Place("paragraph", 570, 140, false)
        };
        var properties = layout switch
        {
            "character" => "style:horizontal-rel=\"char\" style:vertical-rel=\"page\"",
            "flow" => PagePlacement + " style:flow-with-text=\"true\"",
            "modern-negative" => "style:horizontal-rel=\"page\" style:vertical-rel=\"paragraph\" style:wrap=\"parallel\"",
            _ => PagePlacement
        };
        return AssertDrawingLoss(content, GraphicProperties(properties), layout.StartsWith("modern-", StringComparison.Ordinal) ? Mode15 : "", true, diagnostic);
    }

    private static async Task AssertDrawingLoss(string content, string styles, string named, bool unbounded, string diagnostic)
    {
        using var baseline = Package(content, styles, named);
        using var authored = Package(content, styles, named);
        var before = await ConvertBytes(baseline);
        AddFlag(authored, unbounded);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(authored, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(diagnostic, error.Diagnostic.Message, StringComparison.Ordinal);

        authored.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var after = await Convert(authored, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        if (content.StartsWith("<table:", StringComparison.Ordinal)) { AssertOutsideCellDrawing(after, "word/document.xml"); }
        else { Assert.Equal(before, after); }
    }

    [Fact]
    public async Task DuplicateDrawingCaptureValuesFailValidation()
    {
        using var source = Package("<text:p>Text</text:p>", "", "");
        AddSettings(source, Group("configuration-settings", Item(CaptureSetting, "boolean", "0") + Item(CaptureSetting, "boolean", "true")));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static void AssertOutsideCellDrawing(byte[] output, string part)
    {
        using var stream = new MemoryStream(output);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        var anchor = Assert.Single(Read(zip, part).Descendants(wp + "anchor"));
        Assert.NotEmpty(anchor.Ancestors(W + "tc"));
        Assert.Equal("0", (string?)anchor.Attribute("layoutInCell"));
        Assert.Equal("7239000", anchor.Element(wp + "positionH")?.Element(wp + "posOffset")?.Value);
    }

    private static void AddFlag(MemoryStream source, bool unbounded)
        => AddSettings(source, Group("configuration-settings", Item(CaptureSetting, "boolean", unbounded ? "true" : "false")
            + Item("UseFormerObjectPositioning", "boolean", "false")));

    internal static string GraphicProperties(string positioning) => "<style:style style:name=\"Square\" style:family=\"graphic\">"
        + "<style:graphic-properties draw:fill=\"solid\" draw:fill-color=\"#993399\" draw:stroke=\"none\" " + positioning + "/></style:style>";

    internal static string Place(string anchor, int x, int y, bool inCell)
    {
        var page = anchor == "page" ? " text:anchor-page-number=\"1\"" : "";
        var drawing = FormattableString.Invariant($"<draw:rect draw:name=\"Boundary\" draw:style-name=\"Square\" text:anchor-type=\"{anchor}\"{page} svg:x=\"{x}pt\" svg:y=\"{y}pt\" svg:width=\"100pt\" svg:height=\"40pt\"/>");
        if (anchor == "page") { return drawing + "<text:p>Text</text:p>"; }
        var paragraph = "<text:p>Text " + drawing + "</text:p>";
        return inCell ? "<table:table><table:table-column/><table:table-row><table:table-cell>" + paragraph + "</table:table-cell></table:table-row></table:table>" : paragraph;
    }
}

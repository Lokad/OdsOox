using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentOffPagePositioningTests
{
    private const string Override = "DisableOffPagePositioning";
    private const string Capture = "DoNotCaptureDrawObjsOnPage";
    private const string Page = """style:horizontal-rel="page" style:vertical-rel="page" """;
    private const string Through = """style:wrap="run-through" """;
    private const string Square = """style:wrap="parallel" """;
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    [Theory]
    [InlineData("paragraph", 570, 140, false, false)]
    [InlineData("paragraph", 120, -20, true, false)]
    [InlineData("char", -26, 140, true, false)]
    [InlineData("paragraph", 660, 140, false, true)]
    public async Task FreeWrapThroughDrawingsUseTheSameNativePlacementWithEitherUnboundedPolicy(string anchor,
        int x, int y, bool textFrame, bool inCell)
    {
        var body = Place(anchor, x, y, inCell);
        if (textFrame)
        {
            body = body.Replace("<draw:rect", "<draw:frame", StringComparison.Ordinal)
                .Replace("/></text:p>", "><draw:text-box><text:p>Editable</text:p></draw:text-box></draw:frame></text:p>", StringComparison.Ordinal);
        }
        var styles = GraphicProperties(Page + Through);
        using var source = Source(body, styles, "", false, true);
        using var baseline = Source(body, styles, "", true, null);
        var bytes = await ConvertBytes(source);
        Assert.Equal(await ConvertBytes(baseline), bytes);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var drawing = Assert.Single(Read(zip, "word/document.xml").Descendants(Wp + "anchor"));
        Assert.Equal(FormattableString.Invariant($"{x * 12700}"), drawing.Element(Wp + "positionH")?.Element(Wp + "posOffset")?.Value);
        Assert.Equal(FormattableString.Invariant($"{y * 12700}"), drawing.Element(Wp + "positionV")?.Element(Wp + "posOffset")?.Value);
        if (inCell) { Assert.Equal("0", (string?)drawing.Attribute("layoutInCell")); }
        if (textFrame) { Assert.Equal("Editable", Assert.Single(drawing.Descendants(W + "t")).Value); }
    }

    [Theory]
    [InlineData("none")]
    [InlineData("inline")]
    [InlineData("square-without-capture")]
    public async Task InactiveOverrideLeavesItsNativePackageIdentical(string kind)
    {
        var body = kind == "none" ? "<text:p>Text</text:p>" : Place(kind == "inline" ? "as-char" : "paragraph", 570, 140, false);
        var style = GraphicProperties(kind == "inline" ? "" : Page + Square);
        using var input = Source(body, style, "", true, true);
        using var baseline = Source(body, style, "", true, null);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(input));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOverrideDoesNotRemoveCaptureFromOtherWrapping(bool mixed)
    {
        var styles = GraphicProperties(Page + Square);
        var body = Place("paragraph", 570, 140, false);
        if (mixed)
        {
            styles += GraphicProperties(Page + Through).Replace("Square", "Overlay", StringComparison.Ordinal);
            body += Place("paragraph", -26, 150, false).Replace("Square", "Overlay", StringComparison.Ordinal);
        }
        using var source = Source(body, styles, "", false, true);
        using var baseline = Source(body, styles, "", true, null);
        await AssertFallback(source, baseline, Capture);
    }

    [Theory]
    [InlineData("flow")]
    [InlineData("character-origin")]
    [InlineData("modern-cell")]
    public async Task ActiveOverrideKeepsItsOtherLayoutBoundaries(string layout)
    {
        var anchor = layout == "character-origin" ? "char" : "paragraph";
        var cell = layout == "modern-cell";
        var placement = layout switch
        {
            "flow" => Page + "style:flow-with-text=\"true\" ",
            "character-origin" => """style:horizontal-rel="char" style:vertical-rel="page" """,
            _ => Page
        };
        var styles = GraphicProperties(placement + Through);
        var body = Place(anchor, 570, 140, cell);
        using var source = Source(body, styles, cell ? Mode15 : "", false, true);
        using var baseline = Source(body, styles, cell ? Mode15 : "", true, null);
        await AssertFallback(source, baseline, Override);
    }

    [Fact]
    public async Task ExplicitFalseKeepsTheExistingCaptureDiagnostic()
    {
        var body = Place("paragraph", 570, 140, false);
        var styles = GraphicProperties(Page + Through);
        using var source = Source(body, styles, "", false, false);
        using var baseline = Source(body, styles, "", true, null);
        await AssertFallback(source, baseline, Capture);
    }

    [Fact]
    public async Task HeaderWrapThroughDrawingContinuesToRequireLossPermission()
    {
        var named = TextDocumentHeaderFooterTests.Styles("<style:header>" + Place("paragraph", 570, 140, false)
            + "</style:header>", GraphicProperties(Page + Through), "");
        const string body = "<text:p text:style-name=\"A\">Text</text:p>";
        using var source = Source(body, TextDocumentHeaderFooterTests.BodyStyles, named, false, true);
        using var baseline = Source(body, TextDocumentHeaderFooterTests.BodyStyles, named, false, null);
        await AssertFallback(source, baseline, Override);
    }

    private static async Task AssertFallback(MemoryStream source, MemoryStream baseline, string setting)
    {
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(setting, error.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal(await Convert(baseline, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()), bytes);
    }

    private static MemoryStream Source(string body, string automatic, string named, bool unbounded, bool? disable)
    {
        var input = Package(body, automatic, named);
        var flags = Item(Capture, "boolean", unbounded ? "true" : "false") + Item("UseFormerObjectPositioning", "boolean", "false");
        if (disable is { } value) { flags += Item(Override, "boolean", value ? "true" : "false"); }
        AddSettings(input, Group("configuration-settings", flags));
        return input;
    }
}

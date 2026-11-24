using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentAutomaticFrameWidthTests
{
    private const string Setting = "FrameAutowidthWithMorePara";
    private const string Paragraphs = "<text:p>Frame alpha</text:p><text:p>Frame beta</text:p>";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";

    [Theory]
    [InlineData("paragraph", "anchor", "", "304800", "spAutoFit")]
    [InlineData("as-char", "inline", "", "304800", "spAutoFit")]
    [InlineData("paragraph", "anchor", "svg:height=\"54pt\"", "685800", "noAutofit")]
    public async Task AutomaticWidthKeepsNativeSizingAndEditableParagraphs(string anchor, string nativeAnchor, string height,
        string nativeHeight, string fit)
    {
        using var source = Source(Paragraphs, anchor, height, "fo:min-width=\"0pt\"", "0", "no-wrap");
        var drawing = ReadFrame(await ConvertBytes(source));
        var extent = Assert.Single(Assert.Single(drawing.Descendants(Wp + nativeAnchor)).Elements(Wp + "extent"));
        Assert.Equal("304800", (string?)extent.Attribute("cx"));
        Assert.Equal(nativeHeight, (string?)extent.Attribute("cy"));
        var body = Assert.Single(drawing.Descendants(Wps + "bodyPr"));
        Assert.Equal("none", (string?)body.Attribute("wrap"));
        Assert.Single(body.Elements(A + fit));
        Assert.Equal(["Frame alpha", "Frame beta"], FrameParagraphs(drawing));
    }

    [Theory]
    [InlineData(Paragraphs, Setting, "square", "6045200")]
    [InlineData("<text:p>Frame alpha<text:line-break/>Frame beta</text:p>", "containing a line break", "square", "6045200")]
    [InlineData("<text:p>Frame alpha Frame beta</text:p>", Setting, "none", "304800")]
    public async Task WriterSettingAndLineBreaksKeepTheirEditableFallback(string content, string reason, string wrap, string width)
    {
        using var source = Source(content, "paragraph", "", "", "true", "no-wrap");
        var fallback = await WithWidthLoss(source, reason);
        var drawing = ReadFrame(fallback);
        Assert.Equal(width, (string?)Assert.Single(drawing.Descendants(Wp + "extent")).Attribute("cx"));
        Assert.Equal(wrap, (string?)Assert.Single(drawing.Descendants(Wps + "bodyPr")).Attribute("wrap"));
        Assert.Equal("FramealphaFramebeta", string.Concat(FrameParagraphs(drawing)).Replace(" ", "", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("fo:min-width=\"36pt\" fo:max-width=\"90pt\"", "1143000")]
    [InlineData("fo:max-width=\"0pt\"", "6045200")]
    public async Task WidthBoundsKeepTheFrameAndTheTextWithLossPermission(string bounds, string expectedWidth)
    {
        using var source = Source(Paragraphs, "paragraph", "", bounds, null, "no-wrap");
        var drawing = ReadFrame(await WithWidthLoss(source, "bounded text frame width"));
        Assert.Equal(expectedWidth, (string?)Assert.Single(drawing.Descendants(Wp + "extent")).Attribute("cx"));
        Assert.Equal("square", (string?)Assert.Single(drawing.Descendants(Wps + "bodyPr")).Attribute("wrap"));
        Assert.Equal(["Frame alpha", "Frame beta"], FrameParagraphs(drawing));
    }

    [Fact]
    public async Task ATableInAnAutomaticWidthFrameStaysEditable()
    {
        const string table = "<table:table><table:table-column/><table:table-row><table:table-cell><text:p>Cell text</text:p></table:table-cell></table:table-row></table:table>";
        using var source = Source(table, "paragraph", "", "", null, "no-wrap");
        var drawing = ReadFrame(await WithWidthLoss(source, "A table inside an automatic-width text frame"));
        var cell = Assert.Single(Assert.Single(drawing.Descendants(W + "txbxContent")).Descendants(W + "tc"));
        Assert.Equal("Cell text", Assert.Single(cell.Descendants(W + "t")).Value);
        Assert.Equal("square", (string?)Assert.Single(drawing.Descendants(Wps + "bodyPr")).Attribute("wrap"));
    }

    [Fact]
    public async Task AWidthlessWrappingFrameKeepsItsEditableTextWithLossPermission()
    {
        using var source = Source(Paragraphs, "paragraph", "", "", null, "wrap");
        var drawing = ReadFrame(await WithWidthLoss(source, "automatic or bounded text frame width"));
        Assert.Equal("square", (string?)Assert.Single(drawing.Descendants(Wps + "bodyPr")).Attribute("wrap"));
        Assert.Equal(["Frame alpha", "Frame beta"], FrameParagraphs(drawing));
    }

    [Fact]
    public async Task GroupedAutomaticFrameKeepsItsTextWhenUsingFixedExtents()
    {
        using var source = Package("""
            <text:p>Body<draw:g text:anchor-type="as-char">
              <draw:frame><draw:text-box fo:min-width="0pt" fo:min-height="0pt"><text:p>Grouped text</text:p></draw:text-box></draw:frame>
            </draw:g>Next</text:p>
            """, "", "");
        var sink = new DiagnosticSink();
        var frame = ReadFrame(await Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Collection(sink.Diagnostics,
            d => Assert.Contains("bounded text frame width", d.Message, StringComparison.Ordinal),
            d => Assert.Contains("grouped text frame", d.Message, StringComparison.Ordinal));
        Assert.Equal(["Grouped text"], FrameParagraphs(frame));
        Assert.Single(Assert.Single(frame.Descendants(Wps + "bodyPr")).Elements(A + "noAutofit"));
    }

    [Fact]
    public async Task EqualWidthBoundsMakeTheWriterSwitchInactive()
    {
        const string fixedWidth = "fo:min-width=\"90pt\" fo:max-width=\"90pt\"";
        using var source = Source(Paragraphs, "paragraph", "", fixedWidth, "1", "wrap");
        using var control = Source(Paragraphs, "paragraph", "", fixedWidth, null, "wrap");
        var bytes = await ConvertBytes(source);
        Assert.Equal(await ConvertBytes(control), bytes);
        var drawing = ReadFrame(bytes);
        Assert.Equal("304800", (string?)Assert.Single(drawing.Descendants(Wp + "extent")).Attribute("cy"));
    }

    [Theory]
    [InlineData("string", "true", false)]
    [InlineData("boolean", "yes", false)]
    [InlineData("boolean", "1", true)]
    public async Task FrameWidthSwitchRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        using var source = Package("<text:p/>", "", "");
        var setting = Item(Setting, type, value);
        AddSettings(source, Group("configuration-settings", duplicate ? setting + Item(Setting, "boolean", "false") : setting));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static async Task<byte[]> WithWidthLoss(MemoryStream source, string diagnostic)
    {
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains(diagnostic, error.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var result = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        return result;
    }

    private static XDocument ReadFrame(byte[] bytes)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes));
        return Read(archive, "word/document.xml");
    }

    private static string[] FrameParagraphs(XDocument document)
        => Assert.Single(document.Descendants(W + "txbxContent")).Elements(W + "p")
            .Select(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value))).ToArray();

    private static MemoryStream Source(string content, string anchor, string height, string bounds, string? flag, string wrap)
    {
        var source = Package($"""
            <text:p>Body<draw:frame draw:style-name="G" text:anchor-type="{anchor}" {height}>
              <draw:text-box {bounds}>{content}</draw:text-box>
            </draw:frame>Next</text:p>
            """, $"""
            <style:style style:name="G" style:family="graphic">
              <style:graphic-properties fo:padding="4pt" fo:wrap-option="{wrap}" style:wrap="run-through" style:flow-with-text="false"/>
            </style:style>
            """, "");
        if (flag is not null)
        {
            var settings = Item("UseFormerObjectPositioning", "boolean", "false")
                + Item("DoNotCaptureDrawObjsOnPage", "boolean", "true") + Item(Setting, "boolean", flag);
            AddSettings(source, Group("configuration-settings", settings));
        }
        return source;
    }
}

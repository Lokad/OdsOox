using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentImageTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentTextFramePictureTests
{
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    [Theory]
    [InlineData("paragraph", false)]
    [InlineData("char", false)]
    [InlineData("frame", false)]
    [InlineData("page", false)]
    [InlineData("frame", true)]
    public async Task FloatingPicturesRequireLossPermissionAndRemainEditableInline(string anchor, bool fromStyle)
    {
        using var input = Source(anchor, fromStyle, true);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("pictures inside text frames inline", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));

        input.Position = 0;
        sink.Diagnostics.Clear();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        AssertInlinePicture(output);
    }

    [Fact]
    public async Task AuthoredInlinePicturesInTextFramesRemainStrict()
    {
        using var input = Source("as-char", false, true);
        var sink = new DiagnosticSink();
        AssertInlinePicture(await Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Fact]
    public async Task AStandalonePictureKeepsItsOrderAndHasRoomInTheFrame()
    {
        using var input = Source("frame", false, true, true);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Contains("its own inline paragraph", error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var zip = new ZipArchive(new MemoryStream(output));
        var box = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "txbxContent"));
        var paragraphs = box.Elements(W + "p").ToArray();
        Assert.Equal(2, paragraphs.Length);
        AssertPicture(zip, paragraphs[0]);
        var spacing = Assert.Single(paragraphs[0].Descendants(W + "spacing"));
        Assert.Equal("auto", (string?)spacing.Attribute(W + "lineRule"));
        Assert.Equal("Inside text", Assert.Single(paragraphs[1].Descendants(W + "t")).Value);
    }

    [Fact]
    public async Task AFrameAnchorWithoutAnEnclosingFrameHasNoFallback()
    {
        using var input = Source("frame", false, false);
        var sink = new DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("its frame is omitted", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Empty(Read(zip, "word/document.xml").Descendants(Drawing + "blip"));
    }

    private static void AssertInlinePicture(byte[] output)
    {
        using var zip = new ZipArchive(new MemoryStream(output));
        var doc = Read(zip, "word/document.xml");
        var box = Assert.Single(doc.Descendants(W + "txbxContent"));
        AssertPicture(zip, box);
        var runs = Assert.Single(box.Elements(W + "p")).Elements(W + "r").ToArray();
        var drawing = Assert.Single(runs, run => run.Element(W + "drawing") is not null);
        var position = Array.IndexOf(runs, drawing);
        Assert.Equal("Inside before", string.Concat(runs.Take(position).SelectMany(run => run.Elements(W + "t")).Select(t => t.Value)).Trim());
        Assert.Equal("inside after", string.Concat(runs.Skip(position + 1).SelectMany(run => run.Elements(W + "t")).Select(t => t.Value)).Trim());
    }

    private static void AssertPicture(ZipArchive zip, XElement container)
    {
        Assert.Empty(container.Descendants(Wp + "anchor"));
        var inline = Assert.Single(container.Descendants(Wp + "inline"));
        var extent = Assert.Single(inline.Elements(Wp + "extent"));
        Assert.Equal(30 * 12700, (int?)extent.Attribute("cx"));
        Assert.Equal(20 * 12700, (int?)extent.Attribute("cy"));
        Assert.Equal("Nested picture", (string?)Assert.Single(inline.Elements(Wp + "docPr")).Attribute("descr"));
        var image = (string?)Assert.Single(inline.Descendants(Drawing + "blip")).Attribute(Relationships + "embed");
        var rels = Read(zip, "word/_rels/document.xml.rels");
        var rel = Assert.Single(rels.Descendants(), e => (string?)e.Attribute("Id") == image && (string?)e.Attribute("Target") is not null);
        var target = "word/" + (string?)rel.Attribute("Target");
        using var media = (zip.GetEntry(target) ?? throw new InvalidDataException()).Open();
        using var bytes = new MemoryStream();
        media.CopyTo(bytes);
        Assert.Equal(Png, bytes.ToArray());
    }

    private static MemoryStream Source(string anchor, bool fromStyle, bool nested)
        => Source(anchor, fromStyle, nested, false);

    private static MemoryStream Source(string anchor, bool fromStyle, bool nested, bool standalone)
    {
        const string outer = """
            <draw:frame draw:name="Parent" text:anchor-type="as-char" svg:width="200pt" svg:height="100pt">
              <draw:text-box><text:p>Inside before CHILD inside after</text:p></draw:text-box>
            </draw:frame>
            """;
        var anchorAttribute = $"text:anchor-type=\"{anchor}\"";
        var page = anchor == "page" ? "text:anchor-page-number=\"2\" " : "";
        var child = Frame(page + "svg:width=\"30pt\" svg:height=\"20pt\"")
            .Replace("text:anchor-type=\"as-char\"", fromStyle ? "" : anchorAttribute, StringComparison.Ordinal)
            .Replace("</draw:frame>", "<svg:desc>Nested picture</svg:desc></draw:frame>", StringComparison.Ordinal);
        var styleAnchor = fromStyle ? anchorAttribute : "";
        var position = anchor == "as-char" ? "style:vertical-rel=\"baseline\""
            : "style:horizontal-rel=\"frame\" style:vertical-rel=\"frame\" style:wrap=\"run-through\"";
        var styles = $"""
            <style:style style:name="I" style:family="graphic">
              <style:graphic-properties {styleAnchor} {position}/>
            </style:style>
            """;
        var body = nested
            ? standalone ? outer.Replace("<text:p>Inside before CHILD inside after</text:p>", child + "<text:p>Inside text</text:p>", StringComparison.Ordinal)
                : outer.Replace("CHILD", child, StringComparison.Ordinal)
            : child;
        return ImagePackage("<text:p>Body text " + body + "</text:p>", styles, "", Png, "image/png");
    }
}

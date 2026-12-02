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
    private static readonly XNamespace Group = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private static readonly XNamespace Shape = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Picture = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private const string Padding = "fo:padding=\"18pt\" fo:padding-left=\"24pt\"";
    private const string Border = "fo:border=\"4pt solid #000000\"";
    private const string Stroke = "draw:stroke=\"solid\" svg:stroke-width=\"6pt\" svg:stroke-color=\"#ad3369\"";
    private const string AsymmetricInsets = Padding + " " + Border + " fo:padding-right=\"8pt\" fo:padding-bottom=\"11pt\"";
    private const string PictureMargins = "fo:margin-left=\"3pt\" fo:margin-right=\"7pt\" fo:margin-top=\"4pt\" fo:margin-bottom=\"10pt\"";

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
    public async Task FixedForegroundPicturesKeepTheirOffsetsAndLayerOrderWithLossPermission()
    {
        using var input = FloatingFrame("run-through", "foreground", "frame", 12, multiple: true);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("group resizing and stacking", error.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        sink.Diagnostics.Clear();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        var anchor = Assert.Single(Read(zip, "word/document.xml").Descendants(Wp + "anchor"));
        var group = Assert.Single(anchor.Descendants(Group + "wgp"));
        var box = Assert.Single(group.Elements(Shape + "wsp"));
        Assert.Empty(box.ElementsBeforeSelf(Picture + "pic"));
        Assert.Equal("Inside text", Assert.Single(box.Descendants(W + "t")).Value);
        Assert.Empty(box.Descendants(W + "drawing"));
        Assert.Collection(group.Elements(Picture + "pic"),
            picture => AssertMember(picture, "Back", 15),
            picture => AssertMember(picture, "Front", 12),
            picture => AssertMember(picture, "Last", 18));

        void AssertMember(XElement picture, string name, int y)
        {
            var info = Assert.Single(picture.Descendants(Picture + "cNvPr"));
            Assert.Equal(name, (string?)info.Attribute("name"));
            Assert.Equal("Nested picture", (string?)info.Attribute("descr"));
            var position = Assert.Single(picture.Descendants(Drawing + "off"));
            Assert.Equal(10 * 12700, (int?)position.Attribute("x"));
            Assert.Equal(y * 12700, (int?)position.Attribute("y"));
            AssertImage(zip, picture);
        }
    }

    [Theory]
    [InlineData("parallel", "foreground", "frame", 12)]
    [InlineData("run-through", "foreground", "page", 12)]
    [InlineData("run-through", "foreground", "frame", 81)]
    public async Task IneligibleFrameRelativePicturesKeepTheInlineFallback(string wrap, string layer, string origin, int offset)
    {
        using var input = FloatingFrame(wrap, layer, origin, offset, false);
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Contains("its own inline paragraph", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        var doc = Read(zip, "word/document.xml");
        Assert.Empty(doc.Descendants(Group + "wgp"));
        AssertPicture(zip, Assert.Single(doc.Descendants(W + "txbxContent")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackgroundPicturesUseSeparateAnchorsWithoutChangingForegroundGroups(bool foreground)
    {
        using var input = BackgroundPictureSource("from-left", "15pt", 10, foreground);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("Moving the text frame leaves the pictures in place", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Single(sink.Diagnostics);

        input.Position = 0;
        sink.Diagnostics.Clear();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Equal(foreground ? 2 : 1, sink.Diagnostics.Count);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, sink.Diagnostics[0]);
        var doc = Read(zip, "word/document.xml");
        var (background, parent) = (Assert.Single(doc.Descendants(Wp + "anchor"), e => (string?)e.Attribute("behindDoc") == "1"),
            Assert.Single(doc.Descendants(Wp + "anchor"), e => (string?)e.Attribute("behindDoc") == "0"));
        Assert.Same(background.Ancestors(W + "p").First(), parent.Ancestors(W + "p").First());
        Assert.Equal("4", (string?)background.Attribute("relativeHeight"));
        Assert.Equal("Background picture", (string?)Assert.Single(background.Elements(Wp + "docPr")).Attribute("descr"));
        AssertAnchorPosition(background, "positionH", "column", 53);
        AssertAnchorPosition(background, "positionV", "paragraph", 82);
        AssertImage(zip, background);
        Assert.Equal("Inside text", Assert.Single(parent.Descendants(W + "txbxContent").Descendants(W + "t")).Value);
        Assert.Empty(parent.Descendants(Wp + "inline"));
        Assert.Equal(foreground ? 1 : 0, parent.Descendants(Group + "wgp").Count());
        if (foreground) { AssertImage(zip, parent); }
    }

    [Theory]
    [InlineData("background", true, false)]
    [InlineData("foreground", false, true)]
    [InlineData("mixed", true, true)]
    public async Task FramesBehindBodyTextKeepEachPicturesPaintLayer(string pictures, bool grouped, bool detached)
    {
        using var input = LayeredPictureSource("from-left", "15pt", 10, "background", pictures);
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        var doc = Read(zip, "word/document.xml");
        var frame = Assert.Single(doc.Descendants(Wp + "anchor"), e => (string?)e.Attribute("behindDoc") == "1");
        Assert.Equal("Inside text", Assert.Single(frame.Descendants(W + "txbxContent").Descendants(W + "t")).Value);
        Assert.Empty(doc.Descendants(Wp + "inline"));
        Assert.Equal((grouped ? 1 : 0) + (detached ? 1 : 0), sink.Diagnostics.Count);
        Assert.Equal(grouped ? 1 : 0, frame.Descendants(Group + "wgp").Count());
        Assert.Equal(detached ? 2 : 1, doc.Descendants(Wp + "anchor").Count());
        if (grouped)
        {
            Assert.Contains(sink.Diagnostics, d => d.Message.Contains("group resizing and stacking", StringComparison.Ordinal));
            var picture = Assert.Single(frame.Descendants(Group + "wgp").Elements(Picture + "pic"));
            var position = Assert.Single(picture.Descendants(Drawing + "off"));
            Assert.Equal(38 * 12700, (int?)position.Attribute("x"));
            Assert.Equal(62 * 12700, (int?)position.Attribute("y"));
            AssertImage(zip, picture);
        }
        if (detached)
        {
            Assert.Contains(sink.Diagnostics, d => d.Message.Contains("separate anchors in front of body text", StringComparison.Ordinal));
            var picture = Assert.Single(doc.Descendants(Wp + "anchor"), e => (string?)e.Attribute("behindDoc") == "0");
            Assert.Same(frame.Ancestors(W + "p").First(), picture.Ancestors(W + "p").First());
            Assert.Equal("Foreground picture", (string?)Assert.Single(picture.Elements(Wp + "docPr")).Attribute("descr"));
            AssertAnchorPosition(picture, "positionH", "column", 53);
            AssertAnchorPosition(picture, "positionV", "paragraph", 82);
            AssertImage(zip, picture);
        }
    }

    [Fact]
    public async Task AlignedBackgroundFrameGroupsOnlyItsSameLayerPicture()
    {
        using var input = LayeredPictureSource("center", "15pt", 10, "background", "mixed");
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        var frame = Assert.Single(Read(zip, "word/document.xml").Descendants(Wp + "anchor"));
        Assert.Equal("1", (string?)frame.Attribute("behindDoc"));
        var group = Assert.Single(frame.Descendants(Group + "wgp"));
        AssertImage(zip, Assert.Single(group.Elements(Picture + "pic")));
        AssertPicture(zip, Assert.Single(group.Descendants(W + "txbxContent")), "Foreground picture");
        Assert.Contains(sink.Diagnostics, d => d.Message.Contains("its own inline paragraph", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("center", "15pt", 10)]
    [InlineData("from-left", "15pt", 175)]
    [InlineData("from-left", "169090pt", 10)]
    public async Task BackgroundPicturesRemainInlineWhenTheDetachedOffsetCannotBeRepresented(string horizontal, string parentX, int offset)
    {
        using var input = BackgroundPictureSource(horizontal, parentX, offset, false);
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Contains("its own inline paragraph", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        var doc = Read(zip, "word/document.xml");
        Assert.Equal("0", (string?)Assert.Single(doc.Descendants(Wp + "anchor")).Attribute("behindDoc"));
        AssertPicture(zip, Assert.Single(doc.Descendants(W + "txbxContent")), "Background picture");
    }

    [Fact]
    public async Task DetachedBackgroundPicturesRefundMemoryOnRefusalAndCancellation()
    {
        using var input = BackgroundPictureSource("from-left", "15pt", 10, true);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(),
            (source, output, budget, sink, cancellationToken) => TextDocumentConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.AllowLossy), budget, sink, cancellationToken),
            32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("frame-content", "frame-content", "", 10, 12)]
    [InlineData("frame-content", "frame-content", Border, 14, 16)]
    [InlineData("frame-content", "frame-content", Padding, 34, 30)]
    [InlineData("frame-content", "frame-content", Padding + " " + Border, 38, 34)]
    [InlineData("frame-content", "frame", Padding + " " + Border, 38, 12)]
    [InlineData("frame", "frame-content", Padding + " " + Border, 10, 34)]
    public async Task ContentRelativePicturesUseOnlyTheSelectedInsets(string horizontal, string vertical, string paint, int x, int y)
    {
        using var input = FloatingFrame("run-through", "foreground", horizontal, vertical, 12, paint, false);
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Contains("group resizing and stacking", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        var group = Assert.Single(Read(zip, "word/document.xml").Descendants(Group + "wgp"));
        var picture = Assert.Single(group.Elements(Picture + "pic"));
        var position = Assert.Single(picture.Descendants(Drawing + "off"));
        Assert.Equal(x * 12700, (int?)position.Attribute("x"));
        Assert.Equal(y * 12700, (int?)position.Attribute("y"));
        AssertImage(zip, picture);
    }

    [Fact]
    public async Task PicturesKeepContentOffsetsWhenTheUniformBorderReplacesADrawingStroke()
    {
        using var neutral = FloatingFrame("run-through", "foreground", "frame-content", "frame-content", 12, Padding + " " + Border, false);
        var neutralSink = new DiagnosticSink();
        var expected = await Convert(neutral, UnsupportedContentHandling.AllowLossy, neutralSink);

        using var input = FloatingFrame("run-through", "foreground", "frame-content", "frame-content", 12, Padding + " " + Border + " " + Stroke, false);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("simultaneous text frame border and drawing stroke", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));

        input.Position = 0;
        sink.Diagnostics.Clear();
        Assert.Equal(expected, await Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Collection(sink.Diagnostics,
            paint => Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, paint),
            geometry => Assert.Equal(Assert.Single(neutralSink.Diagnostics), geometry));
    }

    [Theory]
    [InlineData("fo:border=\"none\"", false)]
    [InlineData(Border + " fo:border-left=\"2pt solid #000000\"", true)]
    public async Task DrawingStrokeWithoutAUniformBorderKeepsTheInlinePictureFallback(string border, bool unequal)
    {
        using var input = FloatingFrame("run-through", "foreground", "frame-content", "frame-content", 12, Padding + " " + border + " " + Stroke, false);
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        if (unequal)
        {
            Assert.Collection(sink.Diagnostics,
                paint => Assert.Contains("Unequal text frame borders", paint.Message, StringComparison.Ordinal),
                geometry => Assert.Contains("its own inline paragraph", geometry.Message, StringComparison.Ordinal));
        }
        else
        {
            Assert.Contains("its own inline paragraph", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        }
        var doc = Read(zip, "word/document.xml");
        Assert.Empty(doc.Descendants(Group + "wgp"));
        AssertPicture(zip, Assert.Single(doc.Descendants(W + "txbxContent")));
    }

    [Theory]
    [InlineData("fo:padding-top=\"8px\"", 12)]
    [InlineData("fo:border=\"4pt double #000000\"", 12)]
    [InlineData(Padding + " " + Border, 59)]
    public async Task ContentOffsetsRequireKnownInsetsAndAnInBoundsPicture(string paint, int offset)
    {
        using var input = FloatingFrame("run-through", "foreground", "frame", "frame-content", offset, paint, false);
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("its own inline paragraph", StringComparison.Ordinal));
        var doc = Read(zip, "word/document.xml");
        Assert.Empty(doc.Descendants(Group + "wgp"));
        AssertPicture(zip, Assert.Single(doc.Descendants(W + "txbxContent")));
    }

    [Theory]
    [InlineData("left", "top", "frame", "frame", 3, 4)]
    [InlineData("center", "middle", "frame", "frame", 85, 40)]
    [InlineData("right", "bottom", "frame", "frame", 163, 70)]
    [InlineData("left", "top", "frame-content", "frame-content", 31, 26)]
    [InlineData("center", "middle", "frame-content", "frame-content", 93, 43.5)]
    [InlineData("right", "bottom", "frame-content", "frame-content", 151, 55)]
    [InlineData("center", "from-top", "frame-content", "frame", 93, 12)]
    public async Task PictureAlignmentUsesTheSpecifiedFrameEdges(string horizontal, string vertical, string horizontalOrigin,
        string verticalOrigin, double x, double y)
    {
        var style = PicturePosition("run-through", "foreground", horizontal, vertical, horizontalOrigin, verticalOrigin);
        using var input = FloatingFrame(style + " " + PictureMargins, 12, AsymmetricInsets, false);
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Contains("group resizing and stacking", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        AssertGroupedPicturePosition(Read(zip, "word/document.xml"), x, y);
    }

    [Theory]
    [InlineData("frame-start-margin", "left", 3)]
    [InlineData("frame-start-margin", "center", 9)]
    [InlineData("frame-start-margin", "right", 11)]
    [InlineData("frame-start-margin", "from-left", 10)]
    [InlineData("frame-end-margin", "left", 141)]
    [InlineData("frame-end-margin", "center", 154)]
    [InlineData("frame-end-margin", "right", 163)]
    [InlineData("frame-end-margin", "from-left", 148)]
    public async Task HorizontalFrameMarginsDefineTheirOwnAlignmentRegions(string origin, string alignment, int x)
    {
        var style = PicturePosition("run-through", "foreground", alignment, "from-top", origin, "frame-content");
        var paint = Border + " fo:padding-left=\"44pt\" fo:padding-right=\"58pt\" fo:padding-top=\"18pt\"";
        using var input = FloatingFrame(style + " " + PictureMargins, 12, paint, false);
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Contains("group resizing and stacking", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        AssertGroupedPicturePosition(Read(zip, "word/document.xml"), x, 34);
    }

    [Theory]
    [InlineData("frame-start-margin", "from-left", "fo:padding-left=\"7px\"", 10)]
    [InlineData("frame-start-margin", "center", "fo:padding-left=\"7px\"", null)]
    [InlineData("frame-end-margin", "right", "fo:padding-right=\"7px\"", 170)]
    [InlineData("frame-end-margin", "from-left", "fo:padding-right=\"7px\"", null)]
    [InlineData("frame-end-margin", "from-left", "fo:padding-right=\"8pt\"", null)]
    [InlineData("frame-end-margin", "from-inside", "fo:padding-right=\"58pt\"", null)]
    public async Task FrameMarginAlignmentRequiresItsBoundsAndAPictureInsideTheFrame(string origin, string alignment, string paint, int? x)
    {
        var style = PicturePosition("run-through", "foreground", alignment, "from-top", origin, "frame");
        using var input = FloatingFrame(style, 12, paint, false);
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        var doc = Read(zip, "word/document.xml");
        if (x is { } position)
        {
            Assert.Contains(sink.Diagnostics, d => d.Message.Contains("group resizing and stacking", StringComparison.Ordinal));
            AssertGroupedPicturePosition(doc, position, 12);
        }
        else
        {
            Assert.Contains(sink.Diagnostics, d => d.Message.Contains("its own inline paragraph", StringComparison.Ordinal));
            Assert.Empty(doc.Descendants(Group + "wgp"));
            AssertPicture(zip, Assert.Single(doc.Descendants(W + "txbxContent")));
        }
    }

    [Theory]
    [InlineData("right", "top", "fo:padding-right=\"7px\"", "", false)]
    [InlineData("left", "top", "fo:padding-right=\"7px\"", "", true)]
    [InlineData("right", "top", "", "fo:margin-right=\"7px\"", false)]
    [InlineData("center", "top", "", "fo:margin-right=\"7px\"", true)]
    [InlineData("inside", "top", "", "", false)]
    public async Task PictureAlignmentRequiresOnlyTheInsetsUsedByItsPosition(string horizontal, string vertical, string parentPaint,
        string childPaint, bool grouped)
    {
        var style = PicturePosition("run-through", "foreground", horizontal, vertical, "frame-content", "frame-content");
        using var input = FloatingFrame(style + " " + childPaint, 12, parentPaint, false);
        var sink = new DiagnosticSink();
        using var zip = new ZipArchive(new MemoryStream(await Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        var doc = Read(zip, "word/document.xml");
        if (grouped)
        {
            Assert.Single(doc.Descendants(Group + "wgp"));
            Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("group resizing and stacking", StringComparison.Ordinal));
        }
        else
        {
            Assert.Empty(doc.Descendants(Group + "wgp"));
            Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("its own inline paragraph", StringComparison.Ordinal));
            AssertPicture(zip, Assert.Single(doc.Descendants(W + "txbxContent")));
        }
    }

    [Fact]
    public async Task GroupedFramePicturesRefundMemoryOnRefusalAndCancellation()
    {
        using var input = FloatingFrame("run-through", "foreground", "frame", 12, multiple: true);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(),
            (source, output, budget, sink, cancellationToken) => TextDocumentConverter.ConvertAsync(source, output,
                new(UnsupportedContentHandling.AllowLossy), budget, sink, cancellationToken),
            32 * 1024 * 1024);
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

    private static void AssertPicture(ZipArchive zip, XElement container) => AssertPicture(zip, container, "Nested picture");

    private static void AssertPicture(ZipArchive zip, XElement container, string description)
    {
        Assert.Empty(container.Descendants(Wp + "anchor"));
        var inline = Assert.Single(container.Descendants(Wp + "inline"));
        var extent = Assert.Single(inline.Elements(Wp + "extent"));
        Assert.Equal(30 * 12700, (int?)extent.Attribute("cx"));
        Assert.Equal(20 * 12700, (int?)extent.Attribute("cy"));
        Assert.Equal(description, (string?)Assert.Single(inline.Elements(Wp + "docPr")).Attribute("descr"));
        AssertImage(zip, inline);
    }

    private static void AssertImage(ZipArchive zip, XElement picture)
    {
        var image = (string?)Assert.Single(picture.Descendants(Drawing + "blip")).Attribute(Relationships + "embed");
        var rels = Read(zip, "word/_rels/document.xml.rels");
        var rel = Assert.Single(rels.Descendants(), e => (string?)e.Attribute("Id") == image && (string?)e.Attribute("Target") is not null);
        var target = "word/" + (string?)rel.Attribute("Target");
        using var media = (zip.GetEntry(target) ?? throw new InvalidDataException()).Open();
        using var bytes = new MemoryStream();
        media.CopyTo(bytes);
        Assert.Equal(Png, bytes.ToArray());
    }

    private static MemoryStream FloatingFrame(string wrap, string layer, string origin, int offset, bool multiple)
        => FloatingFrame(wrap, layer, origin, origin, offset, "", multiple);

    private static MemoryStream FloatingFrame(string wrap, string layer, string horizontal, string vertical, int offset, string parentPaint, bool multiple)
        => FloatingFrame(PicturePosition(wrap, layer, "from-left", "from-top", horizontal, vertical), offset, parentPaint, multiple);

    private static string PicturePosition(string wrap, string layer, string horizontal, string vertical, string horizontalOrigin, string verticalOrigin)
        => $"style:wrap=\"{wrap}\" style:run-through=\"{layer}\" style:horizontal-pos=\"{horizontal}\" style:horizontal-rel=\"{horizontalOrigin}\" "
            + $"style:vertical-pos=\"{vertical}\" style:vertical-rel=\"{verticalOrigin}\"";

    private static MemoryStream FloatingFrame(string pictureStyle, int offset, string parentPaint, bool multiple)
    {
        var pictures = Member("Front", offset, 7);
        if (multiple) { pictures += Member("Back", 15, 2) + Member("Last", 18, 7); }
        var frame = $"""
            <text:p>Body text
              <draw:frame draw:name="Parent" draw:style-name="Parent" text:anchor-type="paragraph" svg:x="15pt" svg:y="20pt" svg:width="200pt" svg:height="100pt">
                <draw:text-box>{pictures}<text:p>Inside text</text:p></draw:text-box>
              </draw:frame>
            </text:p>
            """;
        var styles = $"""
            <style:style style:name="Parent" style:family="graphic">
              <style:graphic-properties style:wrap="run-through" style:run-through="foreground" style:horizontal-pos="from-left" style:horizontal-rel="page" style:vertical-pos="from-top" style:vertical-rel="page" {parentPaint}/>
            </style:style>
            <style:style style:name="I" style:family="graphic">
              <style:graphic-properties {pictureStyle}/>
            </style:style>
            """;
        return ImagePackage(frame, styles, "", Png, "image/png");

        static string Member(string name, int y, int z)
            => Frame($"svg:x=\"10pt\" svg:y=\"{y}pt\" svg:width=\"30pt\" svg:height=\"20pt\" draw:z-index=\"{z}\"")
                .Replace("draw:name=\"test\"", $"draw:name=\"{name}\"", StringComparison.Ordinal)
                .Replace("text:anchor-type=\"as-char\"", "text:anchor-type=\"frame\"", StringComparison.Ordinal)
                .Replace("</draw:frame>", "<svg:desc>Nested picture</svg:desc></draw:frame>", StringComparison.Ordinal);
    }

    private static MemoryStream BackgroundPictureSource(string horizontal, string parentX, int offset, bool foreground)
        => LayeredPictureSource(horizontal, parentX, offset, "foreground", foreground ? "mixed" : "background");

    private static void AssertAnchorPosition(XElement anchor, string kind, string relative, int points)
    {
        var position = Assert.Single(anchor.Elements(Wp + kind));
        Assert.Equal(relative, (string?)position.Attribute("relativeFrom"));
        Assert.Equal(points * 12700, (int?)Assert.Single(position.Elements(Wp + "posOffset")));
    }

    private static void AssertGroupedPicturePosition(XDocument document, double x, double y)
    {
        var group = Assert.Single(document.Descendants(Group + "wgp"));
        var picture = Assert.Single(group.Elements(Picture + "pic"));
        var position = Assert.Single(picture.Descendants(Drawing + "off"));
        Assert.Equal((int)(x * 12700), (int?)position.Attribute("x"));
        Assert.Equal((int)(y * 12700), (int?)position.Attribute("y"));
    }

    private static MemoryStream LayeredPictureSource(string horizontal, string parentX, int offset, string parentLayer, string pictures)
    {
        var picture = Frame($"svg:x=\"{offset}pt\" svg:width=\"30pt\" svg:height=\"20pt\" draw:z-index=\"4\"")
            .Replace("text:anchor-type=\"as-char\"", "text:anchor-type=\"frame\"", StringComparison.Ordinal)
            .Replace("</draw:frame>", "<svg:desc>Background picture</svg:desc></draw:frame>", StringComparison.Ordinal);
        var background = pictures == "foreground" ? "" : picture;
        var foreground = pictures == "background" ? "" : picture.Replace("draw:style-name=\"I\"", "draw:style-name=\"Foreground\"", StringComparison.Ordinal)
            .Replace("draw:name=\"test\"", "draw:name=\"Foreground\"", StringComparison.Ordinal)
            .Replace("Background picture", "Foreground picture", StringComparison.Ordinal);
        var parentStyle = PicturePosition("run-through", parentLayer, horizontal, "from-top", "paragraph", "paragraph");
        var pictureStyle = PicturePosition("run-through", "background", "from-left", "bottom", "frame-content", "frame-content");
        return ImagePackage($"""
            <text:p>Body text
              <draw:frame draw:name="Parent" draw:style-name="Parent" text:anchor-type="paragraph" svg:x="{parentX}" svg:y="20pt" svg:width="200pt" svg:height="100pt">
                <draw:text-box>{background}{foreground}<text:p>Inside text</text:p></draw:text-box>
              </draw:frame>
            </text:p>
            """, $"""
            <style:style style:name="Parent" style:family="graphic"><style:graphic-properties {parentStyle} {AsymmetricInsets}/></style:style>
            <style:style style:name="I" style:family="graphic"><style:graphic-properties {pictureStyle} fo:margin-bottom="3pt"/></style:style>
            <style:style style:name="Foreground" style:family="graphic"><style:graphic-properties {pictureStyle.Replace("style:run-through=\"background\"", "style:run-through=\"foreground\"", StringComparison.Ordinal)} fo:margin-bottom="3pt"/></style:style>
            """, "", Png, "image/png");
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

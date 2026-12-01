using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHyperlinkTests;
using static Lokad.OdsOox.Tests.TextDocumentImageTests;
using static Lokad.OdsOox.Tests.TextDocumentNoteTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentNoteDrawingTests
{
    private const string Rectangle = """
        <draw:rect draw:style-name="I" draw:name="Boundary" text:anchor-type="as-char" svg:width="173pt" svg:height="36pt"><svg:title>Graphic title</svg:title><svg:desc>Graphic description</svg:desc></draw:rect>
        """;
    private static readonly string RectangleStyle = InlineStyle.Replace("<style:graphic-properties",
        "<style:graphic-properties draw:fill=\"solid\" draw:fill-color=\"#993399\" draw:stroke=\"none\"", StringComparison.Ordinal);

    [Fact]
    public async Task InlineNoteRectanglesRetainPaintAndPlacementWithLossPermission()
    {
        var authoredPicture = Frame("svg:width=\"30pt\" svg:height=\"18pt\"")
            .Replace("draw:style-name=\"I\"", "draw:style-name=\"Picture\"", StringComparison.Ordinal);
        var authoredSvg = Encoding.UTF8.GetBytes(SvgImageTests.Svg);
        var pictureStyle = InlineStyle.Replace("style:name=\"I\"", "style:name=\"Picture\"", StringComparison.Ordinal);
        var body = Body("footnote", Rectangle) + Body("endnote", Rectangle) + Body("footnote", authoredPicture);
        using var input = ImagePackage(body, RectangleStyle + pictureStyle, "", authoredSvg, "image/svg+xml");
        await RequiresLossAsync(input, "retains the inline rectangle as an SVG picture");
        var sink = new DiagnosticSink();
        var output = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic =>
        {
            Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Contains("without native shape editing", diagnostic.Message, StringComparison.Ordinal);
        });
        input.Position = 0;
        Assert.Equal(output, await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));

        using var authoredInput = ImagePackage(Body("footnote", authoredPicture), pictureStyle, "", authoredSvg, "image/svg+xml");
        var authoredOutput = await ConvertBytes(authoredInput);
        using var authoredZip = new ZipArchive(new MemoryStream(authoredOutput), ZipArchiveMode.Read);
        await Inspect(output, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
            XNamespace svg = "http://www.w3.org/2000/svg";
            XNamespace asvg = "http://schemas.microsoft.com/office/drawing/2016/SVG/main";
            XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
            XNamespace type = "http://schemas.openxmlformats.org/package/2006/content-types";
            var types = Read(zip, "[Content_Types].xml");
            var main = Read(zip, "word/document.xml");
            var mainRels = Read(zip, "word/_rels/document.xml.rels");
            Assert.Equal("CallCallCall", Text(main.Root!));
            Assert.Empty(main.Descendants(W + "drawing"));
            Assert.Equal(1, mainRels.Descendants(rel + "Relationship").Count(element => (string?)element.Attribute("Type") == r.NamespaceName + "/image"));
            string? firstGeneratedPart = null;
            foreach (var note in new[] { "footnote", "endnote" })
            {
                var ids = main.Descendants(W + (note + "Reference")).Select(element => (string?)element.Attribute(W + "id"));
                var story = Read(zip, $"word/{note}s.xml");
                var notes = story.Root!.Elements(W + note).Where(element => ids.Contains((string?)element.Attribute(W + "id"))).ToArray();
                Assert.Equal(note == "footnote" ? 2 : 1, notes.Length);
                var rectangleNote = notes[0];
                Assert.Equal("BeforeAfter", Text(rectangleNote));
                var drawing = Assert.Single(rectangleNote.Descendants(W + "drawing"));
                Assert.Equal("Before", Text(drawing.Parent!.ElementsBeforeSelf().Last()));
                Assert.Equal("After", Text(drawing.Parent!.ElementsAfterSelf().First()));
                var inline = Assert.Single(drawing.Elements(wp + "inline"));
                var extent = Assert.Single(inline.Elements(wp + "extent"));
                Assert.Equal("2197100", (string?)extent.Attribute("cx"));
                Assert.Equal("457200", (string?)extent.Attribute("cy"));
                var metadata = Assert.Single(inline.Elements(wp + "docPr"));
                Assert.Equal("Boundary", (string?)metadata.Attribute("name"));
                Assert.Equal("Graphic title", (string?)metadata.Attribute("title"));
                Assert.Equal("Graphic description", (string?)metadata.Attribute("descr"));

                var relationships = Read(zip, $"word/_rels/{note}s.xml.rels");
                var part = StoryImage(inline, relationships);
                firstGeneratedPart ??= part;
                Assert.Equal(firstGeneratedPart, part);
                Assert.DoesNotContain(mainRels.Descendants(rel + "Relationship"), element => (string?)element.Attribute("Target") == part);
                var partType = Assert.Single(types.Descendants(type + "Override"), element => (string?)element.Attribute("PartName") == "/word/" + part);
                Assert.Equal("image/svg+xml", (string?)partType.Attribute("ContentType"));
                var vector = Read(zip, "word/" + part).Root!;
                Assert.Equal(svg + "svg", vector.Name);
                Assert.Equal("0 0 173 36", (string?)vector.Attribute("viewBox"));
                var rectangle = Assert.Single(vector.Elements());
                Assert.Equal(svg + "rect", rectangle.Name);
                Assert.Equal("173", (string?)rectangle.Attribute("width"));
                Assert.Equal("36", (string?)rectangle.Attribute("height"));
                Assert.Equal("#993399", (string?)rectangle.Attribute("fill"));

                if (note == "footnote")
                {
                    var authored = Assert.Single(notes[1].Descendants(wp + "inline"));
                    var authoredPart = StoryImage(authored, relationships);
                    Assert.NotEqual(part, authoredPart);
                    using var media = zip.GetEntry("word/" + authoredPart)!.Open();
                    using var bytes = new MemoryStream();
                    media.CopyTo(bytes);
                    Assert.Equal(authoredSvg, bytes.ToArray());
                    var baseline = Assert.Single(Read(authoredZip, "word/footnotes.xml").Descendants(wp + "inline"));
                    Assert.Equal(StoryImage(baseline, Read(authoredZip, "word/_rels/footnotes.xml.rels")), authoredPart);
                }
            }
            Assert.Equal(2, zip.Entries.Count(entry => entry.FullName.EndsWith(".svg", StringComparison.Ordinal)));

            string StoryImage(XElement inline, XDocument relationships)
            {
                var blip = Assert.Single(inline.Descendants(asvg + "svgBlip"));
                var id = (string)blip.Attribute(r + "embed")!;
                var relationship = Assert.Single(relationships.Descendants(rel + "Relationship"), element => (string?)element.Attribute("Id") == id);
                Assert.Null(relationship.Attribute("TargetMode"));
                Assert.Equal(r.NamespaceName + "/image", (string?)relationship.Attribute("Type"));
                return (string)relationship.Attribute("Target")!;
            }
        });
    }

    [Theory]
    [InlineData("floating")]
    [InlineData("rounded")]
    [InlineData("transformed")]
    [InlineData("translucent")]
    [InlineData("stroked")]
    [InlineData("collapsed")]
    [InlineData("missing-width")]
    public async Task NoteRectanglesOutsideTheQualifiedProfileStayOmitted(string kind)
    {
        var rectangle = kind switch
        {
            "floating" => Rectangle.Replace("as-char", "paragraph", StringComparison.Ordinal),
            "rounded" => Rectangle.Replace("svg:width", "draw:corner-radius=\"1pt\" svg:width", StringComparison.Ordinal),
            "transformed" => Rectangle.Replace("svg:width", "draw:transform=\"translate(1pt 0pt)\" svg:width", StringComparison.Ordinal),
            "collapsed" => Rectangle.Replace("173pt", "0pt", StringComparison.Ordinal),
            "missing-width" => Rectangle.Replace(" svg:width=\"173pt\"", "", StringComparison.Ordinal),
            _ => Rectangle
        };
        var style = kind switch
        {
            "floating" => RectangleStyle.Replace("style:vertical-rel=\"baseline\"", "style:vertical-rel=\"paragraph\"", StringComparison.Ordinal),
            "translucent" => RectangleStyle.Replace("draw:stroke=", "draw:opacity=\"50%\" draw:stroke=", StringComparison.Ordinal),
            "stroked" => RectangleStyle.Replace("draw:stroke=\"none\"", "draw:stroke=\"solid\" svg:stroke-color=\"#000000\"", StringComparison.Ordinal),
            _ => RectangleStyle
        };
        using var input = Package(Body("footnote", rectangle), style, "");
        var diagnostic = kind switch
        {
            "transformed" => "transformed or partial",
            "missing-width" => "requires fixed dimensions",
            _ => "native shapes in footnotes or endnotes"
        };
        await RequiresLossAsync(input, diagnostic);
        var sink = new DiagnosticSink();
        var output = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.All(sink.Diagnostics, warning => Assert.DoesNotContain("as an SVG picture", warning.Message, StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(output), ZipArchiveMode.Read);
        Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal));
        Assert.Null(zip.GetEntry("word/_rels/footnotes.xml.rels"));
        var footnotes = Read(zip, "word/footnotes.xml");
        Assert.Equal("BeforeAfter", Text(footnotes.Root!));
        Assert.Empty(footnotes.Descendants(W + "drawing"));
    }

    [Fact]
    public async Task GeneratedNotePictureAdmissionsRefundOnRefusalOrCancellation()
    {
        using var source = Package(Body("footnote", Rectangle), RectangleStyle, "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(),
            (input, output, budget, sink, token) => TextDocumentConverter.ConvertAsync(input, output,
                new(UnsupportedContentHandling.AllowLossy), budget, sink, token), 16 * 1024 * 1024);
    }

    [Theory]
    [InlineData("footnote", "primitive")]
    [InlineData("endnote", "group")]
    [InlineData("footnote", "text-frame")]
    public async Task NoteShapesRequireLossPermissionAndRetainLabelText(string note, string kind)
    {
        const string size = "svg:width=\"30pt\" svg:height=\"18pt\"";
        const string label = "<text:p>First<text:tab/>second<text:line-break/>third</text:p><text:p>Another line</text:p>";
        const string inline = "text:anchor-type=\"as-char\" draw:style-name=\"I\"";
        var style = InlineStyle.Replace("<style:graphic-properties", "<style:graphic-properties draw:stroke=\"none\" draw:fill=\"solid\" draw:fill-color=\"#993399\"", StringComparison.Ordinal);
        var frame = kind switch
        {
            "primitive" => $"<draw:rect {inline} {size}>{label}</draw:rect>",
            "group" => $"<draw:g text:anchor-type=\"paragraph\"><draw:rect draw:style-name=\"I\" {size}>{label}</draw:rect><draw:ellipse draw:style-name=\"I\" svg:x=\"30pt\" {size}><text:p>Group sibling</text:p></draw:ellipse></draw:g>",
            _ => $"<draw:frame {inline} {size}><draw:text-box>{label}</draw:text-box></draw:frame>"
        };
        using var input = Package(Body(note, frame) + $"<text:p><draw:rect {inline} {size}/></text:p>", style, "");
        await RequiresLossAsync(input, "native shapes in footnotes or endnotes");

        var sink = new DiagnosticSink();
        var output = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("visible label text", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await Inspect(output, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var story = Read(zip, $"word/{note}s.xml");
            Assert.Single(story.Descendants(W + (note + "Ref")));
            Assert.Empty(story.Descendants(W + "drawing"));
            var expected = "Before\nFirst\tsecond\nthird\nAnother line\n" + (kind == "group" ? "Group sibling\n" : "") + "After";
            Assert.Equal(expected, Text(story.Root!));
            Assert.Single(Read(zip, "word/document.xml").Descendants(W + "drawing"));
        });
    }

    [Theory]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public async Task FloatingNotePicturesRequireLossPermissionAndMatchInlinePictures(string note)
    {
        var inline = Frame("svg:width=\"30pt\" svg:height=\"18pt\"");
        var floating = inline.Replace("draw:style-name=\"I\" text:anchor-type=\"as-char\"", "text:anchor-type=\"paragraph\"", StringComparison.Ordinal);
        using var strict = ImagePackage(Body(note, inline), InlineStyle, "", Png, "image/png");
        using var input = ImagePackage(Body(note, floating), InlineStyle, "", Png, "image/png");
        var expected = await ConvertBytes(strict);
        await RequiresLossAsync(input, "lays out pictures");

        var sink = new DiagnosticSink();
        var output = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("retained inline", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(expected, output);
        await Inspect(output, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
            var story = Read(zip, $"word/{note}s.xml");
            Assert.Single(story.Descendants(wp + "inline"));
            Assert.Equal("BeforeAfter", Text(story.Root!));
        });
    }

    private static string Body(string note, string drawing)
        => "<text:p>Call" + Note(note, note == "footnote" ? "1" : "i", "<text:p>Before" + drawing + "After</text:p>", "") + "</text:p>";

    private static async Task RequiresLossAsync(MemoryStream input, string message)
    {
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains(message, error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
    }
}

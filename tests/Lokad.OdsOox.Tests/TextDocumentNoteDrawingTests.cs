using System.IO.Compression;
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

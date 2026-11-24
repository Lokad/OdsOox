using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeaderFooterTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentHeaderPaintOrderTests
{
    private const string Setting = "PaintHellOverHeaderFooter";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    [Theory]
    [InlineData("header", "false", 38)]
    [InlineData("footer", "1", 704)]
    [InlineData("header", null, 38)]
    public async Task BackgroundBodyDrawingAndBoundStoryRequireLossPermission(string kind, string? value, int y)
    {
        using var source = Source(Place("paragraph", 38, y, false), Story(kind, "<text:p>Story text</text:p>"), "background", value);
        var strict = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal(value is null ? "content.xml" : "settings.xml", strict.Diagnostic.Part);
        Assert.Contains(Setting, strict.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(strict.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));

        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = Read(zip, "word/document.xml");
        var anchor = Assert.Single(document.Descendants(Wp + "anchor"));
        Assert.Equal("1", (string?)anchor.Attribute("behindDoc"));
        Assert.Single(anchor.Elements(Wp + "wrapNone"));
        var reference = Assert.Single(document.Descendants(W + (kind + "Reference")),
            node => (string?)node.Attribute(W + "type") == "default");
        var relationship = Assert.Single(Read(zip, "word/_rels/document.xml.rels").Root!.Elements(),
            node => (string?)node.Attribute("Id") == (string?)reference.Attribute(R + "id"));
        var story = Read(zip, "word/" + (string?)relationship.Attribute("Target"));
        Assert.Equal("Story text", Assert.Single(story.Descendants(W + "t")).Value);
    }

    [Theory]
    [InlineData("foreground", "<style:header><text:p>Visible</text:p></style:header>", true)]
    [InlineData("background", "", true)]
    [InlineData("background", "<style:header/>", true)]
    [InlineData("background", "<style:footer style:display=\"false\"><text:p>Hidden</text:p></style:footer>", true)]
    [InlineData("background", "<style:header><text:p>Unused master</text:p></style:header>", false)]
    public async Task InactivePaintOrderProducesIdenticalOutputWithOrWithoutTheFlag(string layer, string stories, bool useMaster)
    {
        var drawing = Place("paragraph", 38, 38, false);
        using var source = Source(drawing, stories, layer, "false", useMaster);
        using var control = Source(drawing, stories, layer, "", useMaster);
        Assert.Equal(await ConvertBytes(control), await ConvertBytes(source));
    }

    [Fact]
    public async Task DrawingInTheHeaderStaysIndependentOfBodyPaintOrder()
    {
        using var source = Source("<text:p>Body text</text:p>", Story("header", Place("paragraph", 38, 38, false)), "background", "true");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var anchor = Assert.Single(Read(zip, "word/header1.xml").Descendants(Wp + "anchor"));
        Assert.Equal("1", (string?)anchor.Attribute("behindDoc"));
    }

    [Theory]
    [InlineData("string", "false", false)]
    [InlineData("boolean", "no", false)]
    [InlineData("boolean", "false", true)]
    public async Task HeaderPaintOrderRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        using var source = Package("<text:p/>", "", "");
        var setting = Item(Setting, type, value);
        AddSettings(source, Group("configuration-settings", duplicate ? setting + Item(Setting, "boolean", "true") : setting));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
    }

    private static string Story(string kind, string body) => "<style:" + kind + ">" + body + "</style:" + kind + ">";

    private static MemoryStream Source(string body, string stories, string layer, string? value, bool useMaster = true)
    {
        var graphics = GraphicProperties("style:wrap=\"run-through\" style:run-through=\"" + layer
            + "\" style:horizontal-rel=\"page\" style:vertical-rel=\"page\" style:flow-with-text=\"false\"");
        const string alternateMaster = "<style:master-page style:name=\"B\" style:page-layout-name=\"Page\"/>";
        var first = "<text:p text:style-name=\"" + (useMaster ? "A" : "B") + "\">Start</text:p>";
        var source = Package(first + body, BodyStyles + graphics, Styles(stories, graphics, alternateMaster));
        if (value is not null)
        {
            AddSettings(source, Group("configuration-settings", Item("UseFormerObjectPositioning", "boolean", "false")
                + Item("DoNotCaptureDrawObjsOnPage", "boolean", "true") + (value.Length == 0 ? "" : Item(Setting, "boolean", value))));
        }
        return source;
    }
}

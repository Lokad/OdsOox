using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentBackgroundDrawingTests
{
    private const string Setting = "BackgroundParaOverDrawings";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    [Theory]
    [InlineData("paragraph", null)]
    [InlineData("paragraph", "0")]
    [InlineData("cell", "false")]
    [InlineData("row", "true")]
    [InlineData("table", "true")]
    public async Task UnmatchedBackgroundOrderRequiresLossPermission(string fill, string? value)
    {
        var inheritedFill = fill is "row" or "table";
        using var source = Source(fill, "background", value);
        var strict = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal(value is null || inheritedFill ? "content.xml" : "settings.xml", strict.Diagnostic.Part);
        Assert.Contains(inheritedFill ? "table or row fills" : Setting, strict.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(strict.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        AssertNativeLayer(bytes, fill, true);
    }

    [Theory]
    [InlineData("paragraph", "background", "true")]
    [InlineData("cell", "background", "1")]
    [InlineData("paragraph", "foreground", "false")]
    [InlineData("transparent", "background", "false")]
    public async Task MatchingOrInactiveBackgroundOrderKeepsNativeDrawingAndShading(string fill, string layer, string value)
    {
        using var source = Source(fill, layer, value);
        AssertNativeLayer(await ConvertBytes(source), fill, layer == "background");
    }

    [Theory]
    [InlineData("string", "false", false)]
    [InlineData("boolean", "no", false)]
    [InlineData("boolean", "false", true)]
    public async Task BackgroundPaintOrderRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        using var source = Package("<text:p/>", "", "");
        var setting = Item(Setting, type, value);
        AddSettings(source, Group("configuration-settings", duplicate ? setting + Item(Setting, "boolean", "true") : setting));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
    }

    private static void AssertNativeLayer(byte[] bytes, string fill, bool behind)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = Read(zip, "word/document.xml");
        var anchor = Assert.Single(document.Descendants(Wp + "anchor"));
        Assert.Equal(behind ? "1" : "0", (string?)anchor.Attribute("behindDoc"));
        Assert.Single(anchor.Elements(Wp + "wrapNone"));
        var parent = fill is "paragraph" or "transparent" ? "pPr" : "tcPr";
        var shade = Assert.Single(document.Descendants(W + parent).Elements(W + "shd"));
        Assert.Equal(fill == "transparent" ? "nil" : "clear", (string?)shade.Attribute(W + "val"));
        Assert.Equal(fill == "transparent" ? null : "22CC55", (string?)shade.Attribute(W + "fill"));
    }

    private static MemoryStream Source(string fill, string layer, string? value)
    {
        var automatic = GraphicProperties("style:wrap=\"run-through\" style:run-through=\"" + layer
            + "\" style:horizontal-rel=\"page\" style:vertical-rel=\"page\"");
        var drawing = Place("paragraph", 210, 81, false);
        var family = fill switch { "paragraph" or "transparent" => "paragraph", "table" => "table", _ => "table-" + fill };
        automatic += "<style:style style:name=\"Shade\" style:family=\"" + family + "\"><style:" + family
            + "-properties fo:background-color=\"" + (fill == "transparent" ? "transparent" : "#22cc55") + "\"/></style:style>";
        var body = family == "paragraph" ? "<text:p text:style-name=\"Shade\">Image</text:p>" + drawing
            : Element("table") + "<table:table-column/>" + Element("table-row") + Element("table-cell")
                + "<text:p>Image</text:p></table:table-cell></table:table-row></table:table>" + drawing;
        var source = Package(body, automatic, "");
        if (value is not null)
        {
            AddSettings(source, Group("configuration-settings", Item("UseFormerObjectPositioning", "boolean", "false")
                + Item("DoNotCaptureDrawObjsOnPage", "boolean", "true") + Item(Setting, "boolean", value)));
        }
        return source;

        string Element(string name) => "<table:" + name + (family == name ? " table:style-name=\"Shade\"" : "") + ">";
    }
}

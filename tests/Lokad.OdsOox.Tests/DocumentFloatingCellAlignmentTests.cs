using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentFloatingCellAlignmentTests
{
    private const string Setting = "ForceTopAlignmentInCellWithFloatingAnchor";
    private const string Influence = "ConsiderTextWrapOnObjPos";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    [Theory]
    [InlineData("run-through", "true", "middle", "center", "wrapNone")]
    [InlineData("parallel", "false", "bottom", "bottom", "wrapSquare")]
    public async Task ConfinedDrawingGetsLegacyAlignmentWithoutChangingTheCellProperty(string wrap, string force, string alignment, string native, string wrapping)
    {
        using var source = Source(wrap, "cell", alignment, "true", force);
        using var package = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var compat = Read(package, "word/settings.xml").Descendants(W + "compat").Single();
        Assert.Equal("1", (string?)Assert.Single(compat.Elements(W + "doNotVertAlignCellWithSp")).Attribute(W + "val"));
        Assert.Equal("14", CompatibilityMode(compat));
        Assert.Single(Read(package, "word/_rels/document.xml.rels").Root?.Elements() ?? [],
            node => (string?)node.Attribute("Target") == "settings.xml" && ((string?)node.Attribute("Type"))?.EndsWith("/settings", StringComparison.Ordinal) == true);
        var document = Read(package, "word/document.xml");
        Assert.Equal(native, (string?)Assert.Single(document.Descendants(W + "vAlign")).Attribute(W + "val"));
        var anchor = Assert.Single(document.Descendants(Wp + "anchor"));
        Assert.Equal("1", (string?)anchor.Attribute("layoutInCell"));
        Assert.Single(anchor.Elements(Wp + wrapping));
    }

    [Theory]
    [InlineData("cell", "middle", "false")]
    [InlineData("cell", "middle", null)]
    [InlineData("cell", "top", "true")]
    [InlineData("inline", "middle", "true")]
    public async Task InactiveForceDoesNotChangeTheNativePackage(string drawing, string alignment, string? influence)
    {
        using var source = Source("run-through", drawing, alignment, influence, "1");
        using var control = Source("run-through", drawing, alignment, influence, null);
        Assert.Equal(await ConvertBytes(control), await ConvertBytes(source));
    }

    [Theory]
    [InlineData("external")]
    [InlineData("neighbor")]
    [InlineData("negative")]
    [InlineData("mode15")]
    public async Task UnqualifiedOverlapOrLayoutModeRetainsAuthoredAlignmentWithLossPermission(string drawing)
    {
        using var source = Source("run-through", drawing, "middle", "true", "true");
        using var control = Source("run-through", drawing, "middle", "true", "false");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting, error.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal(await ConvertBytes(control), bytes);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Single(Read(zip, "word/document.xml").Descendants(Wp + "anchor"));
        if (drawing == "mode15")
        {
            var compat = Assert.Single(Read(zip, "word/settings.xml").Descendants(W + "compat"));
            Assert.Equal("15", CompatibilityMode(compat));
            Assert.Empty(compat.Elements(W + "doNotVertAlignCellWithSp"));
        }
    }

    [Fact]
    public async Task DocumentWideSwitchCannotTopAlignAnUnforcedThroughDrawing()
    {
        using var source = Source("parallel", "mixed", "middle", "true", "false");
        var sink = new DiagnosticSink();
        var bytes = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(Influence, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Null(zip.GetEntry("word/settings.xml"));
        Assert.Equal(2, Read(zip, "word/document.xml").Descendants(Wp + "anchor").Count());
    }

    [Theory]
    [InlineData("string", "true", false)]
    [InlineData("boolean", "yes", false)]
    [InlineData("boolean", "1", true)]
    public async Task ForceRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        using var source = Package("<text:p/>", "", "");
        var item = Item(Setting, type, value);
        AddSettings(source, Group("configuration-settings", duplicate ? item + Item(Setting, "boolean", "false") : item));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static string? CompatibilityMode(XElement compat) => (string?)Assert.Single(compat.Elements(W + "compatSetting"),
        element => (string?)element.Attribute(W + "name") == "compatibilityMode").Attribute(W + "val");

    private static MemoryStream Source(string wrap, string drawing, string alignment, string? influence, string? force)
    {
        const string CellPlacement = "style:horizontal-rel=\"paragraph\" style:vertical-rel=\"paragraph\" style:flow-with-text=\"true\"";
        const string PagePlacement = "style:horizontal-rel=\"page\" style:vertical-rel=\"page\" style:flow-with-text=\"false\"";
        const string InlinePlacement = "style:vertical-rel=\"baseline\"";
        var location = drawing == "external" ? PagePlacement : drawing == "inline" ? InlinePlacement : CellPlacement;
        var graphic = GraphicProperties(location + " style:wrap=\"" + wrap + "\""
            + (wrap == "run-through" ? " style:run-through=\"background\"" : ""));
        var styles = "<style:style style:name=\"Row\" style:family=\"table-row\"><style:table-row-properties style:row-height=\"140pt\"/></style:style>"
            + "<style:style style:name=\"Col\" style:family=\"table-column\"><style:table-column-properties style:column-width=\"200pt\"/></style:style>"
            + "<style:style style:name=\"Cell\" style:family=\"table-cell\"><style:table-cell-properties style:vertical-align=\"" + alignment + "\"/></style:style>";
        var image = Place(drawing == "inline" ? "as-char" : "paragraph", drawing == "neighbor" ? 240 : 35,
            drawing == "negative" ? -130 : drawing == "external" ? 90 : 6, false);
        var body = drawing == "external" ? image + Table("<text:p>Cell text</text:p>", false) : Table(image, drawing == "neighbor");
        if (drawing == "mixed")
        {
            graphic += GraphicProperties(CellPlacement + " style:wrap=\"run-through\"").Replace("Square", "Other", StringComparison.Ordinal);
            body += Table(image.Replace("Square", "Other", StringComparison.Ordinal), false);
        }
        var source = Package(body, graphic + styles, drawing == "mode15" ? Mode15 : "");
        AddSettings(source, Group("configuration-settings", Item("UseFormerObjectPositioning", "boolean", "false")
            + Item("DoNotCaptureDrawObjsOnPage", "boolean", "true")
            + (influence is null ? "" : Item(Influence, "boolean", influence)) + (force is null ? "" : Item(Setting, "boolean", force))));
        return source;
    }

    private static string Table(string content, bool neighbor)
    {
        const string Column = "<table:table-column table:style-name=\"Col\"/>";
        const string Cell = "<table:table-cell table:style-name=\"Cell\">";
        return "<table:table>" + Column + (neighbor ? Column : "") + "<table:table-row table:style-name=\"Row\">"
            + Cell + content + "</table:table-cell>" + (neighbor ? Cell + "<text:p>Neighbor</text:p></table:table-cell>" : "")
            + "</table:table-row></table:table>";
    }
}

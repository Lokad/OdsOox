using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentDrawingWrapPositionTests
{
    private const string Setting = "ConsiderTextWrapOnObjPos";

    [Theory]
    [InlineData("as-char", "false")]
    [InlineData("page", "true")]
    [InlineData("paragraph", "true")]
    public async Task InlineAndUnboundedThroughDrawingsUseTheNativePlacement(string anchor, string consider)
    {
        var placement = anchor == "as-char" ? "" : "style:horizontal-rel=\"page\" style:vertical-rel=\"page\"";
        var style = GraphicProperties(placement + " style:wrap=\"run-through\"");
        var body = Place(anchor, 300, 125, false);
        using var baseline = Package(body, style, "");
        using var source = Package(body, style, "");
        DeclareSetting(source, consider);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(source));
    }

    [Theory]
    [InlineData("parallel", "middle", "false", "center")]
    [InlineData("parallel", "bottom", "false", "bottom")]
    [InlineData("run-through", "middle", "true", "center")]
    public async Task FlowConstrainedDrawingsKeepTheAuthoredCellAlignment(string wrap, string alignment, string consider, string expected)
    {
        using var source = CellDrawing(wrap, alignment);
        using var baseline = CellDrawing(wrap, alignment);
        DeclareSetting(source, consider);
        var output = await ConvertBytes(source);
        Assert.Equal(await ConvertBytes(baseline), output);
        using var zip = new ZipArchive(new MemoryStream(output), ZipArchiveMode.Read);
        var document = Read(zip, "word/document.xml");
        var align = Assert.Single(document.Descendants(W + "vAlign"));
        Assert.Equal(expected, align.Attribute(W + "val")?.Value);
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        var drawing = Assert.Single(document.Descendants(wp + "anchor"));
        Assert.Equal("1", drawing.Attribute("layoutInCell")?.Value);
    }

    [Theory]
    [InlineData("middle")]
    [InlineData("bottom")]
    public async Task WriterWrapInfluenceCanOverrideAuthoredCellAlignment(string alignment)
    {
        using var baseline = CellDrawing("parallel", alignment);
        using var source = CellDrawing("parallel", alignment);
        DeclareSetting(source, "true");

        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting, error.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await ConvertBytes(baseline), await Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains(Setting, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MalformedWrapPositionIsInvalidInAnEmptyDocument()
    {
        using var source = Package("<text:p/>", "", "");
        DeclareSetting(source, "yes");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static MemoryStream CellDrawing(string wrap, string alignment)
    {
        var graphic = GraphicProperties($"style:horizontal-rel=\"paragraph\" style:vertical-rel=\"paragraph\" style:wrap=\"{wrap}\" style:flow-with-text=\"true\"");
        var cell = $"<style:style style:name=\"MeasureCell\" style:family=\"table-cell\"><style:table-cell-properties style:vertical-align=\"{alignment}\"/></style:style>";
        var body = Place("paragraph", 110, 0, true).Replace("<table:table-cell>", "<table:table-cell table:style-name=\"MeasureCell\">", StringComparison.Ordinal);
        return Package(body, graphic + cell, "");
    }

    private static void DeclareSetting(MemoryStream source, string consider)
        => AddSettings(source, Group("configuration-settings", Item(Setting, "boolean", consider)
            + Item("DoNotCaptureDrawObjsOnPage", "boolean", "true") + Item("UseFormerObjectPositioning", "boolean", "false")));
}

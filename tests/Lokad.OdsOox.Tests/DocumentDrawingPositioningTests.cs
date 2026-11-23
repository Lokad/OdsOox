using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentDrawingPositioningTests
{
    [Theory]
    [InlineData("paragraph", "paragraph", "from-top", "false")]
    [InlineData("char", "paragraph", "from-top", "false")]
    [InlineData("paragraph", "paragraph", "bottom", "true")]
    [InlineData("paragraph", "page", "from-top", "true")]
    [InlineData("as-char", "baseline", "bottom", "true")]
    public async Task QualifiedOriginsPreserveTheNativeDrawing(string anchor, string verticalReference, string alignment, string former)
    {
        using var baseline = Source(anchor, verticalReference, alignment);
        using var source = Source(anchor, verticalReference, alignment);
        AddSettings(source, Group("configuration-settings", PlacementSettings(former)));
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(source));
    }

    [Theory]
    [InlineData("paragraph", "from-top", "true")]
    [InlineData("char", "top", "true")]
    [InlineData("paragraph", "middle", null)]
    public async Task LegacyParagraphOriginReportsTheLayoutDifference(string anchor, string alignment, string? former)
    {
        using var baseline = Source(anchor, "paragraph", alignment);
        using var source = Source(anchor, "paragraph", alignment);
        AddSettings(source, Group("configuration-settings", PlacementSettings(former)));

        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("UseFormerObjectPositioning", error.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await ConvertBytes(baseline), await Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("preceding paragraph spacing", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DuplicateFormerPositioningFailsValidation()
    {
        using var source = Package("<text:p>Text</text:p>", "", "");
        AddSettings(source, Group("configuration-settings", PlacementSettings("0") + Item("UseFormerObjectPositioning", "boolean", "true")));
        await TextDocumentTableEdgeTests.Reject(source, ConversionFailure.InvalidInput);
    }

    private static MemoryStream Source(string anchor, string verticalReference, string alignment)
    {
        var horizontal = anchor == "as-char" ? "" : "style:horizontal-rel=\"page\"";
        var style = GraphicProperties($"{horizontal} style:vertical-rel=\"{verticalReference}\" style:vertical-pos=\"{alignment}\" style:wrap=\"run-through\"");
        return Package("<text:p>Previous</text:p>" + Place(anchor, 300, 4, false), style, "");
    }

    private static string PlacementSettings(string? former)
        => Item("DoNotCaptureDrawObjsOnPage", "boolean", "true")
            + (former is null ? "" : Item("UseFormerObjectPositioning", "boolean", former));
}

using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentFormerTextWrappingTests
{
    private const string Setting = "UseFormerTextWrapping";

    [Theory]
    [InlineData("", "true")]
    [InlineData("as-char", "false")]
    [InlineData("paragraph", "true")]
    public async Task DormantPolicyLeavesThePackageByteIdentical(string anchor, string flag)
    {
        var body = anchor.Length == 0 ? "<text:p>Plain text</text:p>" : Place(anchor, 30, 125, false);
        var style = GraphicProperties("style:wrap=\"run-through\"");
        using var baseline = Source(body, style, null);
        using var input = Source(body, style, flag);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(input));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task InteractingDrawingsRequireLossPermission(string flag)
    {
        var body = Place("paragraph", 30, 125, false);
        var style = GraphicProperties("style:wrap=\"parallel\"");
        using var baseline = Source(body, style, null);
        using var input = Source(body, style, flag);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting, error.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var sink = new DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(Setting, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(await ConvertBytes(baseline), output);
    }

    [Fact]
    public async Task InvalidBooleanFailsEvenWhenNoDrawingsArePresent()
    {
        using var input = Source("<text:p/>", "", "on");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static MemoryStream Source(string body, string styles, string? flag)
    {
        var source = Package(body, styles, "");
        AddSettings(source, Group("configuration-settings", Item("DoNotCaptureDrawObjsOnPage", "boolean", "true")
            + Item("UseFormerObjectPositioning", "boolean", "false") + (flag is null ? "" : Item(Setting, "boolean", flag))));
        return source;
    }
}

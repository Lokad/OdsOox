using static Lokad.OdsOox.Tests.DocumentSettingsTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentFrameOffsetTests
{
    private const string Table = "<table:table><table:table-column/><table:table-row><table:table-cell><text:p>Cell content</text:p></table:table-cell></table:table-row></table:table>";
    private const string Rectangles = """
        <text:p>Anchor
        <draw:rect draw:style-name="Wrapped" text:anchor-type="char" svg:x="-10pt" svg:y="-20pt" svg:width="310pt" svg:height="50pt"/>
        <draw:rect draw:style-name="Through" text:anchor-type="char" svg:x="30pt" svg:y="20pt" svg:width="50pt" svg:height="60pt"/>
        </text:p>
        """;
    private const string Styles = """
        <style:style style:name="Wrapped" style:family="graphic">
          <style:graphic-properties draw:fill="solid" draw:fill-color="#339933" draw:stroke="none" style:wrap="parallel" style:horizontal-pos="from-left" style:horizontal-rel="paragraph" style:vertical-pos="from-top" style:vertical-rel="paragraph"/>
        </style:style>
        <style:style style:name="Through" style:family="graphic">
          <style:graphic-properties draw:fill="solid" draw:fill-color="#993333" draw:stroke="none" style:wrap="run-through" style:horizontal-pos="from-left" style:horizontal-rel="paragraph" style:vertical-pos="from-top" style:vertical-rel="paragraph"/>
        </style:style>
        <style:style style:name="Inline" style:family="graphic">
          <style:graphic-properties draw:fill="solid" draw:fill-color="#993333" draw:stroke="none"/>
        </style:style>
        """;
    private const string Mode15 = """
        <office:styles><style:default-style style:family="paragraph">
          <style:paragraph-properties fo:hyphenation-keep="page"/>
          <style:text-properties fo:hyphenate="true"/>
        </style:default-style></office:styles>
        """;

    [Theory]
    [InlineData("table")]
    [InlineData("inline")]
    [InlineData("isolated")]
    [InlineData("absolute")]
    public async Task InactiveOffsetsLeaveStrictPackagesByteIdentical(string layout)
    {
        var body = layout switch
        {
            "table" => Table,
            "inline" => "<text:p><draw:rect draw:style-name=\"Inline\" text:anchor-type=\"as-char\" svg:width=\"25pt\" svg:height=\"15pt\"/></text:p>" + Table,
            "isolated" => "<text:p><draw:rect draw:style-name=\"Through\" text:anchor-type=\"paragraph\" svg:width=\"25pt\" svg:height=\"15pt\"/></text:p>",
            _ => Rectangles.Replace("text:anchor-type=\"char\"", "text:anchor-type=\"page\"", StringComparison.Ordinal)
        };
        using var baseline = TextDocumentConversionTests.Package(body, Styles, "");
        using var authored = TextDocumentConversionTests.Package(body, Styles, "");
        AddOffsets(authored, false, false);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await TextDocumentConversionTests.ConvertBytes(authored));
    }

    [Theory]
    [InlineData(true, true, null)]
    [InlineData(false, false, "AddFrameOffsets")]
    [InlineData(false, true, "AddFrameOffsets")]
    [InlineData(true, false, "AddVerticalFrameOffsets")]
    [InlineData(null, true, "AddFrameOffsets")]
    [InlineData(true, null, "AddVerticalFrameOffsets")]
    public Task InteractingDrawingOffsetsUseNativePlacementOrReportTheActiveDifference(bool? horizontal, bool? vertical, string? diagnostic)
        => AssertOffsetsAsync(Rectangles, "", horizontal, vertical, diagnostic);

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "AddFrameOffsets")]
    public Task Mode15SelectedByBoundaryHyphenationUsesTheUnshiftedOrigin(bool enabled, string? diagnostic)
        => AssertOffsetsAsync(Rectangles.Replace("-20pt", "0pt", StringComparison.Ordinal), Mode15, enabled, enabled, diagnostic);

    [Fact]
    public Task Mode15ReportsTheRiskOfClampingANegativeWrappedAnchor()
        => AssertOffsetsAsync(Rectangles, Mode15, false, false, "can clamp the negative paragraph-relative offset");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WrappedFloatingFrameBesideATableRetainsBothWithLossPermission(bool vertical)
        => AssertOffsetsAsync("<text:p><draw:frame draw:style-name=\"Wrapped\" text:anchor-type=\"paragraph\" svg:width=\"90pt\" svg:height=\"84pt\">"
            + "<draw:text-box><text:p>Frame content</text:p></draw:text-box></draw:frame></text:p>" + Table, "",
            true, vertical, "AddVerticalFrameOffsets");

    [Fact]
    public async Task DuplicateVerticalOffsetSettingIsInvalid()
    {
        using var source = TextDocumentConversionTests.Package("<text:p>Text</text:p>", "", "");
        AddSettings(source, Group("configuration-settings", Item("AddVerticalFrameOffsets", "boolean", "true")
            + Item("AddVerticalFrameOffsets", "boolean", "false")));
        await TextDocumentTableEdgeTests.Reject(source, ConversionFailure.InvalidInput);
    }

    private static async Task AssertOffsetsAsync(string body, string namedStyles, bool? horizontal, bool? vertical, string? diagnostic)
    {
        using var baseline = TextDocumentConversionTests.Package(body, Styles, namedStyles);
        using var authored = TextDocumentConversionTests.Package(body, Styles, namedStyles);
        var expected = await TextDocumentConversionTests.ConvertBytes(baseline);
        AddOffsets(authored, horizontal, vertical);
        if (diagnostic is null)
        {
            Assert.Equal(expected, await TextDocumentConversionTests.ConvertBytes(authored));
            return;
        }
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        foreach (var handling in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            authored.Position = 0;
            using var output = new MemoryStream();
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(authored, output, new(handling), budget, sink, CancellationToken.None);
            if (handling == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => conversion);
                Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            }
            else
            {
                await conversion;
                Assert.Equal(expected, output.ToArray());
            }
            var report = Assert.Single(sink.Diagnostics);
            Assert.Equal("settings.xml", report.Part);
            Assert.Contains(diagnostic, report.Message, StringComparison.Ordinal);
            Assert.Equal(0, budget.Current);
        }
    }

    private static void AddOffsets(MemoryStream source, bool? horizontal, bool? vertical)
    {
        AddSettings(source, Group("configuration-settings", Flag("AddFrameOffsets", horizontal)
            + Flag("AddVerticalFrameOffsets", vertical) + Flag("UseFormerObjectPositioning", false)
            + Flag("DoNotCaptureDrawObjsOnPage", true)));
        static string Flag(string name, bool? enabled) => enabled is null ? "" : Item(name, "boolean", enabled == true ? "true" : "false");
    }
}

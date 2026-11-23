using static Lokad.OdsOox.Tests.DocumentDrawingPageCaptureTests;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentInlineMinimumHeightTests
{
    private const string Setting = "MsWordCompMinLineHeightByFly";
    private const string InlineProperties = "style:vertical-rel=\"baseline\" text:anchor-type=\"as-char\"";
    private const string FloatingProperties = "style:wrap=\"run-through\" text:anchor-type=\"paragraph\"";
    private const string InlineAnchor = " text:anchor-type=\"as-char\"";

    [Theory]
    [InlineData("plain", "true")]
    [InlineData("unused-style", "false")]
    [InlineData("explicit-anchor", "true")]
    [InlineData("group-member", "false")]
    public async Task InactivePolicyMatchesTheSameDocumentWithoutTheSetting(string caseName, string flag)
    {
        var style = GraphicProperties(caseName == "unused-style" ? FloatingProperties : "text:anchor-type=\"as-char\"");
        var unanchored = Place("as-char", 30, 35, false).Replace(InlineAnchor, "", StringComparison.Ordinal);
        var body = caseName switch
        {
            "plain" => "<text:p>No drawing</text:p>",
            "unused-style" => unanchored,
            "explicit-anchor" => Place("paragraph", 30, 35, false),
            _ => unanchored.Replace("<draw:rect", "<draw:g text:anchor-type=\"paragraph\"><draw:rect", StringComparison.Ordinal)
                .Replace("</text:p>", "</draw:g></text:p>", StringComparison.Ordinal)
        };
        if (caseName == "unused-style") { style += NamedGraphic("Unused", InlineProperties); }
        using var expected = Source(body, style, "", null);
        using var configured = Source(body, style, "", flag);
        Assert.Equal(await ConvertBytes(expected), await ConvertBytes(configured));
    }

    [Theory]
    [InlineData("direct", "true")]
    [InlineData("parent-style", "false")]
    [InlineData("header-scope", "true")]
    [InlineData("default-graphic", "false")]
    [InlineData("unstyled-frame", "true")]
    public async Task AppliedInlineAnchorsRequirePermissionInBodyAndHeaders(string caseName, string flag)
    {
        var body = Place("as-char", 0, 0, false);
        var contentStyles = GraphicProperties("style:vertical-rel=\"baseline\"");
        var namedStyles = "";
        if (caseName != "direct") { body = body.Replace(InlineAnchor, "", StringComparison.Ordinal); }
        switch (caseName)
        {
            case "parent-style":
                contentStyles = contentStyles.Replace("style:family=\"graphic\"", "style:family=\"graphic\" style:parent-style-name=\"Parent\"", StringComparison.Ordinal);
                namedStyles = "<office:styles>" + NamedGraphic("Parent", InlineProperties) + "</office:styles>";
                break;
            case "header-scope":
                namedStyles = TextDocumentHeaderFooterTests.Styles("<style:header>" + body + "</style:header>", GraphicProperties(InlineProperties), "");
                contentStyles = TextDocumentHeaderFooterTests.BodyStyles + GraphicProperties(FloatingProperties);
                body = "<text:p text:style-name=\"A\">Body text</text:p>";
                break;
            case "default-graphic":
                namedStyles = "<office:styles><style:default-style style:family=\"graphic\"><style:graphic-properties "
                    + InlineProperties + "/></style:default-style></office:styles>";
                break;
            case "unstyled-frame":
                body = "<text:p>Text <draw:frame svg:width=\"40pt\" svg:height=\"20pt\"><draw:text-box><text:p>Frame</text:p></draw:text-box></draw:frame></text:p>";
                contentStyles = "";
                break;
        }
        using var expected = Source(body, contentStyles, namedStyles, null);
        using var configured = Source(body, contentStyles, namedStyles, flag);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(configured));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting, error.Diagnostic.Message, StringComparison.Ordinal);

        configured.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await ConvertBytes(expected), await Convert(configured, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Fact]
    public async Task TheFlagMustBeBooleanEvenWithPlainText()
    {
        using var source = Source("<text:p/>", "", "", "on");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static string NamedGraphic(string name, string positioning)
        => GraphicProperties(positioning).Replace("style:name=\"Square\"", "style:name=\"" + name + "\"", StringComparison.Ordinal);

    private static MemoryStream Source(string body, string styles, string namedStyles, string? flag)
    {
        var source = Package(body, styles, namedStyles);
        AddSettings(source, Group("configuration-settings", Item("DoNotCaptureDrawObjsOnPage", "boolean", "true")
            + Item("UseFormerObjectPositioning", "boolean", "false") + (flag is null ? "" : Item(Setting, "boolean", flag))));
        return source;
    }
}

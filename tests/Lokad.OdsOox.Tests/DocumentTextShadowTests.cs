using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SmallCapsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentTextShadowTests
{
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private const string Body = "<text:p><text:span text:style-name='Effect'>Original text</text:span></text:p>";

    [Theory]
    [InlineData("#D72931 3pt 4pt 2pt", "D72931", "63500", "3187806", "25400")]
    [InlineData("-4pt -3pt #D72931", "D72931", "63500", "13012194", "0")]
    [InlineData(" #F22 0 -1pc  ", "FF2222", "152400", "16200000", "0")]
    [InlineData("0.1in 0 1.5pt rgb(50%, 0%, 100%)", "8000FF", "91440", "0", "19050")]
    [InlineData("navy -0.0pt -0px 0.0ex", "000080", "0", "0", "0")]
    [InlineData("59652.3235mm 0", "293B74", "2147483646", "0", "0")]
    public async Task NativeShadowPreservesAuthoredPaintAndGeometry(string value, string color, string distance, string direction, string blur)
    {
        using var source = Source(value, "fo:color='#293B74'");
        var bytes = await ConvertBytes(source);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "r"));
        Assert.Equal("Original text", Text(run));
        var shadow = Assert.Single(run.Descendants(W14 + "shadow"));
        Assert.Equal(color, Color(shadow));
        Assert.Equal(distance, (string?)shadow.Attribute(W14 + "dist"));
        Assert.Equal(direction, (string?)shadow.Attribute(W14 + "dir"));
        Assert.Equal(blur, (string?)shadow.Attribute(W14 + "blurRad"));
        Assert.Equal("100000", (string?)shadow.Attribute(W14 + "sx"));
        Assert.Equal("100000", (string?)shadow.Attribute(W14 + "sy"));
        Assert.Null(zip.GetEntry("word/settings.xml"));
    }

    [Fact]
    public async Task ResolvedRunColorResetsAndOverridesRemainIndependent()
    {
        var named = "<office:styles><style:default-style style:family='paragraph'><style:text-properties fo:text-shadow='3pt 4pt' fo:color='#273B74'/></style:default-style>"
            + Style("Clear", "text", null, "fo:text-shadow='none'")
            + Style("Tint", "text", null, "fo:color='#109951'")
            + Style("Own", "text", "Clear", "fo:text-shadow='red 0 4pt'") + "</office:styles>";
        const string body = "<text:p>Default<text:span text:style-name='Tint'>Tinted<text:span text:style-name='Clear'>Clear</text:span>Again</text:span>"
            + "<text:span text:style-name='Own'>Own</text:span></text:p>";
        using var source = Package(body, "", named);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var document = Read(zip, "word/document.xml");
        var effects = document.Descendants(W + "r").ToDictionary(Text, r => Color(r.Descendants(W14 + "shadow").SingleOrDefault()));
        Assert.Equal("273B74", effects["Default"]);
        Assert.Equal("109951", effects["Tinted"]);
        Assert.Null(effects["Clear"]);
        Assert.Equal("109951", effects["Again"]);
        Assert.Equal("FF0000", effects["Own"]);
        Assert.Empty(Read(zip, "word/styles.xml").Descendants(W14 + "shadow"));
        Assert.Empty(document.Descendants(W + "pPr").Descendants(W14 + "shadow"));
    }

    [Fact]
    public async Task UnusedAndClearedShadowStacksRequireNoLossPermission()
    {
        var styles = "<office:styles>"
            + Style("Stack", "paragraph", null, "fo:text-shadow='red 3pt 4pt, lime 1pt 2pt'")
            + Style("Clear", "paragraph", "Stack", "fo:text-shadow='none'") + "</office:styles>";
        using var source = Package("<text:p text:style-name='Clear'>Original text</text:p>", "", styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var run = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "r"));
        Assert.Equal("Original text", Text(run));
        Assert.Empty(run.Descendants(W14 + "shadow"));
    }

    [Theory]
    [InlineData("style:text-outline='true'", "0")]
    [InlineData("style:text-outline='true' xmlns:loext='urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0' loext:opacity='50%'", "50000")]
    public async Task ShadowComposesWithAStrokeAndRetainsItsAlpha(string attributes, string alpha)
    {
        using var source = Source("red 5pt 0", attributes + " fo:color='#293B74'");
        var bytes = await ConvertBytes(source);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var properties = Read(zip, "word/document.xml").Descendants(W + "r").Single().Element(W + "rPr");
        Assert.NotNull(properties);
        Assert.Null(properties.Element(W + "outline"));
        Assert.Equal("FF0000", Color(properties.Element(W14 + "shadow")));
        var stroke = Assert.Single(properties.Elements(W14 + "textOutline"));
        Assert.Equal("293B74", (string?)stroke.Descendants(W14 + "srgbClr").Single().Attribute(W14 + "val"));
        Assert.Equal(alpha, (string?)stroke.Descendants(W14 + "alpha").Single().Attribute(W14 + "val"));
        Assert.NotNull(properties.Element(W14 + "textFill")?.Element(W14 + "noFill"));
    }

    [Theory]
    [InlineData("red 3pt 4pt, lime -4pt 3pt", "", "first authored shadow", "FF0000")]
    [InlineData("red 1em 3pt", "", "Font-relative", null)]
    [InlineData("system-color(activeborder) 5pt 0", "", "no fixed Word mapping", null)]
    [InlineData("rgb-icc(255, 0, 0, example, 0.1, 0.2) 3pt 4pt", "", "authored sRGB fallback", "FF0000")]
    [InlineData("3pt 4pt", "style:use-window-font-color='true'", "cannot follow automatic foreground", "000000")]
    [InlineData("red 3pt 4pt", "style:font-relief='engraved'", "relief is retained", null)]
    public async Task LossyMappingUsesTheAvailableNativeEffect(string value, string attributes, string message, string? fallback)
    {
        using var source = Source(value, attributes);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message);
        source.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "r"));
        Assert.Equal("Original text", Text(run));
        Assert.Equal(fallback, Color(run.Descendants(W14 + "shadow").SingleOrDefault()));
        if (attributes.Contains("engraved", StringComparison.Ordinal)) { Assert.Single(run.Descendants(W + "imprint")); }
    }

    [Theory]
    [InlineData("")]
    [InlineData("none, red 1pt 2pt")]
    [InlineData("red 1pt 2pt,")]
    [InlineData("1pt red 2pt")]
    [InlineData("1pt 2pt -3pt")]
    [InlineData("1pt 2pt -3em")]
    [InlineData("1pt 2pt, red 2bad 5pt")]
    [InlineData("rgb(1, 2) 1pt 2pt")]
    [InlineData("system-color() 1pt 2pt")]
    public async Task MalformedShadowsFailEvenWhenUnused(string value)
    {
        using var source = Package("<text:p>keep</text:p>", Style("Unused", "text", null, "fo:text-shadow='" + value + "'"), "");
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, new()));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
    }

    [Theory]
    [InlineData("red 50000mm 50000mm")]
    [InlineData("red 0 0 59652.3236mm")]
    public async Task ActiveGeometryOutsideTheWordRangeFailsWithoutClamping(string value)
    {
        using var source = Source(value, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(ConversionFailure.UnsupportedInput, failure.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, Assert.Single(sink.Diagnostics).Code);
    }

    private static MemoryStream Source(string value, string other)
        => Package(Body, Style("Effect", "text", null, $"fo:text-shadow='{value}' {other}"), "");

    private static string? Color(XElement? shadow) => (string?)shadow?.Element(W14 + "srgbClr")?.Attribute(W14 + "val");
}

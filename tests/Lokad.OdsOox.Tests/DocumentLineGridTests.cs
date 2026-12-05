using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentLineGridTests
{
    private const string Policy = "MsWordCompGridMetrics";
    private const string Grid = """style:layout-grid-mode="line" style:layout-grid-base-height="24pt" style:layout-grid-ruby-height="0pt" """;
    private const string Plain = "<text:p>Preserve every line.</text:p>";
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("true")]
    [InlineData(" &#x9;1 ")]
    public async Task WordCompatibleMetricsWithoutAGridUseTheSameBytes(string value)
    {
        var group = DocumentSettingsTests.Item("ChartAutoUpdate", "boolean", "false");
        using var baseline = Package("", "", Plain);
        using var input = Package("", "", Plain);
        AddSettings(baseline, group);
        AddSettings(input, group + DocumentSettingsTests.Item(Policy, "boolean", value));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await DocumentSettingsTests.Convert(baseline, UnsupportedContentHandling.Strict, sink),
            await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Fact]
    public async Task WriterMetricsCanRequireLossPermissionWithoutAGrid()
    {
        using var input = Package("", "", Plain);
        AddSettings(input, DocumentSettingsTests.Item(Policy, "boolean", "false"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("CJK line metrics", error.Diagnostic.Message, StringComparison.Ordinal);
        sink.Diagnostics.Clear();
        input.Position = 0;
        using var package = new ZipArchive(new MemoryStream(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Empty(TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "docGrid"));
    }

    [Theory]
    [InlineData("short", "0", false)]
    [InlineData("boolean", "no", false)]
    [InlineData("boolean", "true", true)]
    public async Task GridCompatibilityFlagRequiresOneBoolean(string type, string value, bool duplicate)
    {
        using var input = Package("", "", Plain);
        var item = DocumentSettingsTests.Item(Policy, type, value);
        AddSettings(input, duplicate ? item + item : item);
        await AssertInvalid(input, "settings.xml");
    }

    [Fact]
    public async Task NativePitchAndSnapResetsFollowTheirStyles()
    {
        const string paragraphs = """
            <style:style style:name="Free" style:family="paragraph">
              <style:paragraph-properties style:snap-to-layout-grid="false"/>
            </style:style>
            <style:style style:name="FreeChild" style:family="paragraph" style:parent-style-name="Free"/>
            <style:style style:name="Snapped" style:family="paragraph" style:parent-style-name="Free">
              <style:paragraph-properties style:snap-to-layout-grid="1"/>
            </style:style>
            """;
        const string content = """
            <text:p text:style-name="FreeChild">Free</text:p>
            <text:p text:style-name="Snapped">Snapped</text:p>
            <text:p>Default</text:p>
            """;
        using var input = Package(Grid + """style:layout-grid-lines="18" style:layout-grid-color="#c0c0c0" """, paragraphs, content);
        AddSettings(input, DocumentSettingsTests.Item(Policy, "boolean", "true"));
        using var package = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var document = TextDocumentConversionTests.Read(package, "word/document.xml");
        AssertGrid(Assert.Single(document.Descendants(W + "docGrid")), "480");
        var body = document.Descendants(W + "p").ToArray();
        Assert.Equal(new[] { "Free", "Snapped", "Default" }, body.Select(TextDocumentConversionTests.Text));
        Assert.All(body, p => Assert.Null(p.Element(W + "pPr")?.Element(W + "snapToGrid")));
        var styles = TextDocumentConversionTests.Read(package, "word/styles.xml");
        var owner = NamedStyle("Free");
        var child = NamedStyle("FreeChild");
        var overrideStyle = NamedStyle("Snapped");
        Assert.Equal("0", (string?)owner.Element(W + "pPr")?.Element(W + "snapToGrid")?.Attribute(W + "val"));
        Assert.Null(child.Element(W + "pPr")?.Element(W + "snapToGrid"));
        Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal("1", (string?)overrideStyle.Element(W + "pPr")?.Element(W + "snapToGrid")?.Attribute(W + "val"));
        Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)overrideStyle.Element(W + "basedOn")?.Attribute(W + "val"));

        XElement NamedStyle(string name) => Assert.Single(styles.Descendants(W + "style"),
            style => (string?)style.Element(W + "name")?.Attribute(W + "val") == name);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task NamedGridSnapKeepsIndependentChildMargins(bool useGrid, bool exactLineHeight)
    {
        const string margins = """fo:margin-top="8pt" fo:margin-bottom="5pt" style:contextual-spacing="false" """;
        var lineHeight = exactLineHeight ? """fo:line-height="16pt" """ : "";
        var named = $"""
            <style:style style:name="GridOwner" style:family="paragraph">
              <style:paragraph-properties style:snap-to-layout-grid="false"/>
            </style:style>
            <style:style style:name="Spaced" style:family="paragraph" style:parent-style-name="GridOwner">
              <style:paragraph-properties {margins}{lineHeight}/>
            </style:style>
            <style:style style:name="ExplicitOn" style:family="paragraph" style:parent-style-name="GridOwner">
              <style:paragraph-properties style:snap-to-layout-grid="true"/>
            </style:style>
            """;
        const string body = """
            <text:p text:style-name="GridOwner">owner</text:p>
            <text:p text:style-name="Spaced">spaced<text:line-break/>next</text:p>
            <text:p text:style-name="ExplicitOn">explicit</text:p>
            """;
        using var input = Package(useGrid ? Grid : "", named, body);
        AddSettings(input, DocumentSettingsTests.Item(Policy, "boolean", "true"));
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
        var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var child = Style("Spaced");
        var owner = Style("GridOwner");
        var explicitOn = Style("ExplicitOn");
        var paragraph = doc.Descendants(W + "p").Single(p => p.Descendants(W + "t").Any(t => t.Value == "spaced"));
        var inherits = useGrid && !exactLineHeight;
        Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal((string?)child.Attribute(W + "styleId"), Value(paragraph, "pStyle"));
        Assert.Equal("0", Value(owner, "snapToGrid"));
        Assert.Equal("1", Value(explicitOn, "snapToGrid"));
        Assert.Equal(inherits ? null : "0", Value(child, "snapToGrid"));
        Assert.Equal(inherits ? null : "0", Value(paragraph, "snapToGrid"));
        Assert.Equal("0", Value(child, "contextualSpacing"));
        Assert.Equal(inherits ? null : "0", Value(paragraph, "contextualSpacing"));
        Assert.Equal("160", (string?)child.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "before"));
        Assert.Equal("100", (string?)child.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "after"));
        Assert.Single(paragraph.Descendants(W + "br"));

        XElement Style(string name) => Assert.Single(styles.Descendants(W + "style"),
            style => (string?)style.Element(W + "name")?.Attribute(W + "val") == name);
        static string? Value(XElement node, string key) => (string?)node.Element(W + "pPr")?.Element(W + key)?.Attribute(W + "val");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NamedGridSnapFollowsOnePlainIntermediate(bool margins, bool additionalBridge)
    {
        const string owner = """
            <style:style style:name="GridOwner" style:family="paragraph">
              <style:paragraph-properties style:snap-to-layout-grid="false"/>
            </style:style>
            <style:style style:name="Bridge" style:family="paragraph" style:parent-style-name="GridOwner"/>
            """;
        const string deeper = """
            <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="Bridge"/>
            """;
        const string local = """
            <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="5pt" style:contextual-spacing="false"/>
            """;
        var parent = additionalBridge ? "Deep" : "Bridge";
        var named = owner + (additionalBridge ? deeper : "") + $"""
            <style:style style:name="Final" style:family="paragraph" style:parent-style-name="{parent}">{(margins ? local : "")}</style:style>
            """;
        using var input = Package(Grid, named, """<text:p text:style-name="Final">final</text:p>""");
        AddSettings(input, DocumentSettingsTests.Item(Policy, "boolean", "true"));
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
        var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var child = Style("Final");
        var paragraph = Assert.Single(doc.Descendants(W + "p"));
        Assert.Equal("0", Value(Style("GridOwner"), "snapToGrid"));
        Assert.Equal(additionalBridge ? "0" : null, Value(Style("Bridge"), "snapToGrid"));
        Assert.Equal(additionalBridge ? "0" : null, Value(child, "snapToGrid"));
        Assert.Equal(additionalBridge ? "0" : null, Value(paragraph, "snapToGrid"));
        Assert.Equal(margins ? "0" : null, Value(child, "contextualSpacing"));
        Assert.Equal(margins && additionalBridge ? "0" : null, Value(paragraph, "contextualSpacing"));

        XElement Style(string name) => Assert.Single(styles.Descendants(W + "style"),
            style => (string?)style.Element(W + "name")?.Attribute(W + "val") == name);
        static string? Value(XElement node, string key) => (string?)node.Element(W + "pPr")?.Element(W + key)?.Attribute(W + "val");
    }

    [Theory]
    [InlineData(null, Grid, "centered", "480")]
    [InlineData("true", """style:layout-grid-mode="line" style:layout-grid-base-height="18pt" style:layout-grid-ruby-height="6pt" """, "ruby reservation", "480")]
    [InlineData("true", Grid + """style:layout-grid-display="1" """, "grid rules", "480")]
    [InlineData("true", Grid + """style:layout-grid-print="true" """, "grid rules", "480")]
    [InlineData("true", """style:layout-grid-mode="line" """, "explicit base and ruby heights", null)]
    public async Task UnsupportedGridEffectsDiagnoseTheRetainedLayout(string? flag, string properties, string message, string? pitch)
    {
        using var input = Package(properties, "", Plain);
        if (flag is not null) { AddSettings(input, DocumentSettingsTests.Item(Policy, "boolean", flag)); }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains(message, error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
        sink.Diagnostics.Clear();
        input.Position = 0;
        using var package = new ZipArchive(new MemoryStream(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        var document = TextDocumentConversionTests.Read(package, "word/document.xml");
        Assert.Equal("Preserve every line.", TextDocumentConversionTests.Text(Assert.Single(document.Descendants(W + "p"))));
        if (pitch is null) { Assert.Empty(document.Descendants(W + "docGrid")); }
        else { AssertGrid(Assert.Single(document.Descendants(W + "docGrid")), pitch); }
    }

    [Theory]
    [InlineData("""style:layout-grid-mode="sideways" """)]
    [InlineData(Grid + """style:layout-grid-print="maybe" """)]
    [InlineData(Grid + """style:layout-grid-lines="0" """)]
    [InlineData(Grid + """style:layout-grid-color="not-a-color" """)]
    [InlineData("""style:layout-grid-mode="line" style:layout-grid-base-height="-1pt" style:layout-grid-ruby-height="0pt" """)]
    public async Task MalformedActiveGridPropertiesFailInBothPolicies(string properties)
    {
        using var input = Package(properties, "", Plain);
        AddSettings(input, DocumentSettingsTests.Item(Policy, "boolean", "true"));
        await AssertInvalid(input, "styles.xml");
    }

    [Fact]
    public async Task DisabledGridOptionsUseTheSameBytesAsAnExplicitReset()
    {
        const string none = """style:layout-grid-mode="none" """;
        const string cached = """
            style:layout-grid-base-height="9999999999999999999999999999999pt" style:layout-grid-ruby-height="4pt"
            style:layout-grid-base-width="22px" style:layout-grid-lines="7" style:layout-grid-color="#a533b8"
            style:layout-grid-snap-to="true" style:layout-grid-ruby-below="true"
            style:layout-grid-display="1" style:layout-grid-print="true"
            """;
        using var baseline = Package(none, "", Plain);
        using var input = Package(cached + " " + none, "", Plain);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(
            await DocumentSettingsTests.Convert(baseline, UnsupportedContentHandling.Strict, sink),
            await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("""style:layout-grid-base-width=".px" """)]
    [InlineData("""style:layout-grid-color="#f" """)]
    [InlineData("""style:layout-grid-lines="0" """)]
    [InlineData("""style:layout-grid-print="maybe" """)]
    public async Task MalformedDisabledGridPropertiesFailInBothPolicies(string properties)
    {
        using var input = Package(properties + """style:layout-grid-mode="none" """, "", Plain);
        await AssertInvalid(input, "styles.xml");
    }

    [Fact]
    public async Task DisablingTheGridDoesNotAdmitUnknownGridAttributes()
    {
        using var input = Package("""style:layout-grid-mode="none" style:layout-grid-unknown="true" """, "", Plain);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("layout-grid-unknown", error.Diagnostic.Message);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData("fo:line-height", "14pt", "exact", "280", true)]
    [InlineData("fo:line-height", "150%", "auto", "360", true)]
    [InlineData("fo:line-height", "100%", "auto", "240", false)]
    [InlineData("style:line-height-at-least", "14pt", "atLeast", "280", false)]
    [InlineData("style:line-height-at-least", "24pt", "atLeast", "480", false)]
    [InlineData("style:line-height-at-least", "30pt", "atLeast", "600", true)]
    public async Task GridChecksTheResolvedParagraphSpacing(string property, string value, string rule, string height, bool requiresLoss)
    {
        var paragraphs = $"""
            <style:style style:name="Spacing" style:family="paragraph">
              <style:paragraph-properties {property}="{value}"/>
            </style:style>
            <style:style style:name="SpacingChild" style:family="paragraph" style:parent-style-name="Spacing"/>
            <style:style style:name="Unsnapped" style:family="paragraph" style:parent-style-name="Spacing">
              <style:paragraph-properties style:snap-to-layout-grid="false"/>
            </style:style>
            """;
        using var input = Package(Grid, paragraphs, """
            <text:p text:style-name="Unsnapped">Free</text:p>
            <text:p text:style-name="SpacingChild">Snapped</text:p>
            """);
        AddSettings(input, DocumentSettingsTests.Item(Policy, "boolean", "true"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (requiresLoss)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
            Assert.Equal("content.xml", error.Diagnostic.Part);
            Assert.Contains("snapped line grid", error.Diagnostic.Message, StringComparison.Ordinal);
            sink.Diagnostics.Clear();
            input.Position = 0;
        }
        using var package = new ZipArchive(new MemoryStream(await DocumentSettingsTests.Convert(input,
            requiresLoss ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict, sink)));
        Assert.Equal(requiresLoss ? 1 : 0, sink.Diagnostics.Count);
        var document = TextDocumentConversionTests.Read(package, "word/document.xml");
        AssertGrid(Assert.Single(document.Descendants(W + "docGrid")), "480");
        Assert.Equal(new[] { "Free", "Snapped" }, document.Descendants(W + "p").Select(TextDocumentConversionTests.Text));
        var spacing = document.Descendants(W + "p").Select(p => p.Element(W + "pPr")!.Element(W + "spacing")!).ToArray();
        Assert.All(spacing, s =>
        {
            Assert.Equal(rule, (string?)s.Attribute(W + "lineRule"));
            Assert.Equal(height, (string?)s.Attribute(W + "line"));
        });
    }

    [Fact]
    public async Task AGridlessMasterClearsTheDefaultGrid()
    {
        using var input = TextDocumentConversionTests.Package("""
            <text:p>Grid</text:p><text:p text:style-name="Free">Free</text:p>
            """, "", $"""
            <office:styles><style:default-page-layout>
              <style:page-layout-properties {Grid}/>
            </style:default-page-layout>
            <style:style style:name="Free" style:family="paragraph" style:master-page-name="FreePage"/>
            </office:styles>
            <office:automatic-styles><style:page-layout style:name="NoGrid">
              <style:page-layout-properties style:layout-grid-mode="none" style:layout-grid-base-height="0.278in"/>
            </style:page-layout></office:automatic-styles>
            <office:master-styles><style:master-page style:name="FreePage" style:page-layout-name="NoGrid"/></office:master-styles>
            """);
        AddSettings(input, DocumentSettingsTests.Item(Policy, "boolean", "true"));
        using var package = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var sections = TextDocumentConversionTests.Read(package, "word/document.xml").Descendants(W + "sectPr").ToArray();
        Assert.Equal(2, sections.Length);
        AssertGrid(sections[0].Element(W + "docGrid")!, "480");
        Assert.Null(sections[1].Element(W + "docGrid"));
    }

    private static MemoryStream Package(string grid, string paragraphs, string content)
        => TextDocumentConversionTests.Package(content, "", $"""
            <office:styles>{paragraphs}</office:styles>
            <office:automatic-styles><style:page-layout style:name="Page">
              <style:page-layout-properties fo:page-width="360pt" fo:page-height="612pt" fo:margin="48pt" {grid}/>
            </style:page-layout></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Standard" style:page-layout-name="Page"/></office:master-styles>
            """);

    private static void AddSettings(MemoryStream input, string items)
        => DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", items));

    private static async Task AssertInvalid(MemoryStream input, string part)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, policy, new()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(part, error.Diagnostic.Part);
        }
    }

    private static void AssertGrid(XElement element, string pitch)
    {
        Assert.Equal("lines", (string?)element.Attribute(W + "type"));
        Assert.Equal(pitch, (string?)element.Attribute(W + "linePitch"));
    }
}

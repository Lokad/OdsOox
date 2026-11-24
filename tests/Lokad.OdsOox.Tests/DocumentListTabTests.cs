using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentListTabTests
{
    private const string IndentFlag = "TabAtLeftIndentForParagraphsInList";

    [Fact]
    public async Task AGeneratedLabelTabActivatesTheWriterTabPolicy()
    {
        var body = Item("Late");
        var styles = List("Late", "1", "listtab", "144pt", "");
        using var baseline = MakeSource(body, styles, null);
        using var input = MakeSource(body, styles, null);
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            DocumentSettingsTests.Item("TabOverflow", "boolean", "true")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.StartsWith("TabOverflow ", error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        sink.Diagnostics.Clear();
        Assert.Equal(await ConvertBytes(baseline), await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData(" &#x9;1 ", true)]
    public async Task EmptyLabelPolicyDoesNotChangeBodyTabsOrVisibleLabels(string? flag, bool show)
    {
        var body = Item("Late") + Item("EmptyTab", "before<text:tab/>after") + Item("EmptySpace") + Item("Literal");
        var styles = List("Late", "1", "listtab", "144pt", "") + List("EmptyTab", "", "listtab", "144pt", "")
            + List("EmptySpace", "", "space", "", "") + List("Literal", "", "space", "", """
                xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" loext:num-list-format="[%1%]"
                """);
        using var input = MakeSource(body, styles, flag);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var document = Read(zip, "word/document.xml");
        var numbering = Read(zip, "word/numbering.xml");
        var paragraphs = document.Descendants(W + "p").ToArray();
        Assert.Equal(new string?[] { "1", null, null, "[]" }, DocumentNumbering.Labels(document, numbering));
        Assert.Equal(new[] { "tab", show ? "tab" : "nothing", show ? "space" : "nothing", "space" },
            paragraphs.Select(p => Value(ActiveLevel(p, numbering), "suff")));
        Assert.Equal(show ? ["2880"] : Array.Empty<string>(), TabPositions(paragraphs[1]));
        Assert.Equal(show ? ["2880"] : Array.Empty<string>(), TabPositions(ActiveLevel(paragraphs[1], numbering)));
        Assert.Single(paragraphs[1].Elements(W + "r").Elements(W + "tab"));
    }

    [Fact]
    public async Task AnAuthoredListTabDoesNotRemoveOtherListIndentStops()
    {
        var body = Item("Late") + Item("AtIndent") + Item("Early") + Item("Default");
        var styles = List("Late", "1", "listtab", "144pt", "") + List("AtIndent", "1", "listtab", "85pt", "")
            + List("Early", "1", "listtab", "57pt", "") + List("Default", "1", "listtab", "", "");
        using var input = MakeSource(body, styles, null);
        var bytes = await ConvertBytes(input);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var settings = Read(zip, "word/settings.xml");
        Assert.Equal("1", Value(Assert.Single(settings.Descendants(W + "compat")), "doNotUseIndentAsNumberingTabStop"));
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(["2880"], TabPositions(paragraphs[0]));
        Assert.Equal(["1700"], TabPositions(paragraphs[1]));
        Assert.Equal(["1140", "1700"], TabPositions(paragraphs[2]));
        Assert.Equal(["1700"], TabPositions(paragraphs[3]));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData(" &#x9;1 ", true)]
    public async Task WriterIndentPolicyKeepsTheAuthoredStopAndTheBodyTab(string? value, bool atIndent)
    {
        var body = Item("Late", "before<text:tab/>after") + Item("Hidden", "before<text:tab/>after");
        var styles = List("Late", "1", "listtab", "144pt", "") + List("Hidden", "", "listtab", "144pt", "");
        using var input = Package(body, styles, "");
        if (value is not null)
        {
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
                DocumentSettingsTests.Item(IndentFlag, "boolean", value)));
        }
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var numbering = Read(zip, "word/numbering.xml");
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(atIndent ? ["1700", "2880"] : ["2880"], TabPositions(paragraphs[0]));
        Assert.Equal(["2880"], TabPositions(ActiveLevel(paragraphs[0], numbering)));
        Assert.Empty(TabPositions(paragraphs[1]));
        Assert.All(paragraphs, paragraph => Assert.Single(paragraph.Elements(W + "r").Elements(W + "tab")));
    }

    [Theory]
    [InlineData("false", "clear")]
    [InlineData("true", "num")]
    public async Task AnEarlyOrdinaryStopCanMakeTheDisabledIndentUnrepresentable(string value, string indentKind)
    {
        const string body = """
            <text:list text:style-name="N"><text:list-item><text:p text:style-name="P">first</text:p></text:list-item>
              <text:list-item><text:p text:style-name="P">before<text:tab/>after</text:p></text:list-item></text:list>
            """;
        var styles = List("N", "1", "listtab", "144pt", "") + """
            <style:style style:name="P" style:family="paragraph"><style:paragraph-properties><style:tab-stops>
              <style:tab-stop style:position="70pt" style:type="left"/>
            </style:tab-stops></style:paragraph-properties></style:style>
            """;
        using var input = Package(body, styles, "");
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            DocumentSettingsTests.Item(IndentFlag, "boolean", value) + DocumentSettingsTests.Item("TabsRelativeToIndent", "boolean", "false")));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (value == "false")
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Equal("content.xml", failure.Diagnostic.Part);
            Assert.Contains("for a body tab between", failure.Diagnostic.Message, StringComparison.Ordinal);
            input.Position = 0;
            sink.Diagnostics.Clear();
        }
        var bytes = await DocumentSettingsTests.Convert(input, value == "false" ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict, sink);
        Assert.Equal(value == "false" ? 1 : 0, sink.Diagnostics.Count);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Empty(paragraphs[0].Elements(W + "r").Elements(W + "tab"));
        Assert.Single(paragraphs[1].Elements(W + "r").Elements(W + "tab"));
        var tabs = paragraphs[1].Elements(W + "pPr").Elements(W + "tabs").Elements(W + "tab");
        Assert.Equal(new[] { "left", indentKind, "num" }, tabs.Select(tab => (string?)tab.Attribute(W + "val")));
        Assert.Equal(["1400", "1700", "2880"], TabPositions(paragraphs[1]));
    }

    [Theory]
    [InlineData("20pt", "clear")]
    [InlineData("110pt", "num")]
    [InlineData("160pt", "clear")]
    public async Task AnOrdinaryStopBetweenIndentAndListTabKeepsTheIndentFallback(string position, string indentKind)
    {
        const string body = """<text:list text:style-name="N"><text:list-item><text:p text:style-name="P">Item</text:p></text:list-item></text:list>""";
        var styles = List("N", "1", "listtab", "144pt", "") + $"""
            <style:style style:name="P" style:family="paragraph"><style:paragraph-properties><style:tab-stops>
              <style:tab-stop style:position="{position}" style:type="left"/>
            </style:tab-stops></style:paragraph-properties></style:style>
            """;
        using var input = Package(body, styles, "");
        DocumentSettingsTests.AddSettings(input, """
            <c:config-item-set c:name="app:configuration-settings"><c:config-item c:name="TabsRelativeToIndent" c:type="boolean">false</c:config-item></c:config-item-set>
            """);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var paragraph = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        var tabs = paragraph.Elements(W + "pPr").Elements(W + "tabs").Elements(W + "tab").ToArray();
        Assert.Equal(indentKind, (string?)Assert.Single(tabs, tab => (string?)tab.Attribute(W + "pos") == "1700").Attribute(W + "val"));
        Assert.Contains(tabs, tab => (string?)tab.Attribute(W + "pos") == "2880" && (string?)tab.Attribute(W + "val") == "num");
        Assert.Single(tabs, tab => (string?)tab.Attribute(W + "val") == "left");
    }

    [Theory]
    [InlineData("85pt", false)]
    [InlineData("144pt", true)]
    public async Task Mode15RequiresLossPermissionOnlyWhenALaterTabNeedsTheFlag(string tab, bool conflict)
    {
        const string defaults = """
            <office:styles><style:default-style style:family="paragraph"><style:paragraph-properties fo:hyphenation-keep="page"/>
              <style:text-properties fo:hyphenate="true"/></style:default-style></office:styles>
            """;
        using var input = Package(Item("N"), List("N", "1", "listtab", tab, ""), defaults);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var policy = UnsupportedContentHandling.Strict;
        if (conflict)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, policy, sink));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal("content.xml", error.Diagnostic.Part);
            input.Position = 0;
            sink.Diagnostics.Clear();
            policy = UnsupportedContentHandling.AllowLossy;
        }
        var bytes = await DocumentSettingsTests.Convert(input, policy, sink);
        if (conflict) { Assert.Contains("mode 15", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
        else { Assert.Empty(sink.Diagnostics); }
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var settings = Read(zip, "word/settings.xml");
        var mode = Assert.Single(settings.Descendants(W + "compatSetting"), setting => (string?)setting.Attribute(W + "name") == "compatibilityMode");
        Assert.Equal("15", (string?)mode.Attribute(W + "val"));
        Assert.Empty(settings.Descendants(W + "doNotUseIndentAsNumberingTabStop"));
        Assert.Equal(new[] { "1" }, DocumentNumbering.Labels(Read(zip, "word/document.xml"), Read(zip, "word/numbering.xml")));
    }

    [Fact]
    public async Task AnIndentStopKeepsTheLaterAuthoredTabInMode15()
    {
        const string defaults = """
            <office:styles><style:default-style style:family="paragraph"><style:paragraph-properties fo:hyphenation-keep="page"/>
              <style:text-properties fo:hyphenate="true"/></style:default-style></office:styles>
            """;
        using var input = Package(Item("N"), List("N", "1", "listtab", "144pt", ""), defaults);
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            DocumentSettingsTests.Item(IndentFlag, "boolean", "true")));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var settings = Read(zip, "word/settings.xml");
        var mode = Assert.Single(settings.Descendants(W + "compatSetting"), setting => (string?)setting.Attribute(W + "name") == "compatibilityMode");
        Assert.Equal("15", (string?)mode.Attribute(W + "val"));
        Assert.Empty(settings.Descendants(W + "doNotUseIndentAsNumberingTabStop"));
        var paragraph = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        Assert.Equal(["1700", "2880"], TabPositions(paragraph));
    }

    [Fact]
    public async Task ADisabledEmptyListSuffixNeedsNoSettingsPart()
    {
        var body = Item("Empty");
        var styles = List("Empty", "", "listtab", "144pt", "");
        using var absent = MakeSource(body, styles, null);
        using var disabled = MakeSource(body, styles, "0");
        var bytes = await ConvertBytes(absent);
        Assert.Equal(bytes, await ConvertBytes(disabled));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Null(zip.GetEntry("word/settings.xml"));
    }

    [Theory]
    [InlineData("false", "nothing")]
    [InlineData("true", "tab")]
    public async Task UnnumberedOutlineLevelKeepsItsIndentAndSelectedSuffix(string flag, string suffix)
    {
        const string outline = """
            <office:styles><text:outline-style style:name="Outline"><text:outline-level-style text:level="1" style:num-format="">
              <style:list-level-properties text:list-level-position-and-space-mode="label-alignment">
                <style:list-level-label-alignment fo:margin-left="85pt" fo:text-indent="-39pt" text:label-followed-by="listtab" text:list-tab-stop-position="144pt"/>
              </style:list-level-properties>
            </text:outline-level-style></text:outline-style></office:styles>
            """;
        using var input = Package("""<text:h text:outline-level="1">Heading</text:h>""", "", outline);
        AddPolicy(input, flag);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var paragraph = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        var level = ActiveLevel(paragraph, Read(zip, "word/numbering.xml"));
        Assert.Equal("none", Value(level, "numFmt"));
        Assert.Equal(suffix, Value(level, "suff"));
        var indent = level.Element(W + "pPr")?.Element(W + "ind");
        Assert.Equal("1700", (string?)indent?.Attribute(W + "left"));
        Assert.Equal("780", (string?)indent?.Attribute(W + "hanging"));
        Assert.Equal("0", Value(paragraph.Element(W + "pPr"), "outlineLvl"));
    }

    private static string List(string name, string format, string suffix, string tab, string attributes)
    {
        var stop = tab.Length == 0 ? "" : $"text:list-tab-stop-position=\"{tab}\"";
        return $"""
            <text:list-style style:name="{name}"><text:list-level-style-number text:level="1" style:num-format="{format}" {attributes}>
              <style:list-level-properties text:list-level-position-and-space-mode="label-alignment">
                <style:list-level-label-alignment fo:margin-left="85pt" fo:text-indent="-39pt" text:label-followed-by="{suffix}" {stop}/>
              </style:list-level-properties>
            </text:list-level-style-number></text:list-style>
            """;
    }

    private static string Item(string name) => Item(name, name);
    private static string Item(string name, string content)
        => $"""<text:list text:style-name="{name}"><text:list-item><text:p>{content}</text:p></text:list-item></text:list>""";

    private static MemoryStream MakeSource(string body, string styles, string? flag)
    {
        var input = Package(body, styles, "");
        if (flag is not null) { AddPolicy(input, flag); }
        return input;
    }

    private static void AddPolicy(MemoryStream input, string flag) => DocumentSettingsTests.AddSettings(input, $"""
        <c:config-item-set c:name="app:configuration-settings"><c:config-item c:name="NoNumberingShowFollowBy" c:type="boolean">{flag}</c:config-item></c:config-item-set>
        """);

    private static XElement ActiveLevel(XElement paragraph, XDocument numbering)
    {
        var properties = paragraph.Element(W + "pPr")?.Element(W + "numPr");
        var instance = Assert.Single(numbering.Descendants(W + "num"), el => (string?)el.Attribute(W + "numId") == Value(properties, "numId"));
        var pattern = Assert.Single(numbering.Descendants(W + "abstractNum"), el => (string?)el.Attribute(W + "abstractNumId") == Value(instance, "abstractNumId"));
        return Assert.Single(pattern.Elements(W + "lvl"), el => (string?)el.Attribute(W + "ilvl") == Value(properties, "ilvl"));
    }

    private static string? Value(XElement? parent, string key) => (string?)parent?.Element(W + key)?.Attribute(W + "val");
    private static string[] TabPositions(XElement parent) => parent.Elements(W + "pPr").Elements(W + "tabs").Elements(W + "tab")
        .Select(tab => (string?)tab.Attribute(W + "pos") ?? throw new InvalidDataException()).ToArray();
}

using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentAutomaticIndentTests
{
    private const string Policy = "AutoFirstLineIndentDisregardLineSpace";
    private const string Enabled = """style:auto-text-indent="true" """;
    private const string Reset = """style:auto-text-indent="false" fo:text-indent="7pt" """;

    [Fact]
    public async Task NativeCharacterUnitsAndLengthsFollowTheStyleChain()
    {
        var named = Styles(
            Style("Base", "", Enabled, "") + Style("Inherited", "Base", "", "")
            + Style("Japan", "Inherited", "", """style:language-asian="ja" style:country-asian="JP" """)
            + Style("Korea", "Base", "", """style:language-asian="ko" style:country-asian="KR" """)
            + Style("Reset", "Inherited", Reset, "") + Style("Manual", "", """fo:text-indent="7pt" """, ""));
        using var input = Source(Para("Inherited", "Following") + Para("Japan", "日本") + Para("Korea", "서울")
            + Para("Reset", "Reset") + Para("Manual", "Manual"), "", named, "true");
        using var result = Open(await ConvertBytes(input));
        var styles = Read(result, "word/styles.xml");
        Assert.Equal("200", StyleIndent(styles, "Base")?.Attribute(W + "firstLineChars")?.Value);
        Assert.Null(StyleIndent(styles, "Inherited"));
        Assert.Equal("100", StyleIndent(styles, "Japan")?.Attribute(W + "firstLineChars")?.Value);
        Assert.Equal("100", StyleIndent(styles, "Korea")?.Attribute(W + "firstLineChars")?.Value);
        Assert.Equal("0", StyleIndent(styles, "Reset")?.Attribute(W + "firstLineChars")?.Value);
        Assert.Equal("140", StyleIndent(styles, "Reset")?.Attribute(W + "firstLine")?.Value);
        Assert.Null(StyleIndent(styles, "Manual")?.Attribute(W + "firstLineChars"));
        Assert.All(Read(result, "word/document.xml").Descendants(W + "p"), p =>
            Assert.Null(p.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "firstLineChars")));
    }

    [Fact]
    public async Task NamedAutomaticIndentFollowsTheExplicitWesternStyleSize()
    {
        const string pointSize = """fo:font-size="12pt" """;
        var named = Styles(Style("Owner", "", Enabled, pointSize) + Style("Child", "Owner", "", "")
            + Style("Equal", "Owner", "", pointSize) + Style("Reset", "Owner", Reset, ""));
        using var source = Source(Para("Owner", "Owned") + Para("Child", "Inherited")
            + Para("Equal", "EqualSize") + Para("Reset", "FixedIndent"), "", named, "true");
        using var result = Open(await ConvertBytes(source));
        var styles = Read(result, "word/styles.xml");
        string? Size(XElement? node) => (string?)node?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val");
        XElement Named(string name) => Assert.Single(styles.Descendants(W + "style"),
            style => style.Element(W + "name")?.Attribute(W + "val")?.Value == name);
        var paragraphs = Read(result, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal("24", Size(Named("Owner")));
        Assert.Null(Size(Named("Child")));
        Assert.Equal("24", Size(Named("Equal")));
        Assert.Null(Size(Named("Reset")));
        Assert.Equal(new string?[] { null, null, "24", null }, paragraphs.Select(p => Size(p.Element(W + "r"))));
        Assert.Equal("200", StyleIndent(styles, "Owner")?.Attribute(W + "firstLineChars")?.Value);
        Assert.Equal("0", StyleIndent(styles, "Reset")?.Attribute(W + "firstLineChars")?.Value);
        Assert.Equal("140", StyleIndent(styles, "Reset")?.Attribute(W + "firstLine")?.Value);
    }

    [Fact]
    public async Task NamedAutomaticIndentSizeFollowsAPlainIntermediate()
    {
        const string pointSize = """fo:font-size="12pt" """;
        var named = Styles(Style("Owner", "", Enabled, pointSize) + Style("Bridge", "Owner", "", "")
            + Style("Grandchild", "Bridge", "", "") + Style("Explicit", "Owner", "", pointSize)
            + Style("Blocked", "Explicit", "", "") + Style("Third", "Grandchild", "", ""));
        using var source = Source(Para("Grandchild", "Inherited") + Para("Blocked", "FixedSize")
            + Para("Third", "LongerPath"), "", named, "true");
        using var result = Open(await ConvertBytes(source));
        var styles = Read(result, "word/styles.xml");
        string? Size(XElement? node) => (string?)node?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val");
        XElement Named(string name) => Assert.Single(styles.Descendants(W + "style"),
            style => style.Element(W + "name")?.Attribute(W + "val")?.Value == name);
        Assert.Equal("24", Size(Named("Owner")));
        Assert.Null(Size(Named("Bridge")));
        Assert.Null(Size(Named("Grandchild")));
        Assert.Equal("24", Size(Named("Explicit")));
        Assert.Equal("24", Size(Named("Blocked")));
        Assert.Equal("24", Size(Named("Third")));
        var paragraphs = Read(result, "word/document.xml").Descendants(W + "p");
        Assert.Equal(new string?[] { null, "24", "24" }, paragraphs.Select(p => Size(p.Element(W + "r"))));
    }

    [Fact]
    public async Task FixedFirstLineResetKeepsItsOffsetAndInheritedWesternSize()
    {
        const string pointSize = """fo:font-size="12pt" """;
        const string zero = """style:auto-text-indent="false" fo:text-indent="0pt" """;
        const string hanging = """style:auto-text-indent="false" fo:text-indent="-4pt" """;
        var named = Styles(Style("Owner", "", Enabled, pointSize) + Style("Bridge", "Owner", "", "")
            + Style("Zero", "Owner", zero, "") + Style("Hanging", "Bridge", hanging, "")
            + Style("LocalSize", "Owner", hanging, pointSize)
            + Style("AsianSize", "Owner", hanging, """style:font-size-asian="16pt" """));
        using var source = Source(Para("Zero", "Reset") + Para("Hanging", "Hanging")
            + Para("LocalSize", "FixedSize") + Para("AsianSize", "ScriptSize"), "", named, "true");
        using var result = Open(await ConvertBytes(source));
        var styles = Read(result, "word/styles.xml");
        string? Size(XElement? node) => (string?)node?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val");
        XElement Named(string name) => Assert.Single(styles.Descendants(W + "style"),
            style => style.Element(W + "name")?.Attribute(W + "val")?.Value == name);
        Assert.Null(Size(Named("Bridge")));
        Assert.Null(Size(Named("Zero")));
        Assert.Null(Size(Named("Hanging")));
        Assert.Equal("24", Size(Named("LocalSize")));
        Assert.Equal("24", Size(Named("AsianSize")));
        Assert.Equal("0", StyleIndent(styles, "Zero")?.Attribute(W + "firstLineChars")?.Value);
        Assert.Equal("0", StyleIndent(styles, "Zero")?.Attribute(W + "firstLine")?.Value);
        Assert.Equal("80", StyleIndent(styles, "Hanging")?.Attribute(W + "hanging")?.Value);
        var paragraphs = Read(result, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(new string?[] { null, null, "24", "24" }, paragraphs.Select(p => Size(p.Element(W + "r"))));
        Assert.All(paragraphs.Take(2), p => Assert.Null(p.Element(W + "pPr")?.Element(W + "ind")));
        Assert.All(paragraphs.Skip(2), p => Assert.NotNull(p.Element(W + "pPr")?.Element(W + "ind")));
    }

    [Fact]
    public async Task NamedAutomaticIndentAndSignedMarginsKeepSeparateOwners()
    {
        const string pointSize = """fo:font-size="12pt" """;
        const string leading = """fo:margin-left="14.4pt" """;
        const string trailing = """fo:margin-right="-7.2pt" """;
        var named = Styles(Style("Owner", "", Enabled + leading, pointSize) + Style("Trailing", "Owner", trailing, "")
            + Style("Child", "Trailing", "", "") + Style("Fixed", "Trailing", Reset, "")
            + Style("Pinned", "Trailing", leading, pointSize));
        using var source = Source(Para("Owner", "Owned") + Para("Trailing", "Trailing") + Para("Child", "Inherited")
            + Para("Fixed", "Fixed") + Para("Pinned", "Pinned"), "", named, "true");
        using var result = Open(await ConvertBytes(source));
        var styles = Read(result, "word/styles.xml");
        string? Size(XElement? node) => (string?)node?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val");
        var first = StyleIndent(styles, "Owner");
        Assert.Equal("288", first?.Attribute(W + "left")?.Value);
        Assert.Equal("200", first?.Attribute(W + "firstLineChars")?.Value);
        var side = StyleIndent(styles, "Trailing");
        Assert.Equal("-144", side?.Attribute(W + "right")?.Value);
        Assert.Null(side?.Attribute(W + "left"));
        Assert.Null(StyleIndent(styles, "Child"));
        var fixedIndent = StyleIndent(styles, "Fixed");
        Assert.Equal("140", fixedIndent?.Attribute(W + "firstLine")?.Value);
        Assert.Equal("0", fixedIndent?.Attribute(W + "firstLineChars")?.Value);
        Assert.Null(fixedIndent?.Attribute(W + "left"));
        Assert.Null(fixedIndent?.Attribute(W + "right"));
        var paragraphs = Read(result, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(new string?[] { null, null, null, null, "24" }, paragraphs.Select(p => Size(p.Element(W + "r"))));
        Assert.All(paragraphs.Take(4), p => Assert.Null(p.Element(W + "pPr")?.Element(W + "ind")));
        Assert.NotNull(paragraphs[^1].Element(W + "pPr")?.Element(W + "ind"));
    }

    [Fact]
    public async Task NamedAutomaticIndentKeepsAnExplicitEqualRunSize()
    {
        const string pointSize = """fo:font-size="12pt" """;
        const string span = """<style:style style:name="Equal" style:family="text"><style:text-properties fo:font-size="12pt"/></style:style>""";
        var named = Styles(Style("Owner", "", Enabled, pointSize) + span);
        using var source = Source(Para("Owner", """Plain <text:span text:style-name="Equal">Explicit</text:span>"""),
            "", named, "true");
        var sink = new DiagnosticSink();
        using var result = Open(await Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        var runs = Read(result, "word/document.xml").Descendants(W + "r").ToArray();
        Assert.Null(runs[0].Element(W + "rPr")?.Element(W + "sz"));
        Assert.Equal("24", (string?)runs[1].Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
        Assert.Contains("Independently styled text", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContextualParagraphCanResetAnAutomaticDocumentDefault()
    {
        var named = Styles("<style:default-style style:family=\"paragraph\"><style:paragraph-properties "
            + Enabled + "/></style:default-style>");
        var automatic = Style("DirectReset", "", Reset + """style:contextual-spacing="true" """, "");
        using var input = Source("<text:p>Default</text:p>" + Para("DirectReset", "Override"), automatic, named, "true");
        using var result = Open(await ConvertBytes(input));
        var style = Read(result, "word/styles.xml");
        Assert.Equal("200", style.Descendants(W + "pPrDefault").Single().Descendants(W + "ind").Single().Attribute(W + "firstLineChars")?.Value);
        var paragraphs = Read(result, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Null(paragraphs[0].Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "firstLineChars"));
        var reset = paragraphs[1].Element(W + "pPr")?.Element(W + "ind");
        Assert.Equal("0", reset?.Attribute(W + "firstLineChars")?.Value);
        Assert.Equal("140", reset?.Attribute(W + "firstLine")?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DocumentWithoutAConfigurationGroupUsesFontRelativeIndentation(bool viewSettings)
    {
        var named = Styles(Style("P", "", Enabled + """fo:line-height="150%" """, ""));
        using var input = Package(Para("P", "Editable"), "", named);
        if (viewSettings)
        {
            var coordinates = string.Concat(new[] { "Top", "Left", "Width", "Height" }.Select(axis => Item("ViewArea" + axis, "long", "0")));
            AddSettings(input, Group("view-settings", coordinates));
        }
        using var reference = Source(Para("P", "Editable"), "", named, "true");
        Assert.Equal(await ConvertBytes(reference), await ConvertBytes(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public async Task SpacingDependentIndentRequiresLossPermission(string? flag)
    {
        const string length = """fo:text-indent="9pt" fo:line-height="150%" """;
        using var source = Source(Para("P", "Editable"), "", Styles(Style("P", "", Enabled + length, "")), flag);
        using var baseline = Source(Para("P", "Editable"), "", Styles(Style("P", "", length, "")), flag);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("spacing-dependent automatic first-line indent", error.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        var sink = new DiagnosticSink();
        Assert.Equal(await ConvertBytes(baseline), await Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData("""fo:font-size="18pt" """, "Big", true)]
    [InlineData("""fo:font-size="18pt" """, "Big", false)]
    [InlineData("""style:language-asian="ja" style:country-asian="JP" """, "日本", true)]
    [InlineData("""style:language-asian="ja" style:country-asian="JP" """, "日本", false)]
    [InlineData("""fo:font-weight="bold" """, "Bold", true)]
    [InlineData("""fo:font-weight="bold" """, "Bold", false)]
    public async Task IndependentlyStyledTextRequiresLossPermission(string formatting, string text, bool leading)
    {
        var span = $"<text:span text:style-name=\"Change\">{text}</text:span>";
        var named = Styles(Style("P", "", Enabled, "") + "<style:style style:family=\"text\" style:name=\"Change\">"
            + $"<style:text-properties {formatting}/></style:style>");
        using var source = Source(Para("P", leading ? span + " tail" : "Start " + span), "", named, "true");
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal("content.xml", failure.Diagnostic.Part);
        Assert.Contains("Independently styled text", failure.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var sink = new DiagnosticSink();
        using var result = Open(await Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(failure.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal("200", StyleIndent(Read(result, "word/styles.xml"), "P")?.Attribute(W + "firstLineChars")?.Value);
        Assert.Equal(leading ? text + " tail" : "Start " + text, Text(Read(result, "word/document.xml").Descendants(W + "p").Single()));
    }

    [Fact]
    public async Task UnstyledSpanUsesItsParagraphIndent()
    {
        var named = Styles(Style("P", "", Enabled, ""));
        using var source = Source(Para("P", "<text:span>First</text:span> second"), "", named, "true");
        using var baseline = Source(Para("P", "First second"), "", named, "true");
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(source));
    }

    [Fact]
    public async Task NumberedParagraphResetsTheInheritedCharacterIndentInLossyMode()
    {
        var body = "<text:list text:style-name=\"L\"><text:list-item>" + Para("P", "item") + "</text:list-item></text:list>";
        var styles = Styles(Style("P", "", Enabled, "") + """
            <text:list-style style:name="L"><text:list-level-style-bullet text:level="1" text:bullet-char="*"/></text:list-style>
            """);
        using var input = Source(body, "", styles, "true");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("list or note numbering", error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        var sink = new DiagnosticSink();
        using var result = Open(await Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        var paragraph = Read(result, "word/document.xml").Descendants(W + "p").Single().Element(W + "pPr");
        Assert.Equal("0", paragraph?.Element(W + "ind")?.Attribute(W + "firstLineChars")?.Value);
        Assert.NotNull(paragraph?.Element(W + "numPr"));
    }

    [Fact]
    public async Task MalformedAutomaticIndentFailsDuringStyleReading()
    {
        using var input = Source(Para("P", "Invalid"), "", Styles(Style("P", "", """style:auto-text-indent="on" """, "")), "true");
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        Assert.Equal("styles.xml", failure.Diagnostic.Part);
    }

    private static ZipArchive Open(byte[] bytes) => new(new MemoryStream(bytes), ZipArchiveMode.Read);

    private static XElement? StyleIndent(XDocument styles, string name)
        => styles.Descendants(W + "style").Single(node => node.Element(W + "name")?.Attribute(W + "val")?.Value == name)
            .Element(W + "pPr")?.Element(W + "ind");

    private static string Styles(string content) => "<office:styles>" + content + "</office:styles>";
    private static string Para(string style, string text) => $"<text:p text:style-name=\"{style}\">{text}</text:p>";
    private static string Style(string name, string parent, string properties, string font)
        => $"<style:style style:name=\"{name}\" style:family=\"paragraph\""
            + (parent.Length == 0 ? "" : $" style:parent-style-name=\"{parent}\"") + ">"
            + (properties.Length == 0 ? "" : $"<style:paragraph-properties {properties}/>")
            + (font.Length == 0 ? "" : $"<style:text-properties {font}/>") + "</style:style>";

    private static MemoryStream Source(string body, string automatic, string named, string? flag)
    {
        var input = Package(body, automatic, named);
        var settings = Item("UseOldNumbering", "boolean", "false");
        if (flag is not null) { settings += Item(Policy, "boolean", flag); }
        AddSettings(input, Group("configuration-settings", settings));
        return input;
    }
}

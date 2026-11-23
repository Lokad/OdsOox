using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentNumberingWrapTests
{
    private const string Setting = "UnbreakableNumberings";
    private const string Warning = "Word keeps numeric list labels together.";

    [Theory]
    [InlineData(null)]
    [InlineData("true")]
    [InlineData("1")]
    public async Task OrdinaryNativeNumberingKeepsItsFullLivePattern(string? value)
    {
        using var input = Source(List("<text:list-item><text:p>item</text:p></text:list-item>"), NumberStyle("1", 11, ")"), value);
        using var output = Open(await ConvertBytes(input));
        Assert.Equal(new[] { "11)" }, Labels(output));
        Assert.Null(output.GetEntry("word/settings.xml"));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("0")]
    public async Task AContinuingCounterActivatesWrappingWhenItsNextValueGainsADigit(string value)
    {
        const string items = """
            <text:list-item><text:p>first</text:p><text:p>continuation</text:p></text:list-item>
            <text:list-item><text:p>second</text:p></text:list-item>
            """;
        using var input = Source(List(items), NumberStyle("1", 9, ""), value);
        using var output = Open(await ConvertAsync(input, affected: 1));
        Assert.Equal(new[] { "9", "10" }, Labels(output));
        Assert.Equal(new[] { "first", "continuation", "second" }, Read(output, "word/document.xml").Descendants(W + "p").Select(Text));
    }

    [Theory]
    [InlineData("a", 26, "z", false)]
    [InlineData("a", 27, "aa", true)]
    [InlineData("I", 5, "V", false)]
    [InlineData("I", 4, "IV", true)]
    public async Task GlyphCountUsesTheCounterFormat(string format, int start, string label, bool diagnose)
    {
        using var input = Source(List("<text:list-item><text:p>item</text:p></text:list-item>"), NumberStyle(format, start, ""), "false");
        using var output = Open(await ConvertAsync(input, diagnose ? 1 : 0));
        Assert.Equal(new[] { label }, Labels(output));
    }

    [Theory]
    [InlineData("space", "space")]
    [InlineData("listtab", "tab")]
    public async Task ASeparatorDoesNotSplitASingleDigit(string sourceSeparator, string targetSeparator)
    {
        var styles = NumberStyle("1", 9, "").Replace("text:label-followed-by=\"nothing\"",
            $"text:label-followed-by=\"{sourceSeparator}\"", StringComparison.Ordinal);
        using var input = Source(List("<text:list-item><text:p>item</text:p></text:list-item>"), styles, "false");
        using var output = Open(await ConvertBytes(input));
        Assert.Equal(new[] { "9" }, Labels(output));
        Assert.All(Read(output, "word/numbering.xml").Descendants(W + "suff"),
            suffix => Assert.Equal(targetSeparator, (string?)suffix.Attribute(W + "val")));
    }

    [Fact]
    public async Task DefinitionsHeadersAndBulletsDoNotActivateTheNumericPolicy()
    {
        const string body = """
            <text:h text:outline-level="1" text:is-list-header="true">unnumbered heading</text:h>
            <text:list text:style-name="N"><text:list-header><text:p>list header</text:p></text:list-header></text:list>
            <text:list text:style-name="Bullet"><text:list-item><text:p>bullet</text:p></text:list-item></text:list>
            """;
        const string bullet = """
            <text:list-style style:name="Bullet"><text:list-level-style-bullet text:level="1" text:bullet-char="•"/></text:list-style>
            """;
        using var input = Source(body, Outline + NumberStyle("1", 11, ")") + bullet, "false");
        using var output = Open(await ConvertBytes(input));
        Assert.Equal(new[] { "•" }, Labels(output));
        Assert.Equal(3, Read(output, "word/numbering.xml").Descendants(W + "abstractNum").Count());
    }

    [Fact]
    public async Task AVisibleOutlineLabelRequiresTheSamePolicyAsAListLabel()
    {
        using var input = Source("<text:h text:outline-level=\"1\">heading</text:h>", Outline, "false");
        using var output = Open(await ConvertAsync(input, affected: 1));
        Assert.Equal(new[] { "11" }, Labels(output));
        Assert.Equal("0", (string?)Assert.Single(Read(output, "word/document.xml").Descendants(W + "outlineLvl")).Attribute(W + "val"));
    }

    [Theory]
    [InlineData("int", "0", false)]
    [InlineData("boolean", "on", false)]
    [InlineData("boolean", "false", true)]
    public async Task TheDocumentSettingRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        using var input = Source("<text:p>plain</text:p>", "", null);
        var item = DocumentSettingsTests.Item(Setting, type, value);
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", duplicate ? item + item : item));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
    }

    private const string Layout = """
        <style:list-level-properties text:list-level-position-and-space-mode="label-alignment">
          <style:list-level-label-alignment fo:margin-left="12pt" fo:text-indent="-12pt" text:label-followed-by="nothing"/>
        </style:list-level-properties>
        """;

    private const string Outline = """
        <text:outline-style style:name="Outline"><text:outline-level-style text:level="1" style:num-format="1" text:start-value="11">
        """ + Layout + "</text:outline-level-style></text:outline-style>";

    private static string NumberStyle(string format, int start, string suffix) => FormattableString.Invariant($"""
        <text:list-style style:name="N"><text:list-level-style-number text:level="1" style:num-format="{format}" text:start-value="{start}" style:num-suffix="{suffix}">
        {Layout}</text:list-level-style-number></text:list-style>
        """);

    private static string List(string body) => "<text:list text:style-name=\"N\">" + body + "</text:list>";

    private static MemoryStream Source(string content, string styles, string? value)
    {
        var input = Package(content, "", "<office:styles>" + styles + "</office:styles>");
        if (value is not null)
        {
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", DocumentSettingsTests.Item(Setting, "boolean", value)));
        }
        return input;
    }

    private static ZipArchive Open(byte[] output) => new(new MemoryStream(output));

    private static IEnumerable<string> Labels(ZipArchive output) => DocumentNumbering.Labels(
        Read(output, "word/document.xml"), Read(output, "word/numbering.xml")).OfType<string>();

    private static async Task<byte[]> ConvertAsync(MemoryStream input, int affected)
    {
        if (affected == 0) { return await ConvertBytes(input); }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("content.xml", failure.Diagnostic.Part);
        Assert.StartsWith(Warning, failure.Diagnostic.Message);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var output = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(affected, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, note => Assert.StartsWith(Warning, note.Message));
        return output;
    }
}

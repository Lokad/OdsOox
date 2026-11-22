using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentTextCombinationTests
{
    [Theory]
    [InlineData("", null)]
    [InlineData("style:text-combine-start-char='(' style:text-combine-end-char=')'", "round")]
    [InlineData("style:text-combine-start-char='[' style:text-combine-end-char=']'", "square")]
    [InlineData("style:text-combine-start-char='&lt;' style:text-combine-end-char='&gt;'", "angle")]
    [InlineData("style:text-combine-start-char='{' style:text-combine-end-char='}'", "curly")]
    public async Task LinesKeepsEditableTextAndAuthoredBracketPair(string brackets, string? native)
    {
        using var input = Package(Body("東西南北"), Style($"style:text-combine='lines' {brackets}"), "");
        var bytes = await ConvertBytes(input);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        var document = Document(bytes);
        var layout = Assert.Single(document.Descendants(W + "eastAsianLayout"));
        Assert.Equal("1", Attribute(layout, "combine"));
        Assert.Equal(native, Attribute(layout, "combineBrackets"));
        Assert.Equal("東西南北", Text(Run(layout)));
        Assert.Equal("Prior 東西南北 Following", Text(document.Root!));
        var font = layout.Parent?.Element(W + "rFonts");
        Assert.NotNull(font);
        Assert.Equal(Attribute(font, "ascii"), Attribute(font, "eastAsia"));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var settings = Read(zip, "word/settings.xml");
        var mode = Assert.Single(settings.Descendants(W + "compatSetting"));
        Assert.Equal("compatibilityMode", Attribute(mode, "name"));
        Assert.Equal("14", Attribute(mode, "val"));
    }

    [Fact]
    public async Task InheritedLinesKeepsOneGroupAcrossFormattingAndHonorsNoneReset()
    {
        const string styles = """
            <office:styles>
              <style:style style:family="text" style:name="Parent"><style:text-properties style:text-combine="lines" style:text-combine-start-char="["/></style:style>
              <style:style style:family="text" style:name="Formatting"><style:text-properties style:font-weight-asian="bold"/></style:style>
              <style:style style:family="text" style:name="Reset"><style:text-properties style:text-combine="none"/></style:style>
            </office:styles>
            """;
        const string automatic = """
            <style:style style:family="text" style:name="Combine" style:parent-style-name="Parent"><style:text-properties style:text-combine-end-char="]"/></style:style>
            """;
        using var input = Package(Body("東西<text:span text:style-name='Formatting'>南北</text:span><text:bookmark text:name='middle'/>春夏<text:span text:style-name='Reset'>秋冬</text:span>天地"), automatic, styles);
        var document = Document(await ConvertBytes(input));
        var groups = document.Descendants(W + "eastAsianLayout").GroupBy(layout => Attribute(layout, "id")).ToArray();
        Assert.Equal(2, groups.Length);
        Assert.Equal(["東西", "南北", "春夏"], groups[0].Select(layout => Text(Run(layout))));
        Assert.Equal("天地", Text(Run(Assert.Single(groups[1]))));
        Assert.All(groups.SelectMany(group => group), layout => Assert.Equal("square", Attribute(layout, "combineBrackets")));
        var marked = Run(groups[0].ElementAt(1));
        Assert.Equal("1", Attribute(marked.Element(W + "rPr")!.Element(W + "b")!, "val"));
        var ordinary = document.Descendants(W + "r").Single(run => Text(run) == "秋冬");
        Assert.Empty(ordinary.Descendants(W + "eastAsianLayout"));
        Assert.Single(document.Descendants(W + "bookmarkStart"));
        Assert.Equal("Prior 東西南北春夏秋冬天地 Following", Text(document.Root!));
    }

    [Fact]
    public async Task NativeGroupCrossesBufferAndScriptFormattingBoundaries()
    {
        var value = "Plain words " + new string('東', 4083) + "𠮷" + new string('京', 8192);
        using var input = Package(Body(value), Style("style:text-combine='lines' style:font-size-asian='13pt'"), "");
        var document = Document(await ConvertBytes(input));
        var layouts = document.Descendants(W + "eastAsianLayout").ToArray();
        Assert.True(layouts.Length >= 4);
        Assert.Single(layouts.Select(layout => Attribute(layout, "id")).Distinct());
        Assert.Equal(value, string.Concat(layouts.Select(layout => Text(Run(layout)))));
        Assert.Contains(layouts, layout => (string?)layout.Parent?.Element(W + "sz")?.Attribute(W + "val") == "26");
    }

    [Fact]
    public async Task ParagraphAndExplicitInlineBreaksEndNativeGroups()
    {
        using var input = Package(Body("東西<text:line-break/>南北<text:tab/>春夏") + Body("秋冬"), Style("style:text-combine='lines'"), "");
        var document = Document(await ConvertBytes(input));
        var layouts = document.Descendants(W + "eastAsianLayout").ToArray();
        Assert.Equal(["東西", "南北", "春夏", "秋冬"], layouts.Select(layout => Text(Run(layout))));
        Assert.Equal(4, layouts.Select(layout => Attribute(layout, "id")).Distinct().Count());
        Assert.Single(document.Descendants(W + "tab"));
        Assert.Single(document.Descendants(W + "br"));
    }

    [Fact]
    public async Task NoneAndUnusedCombiningStylesDoNotRequestCompatibilitySettings()
    {
        var styles = Style("style:text-combine='none' style:text-combine-start-char='['")
            + "<style:style style:name='Unused' style:family='text'><style:text-properties style:text-combine='letters'/></style:style>";
        using var input = Package(Body("東西南北"), styles, "");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        Assert.Null(zip.GetEntry("word/settings.xml"));
        Assert.Empty(Read(zip, "word/document.xml").Descendants(W + "eastAsianLayout"));
    }

    [Theory]
    [InlineData("style:text-combine='letters'", "Alphabet", "Kumimoji", false)]
    [InlineData("style:text-combine='lines' style:text-combine-start-char='[' style:text-combine-end-char=')'", "東西南北", "brackets are omitted", true)]
    [InlineData("style:text-combine='lines' style:text-combine-start-char='𠮷'", "東西南北", "brackets are omitted", true)]
    [InlineData("style:text-combine='lines'", "Alphabet", "one reduced line", true)]
    [InlineData("style:text-combine='lines'", "123456", "one reduced line", true)]
    public async Task UnsupportedCombiningLayoutKeepsSourceTextWithLossPermission(string attributes, string value, string message, bool native)
    {
        using var input = Package(Body(value), Style(attributes), "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var document = Document(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal($"Prior {value} Following", Text(document.Root!));
        var layouts = document.Descendants(W + "eastAsianLayout");
        if (native) { Assert.Null(Attribute(Assert.Single(layouts), "combineBrackets")); }
        else { Assert.Empty(layouts); }
    }

    [Theory]
    [InlineData("style:text-combine='words'")]
    [InlineData("style:text-combine-start-char='' style:text-combine='none'")]
    [InlineData("style:text-combine-end-char='[]' style:text-combine='lines'")]
    public async Task InvalidCombinationValuesFailInAnUnusedStyle(string attributes)
    {
        using var input = Package("<text:p>Ordinary text</text:p>", Style(attributes), "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, new()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
    }

    [Theory]
    [InlineData("東", "東", "120", null, "10")]
    [InlineData("東西", "東西", "120", null, null)]
    [InlineData("東西南", "東西南", null, null, null)]
    [InlineData("あいうえ", "あいうえ", null, null, null)]
    [InlineData("ＡＢＣＤＥ", "ＡＢＣＤＥ", null, "67", null)]
    [InlineData("𠮷東西南北春夏秋", "𠮷東西南北", null, "67", null)]
    public async Task KumimojiKeepsAtMostFiveWideCharactersInOneEditableCell(string value, string combined, string? spacing, string? widthScale, string? raise)
    {
        using var input = Package(Body(value), Style("style:text-combine='letters'"), "");
        var bytes = await ConvertBytes(input);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        var document = Document(bytes);
        var layout = Assert.Single(document.Descendants(W + "eastAsianLayout"));
        Assert.Equal(combined, Text(Run(layout)));
        Assert.Equal(spacing, RunProperty(layout, "spacing"));
        Assert.Equal(widthScale, RunProperty(layout, "w"));
        Assert.Equal(raise, RunProperty(layout, "position"));
        Assert.Equal($"Prior {value} Following", Text(document.Root!));
    }

    [Fact]
    public async Task AdjacentKumimojiSpansKeepTheirOwnCellsAndNestedFormatting()
    {
        const string text = """
            <text:p><text:span text:style-name="Combine">東西</text:span><text:span text:style-name="Combine">南北<text:span text:style-name="Color">春夏</text:span>冬秋</text:span></text:p>
            """;
        var styles = Style("style:text-combine='letters'")
            + "<style:style style:name='Color' style:family='text'><style:text-properties fo:color='#0044AA'/></style:style>";
        using var input = Package(text, styles, "");
        var document = Document(await ConvertBytes(input));
        var groups = document.Descendants(W + "eastAsianLayout").GroupBy(layout => Attribute(layout, "id")).ToArray();
        Assert.Equal(2, groups.Length);
        Assert.Equal("東西", Text(Run(Assert.Single(groups[0]))));
        Assert.Equal("南北春夏冬", string.Concat(groups[1].Select(layout => Text(Run(layout)))));
        Assert.Equal("0044AA", RunProperty(groups[1].Single(layout => Text(Run(layout)) == "春夏"), "color"));
        Assert.Equal("東西南北春夏冬秋", Text(document.Root!));
    }

    [Fact]
    public async Task BookmarkAfterACompletedKumimojiSpanKeepsTheNativeCell()
    {
        const string body = """
            <text:p><text:span text:style-name="Combine">東西</text:span><text:bookmark text:name="next"/>ordinary text</text:p>
            """;
        using var input = Package(body, Style("style:text-combine='letters'"), "");
        var document = Document(await ConvertBytes(input));
        var layout = Assert.Single(document.Descendants(W + "eastAsianLayout"));
        var bookmark = Assert.Single(document.Descendants(W + "bookmarkStart"));
        Assert.Same(bookmark, Run(layout).ElementsAfterSelf().First());
        Assert.Equal("東西", Text(Run(layout)));
        Assert.Equal("東西ordinary text", Text(document.Root!));
    }

    [Theory]
    [InlineData("東西南北春\uFE00夏", "東西南北春\uFE00夏")]
    [InlineData("東西<text:span text:style-name='Larger'>南北</text:span>", "東西南北")]
    [InlineData("東西<text:bookmark text:name='position'/>南北", "東西南北")]
    [InlineData("가나다라", "가나다라")]
    public async Task KumimojiWarnsWhenThePrefixCannotBePreservedAsAnEditableCell(string markup, string plain)
    {
        var styles = Style("style:text-combine='letters'")
            + "<style:style style:name='Larger' style:family='text'><style:text-properties style:font-size-asian='14pt'/></style:style>";
        using var input = Package(Body(markup), styles, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var document = Document(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("Kumimoji", Assert.Single(sink.Diagnostics).Message);
        Assert.Equal($"Prior {plain} Following", Text(document.Root!));
        Assert.Empty(document.Descendants(W + "eastAsianLayout"));
    }

    private static string Style(string attributes) => $"<style:style style:name='Combine' style:family='text'><style:text-properties {attributes}/></style:style>";
    private static string Body(string content) => $"<text:p>Prior <text:span text:style-name='Combine'>{content}</text:span> Following</text:p>";
    private static string? Attribute(XElement element, string name) => (string?)element.Attribute(W + name);
    private static string? RunProperty(XElement layout, string name) => (string?)layout.Parent?.Element(W + name)?.Attribute(W + "val");
    private static XElement Run(XElement layout) => layout.Ancestors(W + "r").Single();
    private static XDocument Document(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        return Read(zip, "word/document.xml");
    }
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentGlyphEffectsTests
{
    [Theory]
    [InlineData("style:font-relief='embossed'", "emboss")]
    [InlineData("style:font-relief='engraved'", "imprint")]
    [InlineData("style:text-outline='1'", "outline")]
    [InlineData("style:font-relief='none' style:text-outline='0'", null)]
    public async Task SourceEffectSelectsOneNativePropertyAndKeepsText(string attributes, string? expected)
    {
        using var input = Package(StyledText, CharacterStyle("Effect", attributes), "");
        var bytes = await ConvertBytes(input);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "r"));
        Assert.Equal("Original text", Text(run));
        Assert.Equal(expected, Effect(run));
    }

    [Fact]
    public async Task ReliefAndOutlineResetsFollowTheSourceAcrossStyleBindings()
    {
        const string styles = """
            <office:styles>
              <style:default-style style:family="paragraph"><style:text-properties style:font-relief="embossed"/></style:default-style>
              <style:style style:name="Parent" style:family="paragraph"><style:text-properties fo:color="#293B74"/></style:style>
              <style:style style:name="Pressed" style:family="text"><style:text-properties style:font-relief="engraved"/></style:style>
              <style:style style:name="Plain" style:family="text"><style:text-properties style:font-relief="none"/></style:style>
              <style:style style:name="Stroke" style:family="text" style:parent-style-name="Plain"><style:text-properties style:text-outline="true"/></style:style>
              <style:style style:name="Off" style:family="text" style:parent-style-name="Stroke"><style:text-properties style:text-outline="false"/></style:style>
            </office:styles>
            """;
        const string content = """
            <text:p text:style-name="Child">Raised<text:span text:style-name="Pressed">Pressed</text:span>RaisedAgain<text:span text:style-name="Stroke">Contour<text:span text:style-name="Off">Cleared</text:span>ContourAgain</text:span>RaisedLast</text:p>
            """;
        const string automatic = """
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Parent"/>
            """;
        using var input = Package(content, automatic, styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var document = Read(zip, "word/document.xml");
        var runs = document.Descendants(W + "r").ToDictionary(Text, Effect);
        Assert.Equal("emboss", runs["Raised"]);
        Assert.Equal("imprint", runs["Pressed"]);
        Assert.Equal("emboss", runs["RaisedAgain"]);
        Assert.Equal("outline", runs["Contour"]);
        Assert.Null(runs["Cleared"]);
        Assert.Equal("outline", runs["ContourAgain"]);
        Assert.Equal("emboss", runs["RaisedLast"]);
        Assert.DoesNotContain(Read(zip, "word/styles.xml").Descendants(), IsEffect);
        Assert.DoesNotContain(document.Descendants(W + "pPr").Descendants(), IsEffect);
    }

    [Fact]
    public async Task UnusedJointStyleAndIndependentEffectResetsNeedNoLossPermission()
    {
        const string paragraph = """
            <style:style style:name="Both" style:family="paragraph"><style:text-properties style:font-relief="engraved" style:text-outline="true"/></style:style>
            """;
        var styles = paragraph + CharacterStyle("NoRelief", "style:font-relief='none'") + CharacterStyle("NoContour", "style:text-outline='false'");
        const string body = """
            <text:p text:style-name="Both"><text:span text:style-name="NoRelief">Contour</text:span><text:span text:style-name="NoContour">Pressed</text:span></text:p>
            """;
        using var input = Package(body, styles, "");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var runs = Read(zip, "word/document.xml").Descendants(W + "r").ToDictionary(Text, Effect);
        Assert.Equal("outline", runs["Contour"]);
        Assert.Equal("imprint", runs["Pressed"]);
    }

    [Theory]
    [InlineData("embossed", "emboss")]
    [InlineData("engraved", "imprint")]
    public async Task JointOutlineAndReliefRequiresLossPermissionAndRetainsRelief(string relief, string expected)
    {
        using var input = Package(StyledText, CharacterStyle("Effect", $"style:font-relief='{relief}' style:text-outline='true'"), "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("outline and relief", Assert.Single(sink.Diagnostics).Message);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "r"));
        Assert.Equal("Original text", Text(run));
        Assert.Equal(expected, Effect(run));
    }

    [Fact]
    public async Task GeneratedNumberKeepsItsOwnEffectWithoutStylingBodyText()
    {
        const string list = """
            <text:list-style style:name="List"><text:list-level-style-number text:level="1" text:style-name="Effect" style:num-format="1"/></text:list-style>
            """;
        const string body = """
            <text:list text:style-name="List"><text:list-item><text:p>Body text</text:p></text:list-item></text:list>
            """;
        using var input = Package(body, list + CharacterStyle("Effect", "style:font-relief='engraved'"), "");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var document = Read(zip, "word/document.xml");
        var reference = Assert.Single(document.Descendants(W + "numPr"));
        var numbering = Read(zip, "word/numbering.xml");
        var number = Assert.Single(numbering.Descendants(W + "num"), n => Value(reference, "numId") == (string?)n.Attribute(W + "numId"));
        var definition = Assert.Single(numbering.Descendants(W + "abstractNum"), n => Value(number, "abstractNumId") == (string?)n.Attribute(W + "abstractNumId"));
        var level = Assert.Single(definition.Elements(W + "lvl"), n => Value(reference, "ilvl") == (string?)n.Attribute(W + "ilvl"));
        var properties = level.Element(W + "rPr");
        Assert.NotNull(properties);
        Assert.Equal(W + "imprint", Assert.Single(properties.Elements(), IsEffect).Name);
        Assert.DoesNotContain(document.Descendants(), IsEffect);
    }

    [Theory]
    [InlineData("0%", "100000")]
    [InlineData("50%", "50000")]
    [InlineData("100%", "0")]
    public async Task OutlinedTextKeepsOpacityOnItsStrokeAndClearsTheInterior(string opacity, string transparency)
    {
        using var input = Package(StyledText, CharacterStyle("Effect", "style:text-outline='true' " + Opacity(opacity)), "");
        var bytes = await ConvertBytes(input);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "r"));
        Assert.Null(Effect(run));
        var outline = Assert.Single(run.Descendants(W14 + "textOutline"));
        Assert.Equal("1778", (string?)outline.Attribute(W14 + "w"));
        var color = Assert.Single(outline.Descendants(W14 + "srgbClr"));
        Assert.Equal("293B74", (string?)color.Attribute(W14 + "val"));
        Assert.Equal(transparency, (string?)Assert.Single(color.Elements(W14 + "alpha")).Attribute(W14 + "val"));
        Assert.Single(Assert.Single(run.Descendants(W14 + "textFill")).Elements(W14 + "noFill"));
        Assert.Equal("Original text", Text(run));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReliefAndOpacityConflictKeepsOpacityAndAnyOutline(bool outline)
    {
        var attributes = "style:font-relief='embossed' " + (outline ? "style:text-outline='true' " : "") + Opacity("50%");
        using var input = Package(StyledText, CharacterStyle("Effect", attributes), "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("opacity suppresses native relief", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "r"));
        Assert.Null(Effect(run));
        Assert.Equal(outline ? 1 : 0, run.Descendants(W14 + "textOutline").Count());
        Assert.Equal("50000", (string?)Assert.Single(run.Descendants(W14 + "alpha")).Attribute(W14 + "val"));
        Assert.Equal("Original text", Text(run));
    }

    [Theory]
    [InlineData("style:font-relief='raised'")]
    [InlineData("style:text-outline='yes'")]
    public async Task MalformedEffectFlagsFailEvenOnAnUnusedStyle(string attributes)
    {
        using var input = Package("<text:p>Other text</text:p>", CharacterStyle("Effect", attributes), "");
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, new()));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
    }

    private const string StyledText = "<text:p><text:span text:style-name='Effect'>Original text</text:span></text:p>";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static string CharacterStyle(string name, string attributes)
        => $"<style:style style:name='{name}' style:family='text'><style:text-properties {attributes}/></style:style>";
    private static string Opacity(string value) => $"xmlns:loext='urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0' fo:color='#293B74' loext:opacity='{value}'";
    private static bool IsEffect(XElement node) => node.Name.Namespace == W && node.Name.LocalName is "outline" or "emboss" or "imprint";
    private static string? Effect(XElement run) => run.Element(W + "rPr")?.Elements().SingleOrDefault(IsEffect)?.Name.LocalName;
    private static string? Value(XElement element, string name) => (string?)element.Element(W + name)?.Attribute(W + "val");
}

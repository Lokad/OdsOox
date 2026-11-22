using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SmallCapsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentUnderlineTests
{
    private const string Solid = "style:text-underline-style='solid'";
    private const string FixedColor = "style:text-underline-color='#d72931'";
    private const string FollowFont = "style:text-underline-color='font-color'";

    [Theory]
    [InlineData("solid", "single", "auto", "continuous", "single")]
    [InlineData("solid", "double", "auto", "continuous", "double")]
    [InlineData("solid", "single", "bold", "continuous", "thick")]
    [InlineData("solid", "single", "auto", "skip-white-space", "words")]
    [InlineData("dotted", "single", "auto", "continuous", "dotted")]
    [InlineData("dotted", "single", "bold", "continuous", "dottedHeavy")]
    [InlineData("dash", "single", "auto", "continuous", "dash")]
    [InlineData("dash", "single", "bold", "continuous", "dashedHeavy")]
    [InlineData("long-dash", "single", "auto", "continuous", "dashLong")]
    [InlineData("long-dash", "single", "bold", "continuous", "dashLongHeavy")]
    [InlineData("dot-dash", "single", "auto", "continuous", "dotDash")]
    [InlineData("dot-dash", "single", "bold", "continuous", "dashDotHeavy")]
    [InlineData("dot-dot-dash", "single", "auto", "continuous", "dotDotDash")]
    [InlineData("dot-dot-dash", "single", "bold", "continuous", "dashDotDotHeavy")]
    [InlineData("wave", "single", "auto", "continuous", "wave")]
    [InlineData("wave", "single", "bold", "continuous", "wavyHeavy")]
    [InlineData("wave", "double", "auto", "continuous", "wavyDouble")]
    public async Task EditableNativePatternsKeepTheOriginalTextAndSeparatePaint(
        string pattern, string type, string width, string mode, string native)
    {
        using var source = Source(Declaration(pattern, type, width, mode) + " " + FixedColor);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            Check(path, "AA BB CC", native, "D72931");
        });
    }

    [Fact]
    public async Task InheritedPaintAndExplicitResetsRemainOnTheAppliedRuns()
    {
        var named = "<office:styles>"
            + Style("Parent", "paragraph", null, Solid + " " + FixedColor + " fo:color='#293B74' style:text-underline-width='bold'")
            + Style("ParagraphReset", "paragraph", "Parent", FollowFont + " style:text-underline-width='auto'")
            + Style("WordReset", "text", null, FollowFont + " style:text-underline-width='auto' style:text-underline-mode='skip-white-space'")
            + Style("ColorOnly", "text", null, "style:text-underline-color='#0F9952'")
            + Style("Off", "text", null, "style:text-underline-style='none'")
            + "</office:styles>";
        const string content = "<text:p text:style-name='Parent'>base<text:span text:style-name='WordReset'>word reset</text:span>"
            + "<text:span text:style-name='ColorOnly'>green</text:span><text:span text:style-name='Off'>off</text:span>again</text:p>"
            + "<text:p text:style-name='ParagraphReset'>paragraph reset</text:p><text:p><text:span text:style-name='ColorOnly'>no line</text:span></text:p>";
        using var source = Package(content, "", named);
        var bytes = await ConvertBytes(source);
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            Check(path, "base", "thick", "D72931");
            Check(path, "word reset", "words", "font-color");
            Check(path, "green", "thick", "0F9952");
            Check(path, "off", "none", null);
            Check(path, "again", "thick", "D72931");
            Check(path, "paragraph reset", "single", "font-color");
            Check(path, "no line", "none", null);
        });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var styles = Read(zip, "word/styles.xml");
        Assert.Empty(styles.Descendants(W + "u").Attributes(W + "color"));
        Assert.Contains(styles.Descendants(W + "u"), u => (string?)u.Attribute(W + "val") == "thick");
    }

    [Fact]
    public async Task ALeakedNativeStyleColorOverridesTheFontBindingAndFailsTheIntent()
    {
        var named = "<office:styles>" + Style("Parent", "paragraph", null, Solid + " " + FixedColor)
            + Style("Reset", "text", null, FollowFont) + "</office:styles>";
        using var source = Package("<text:p text:style-name='Parent'><text:span text:style-name='Reset'>reset</text:span></text:p>", "", named);
        using var image = new MemoryStream();
        image.Write(await ConvertBytes(source));
        using (var zip = new ZipArchive(image, ZipArchiveMode.Update, true))
        {
            const string part = "word/styles.xml";
            var xml = Read(zip, part);
            var parent = xml.Descendants(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == "Parent");
            Assert.Single(parent.Descendants(W + "u")).SetAttributeValue(W + "color", "D72931");
            zip.GetEntry(part)?.Delete();
            using var output = zip.CreateEntry(part).Open();
            xml.Save(output);
        }
        await DocumentOutputAssertions.Inspect(image.ToArray(), path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            var errors = RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[]
                { new { text = "reset", underline = "single", underlineColor = "font-color" } }));
            Assert.Equal("The underline no longer follows its text color.", Assert.Single(errors));
        });
    }

    [Theory]
    [InlineData("dash", "single", "auto", "skip-white-space", "skips spaces", "dash")]
    [InlineData("dot-dash", "double", "bold", "continuous", "no double underline for this pattern", "dashDotHeavy")]
    [InlineData("wave", "double", "bold", "continuous", "no bold double underline", "wavyDouble")]
    [InlineData("solid", "single", "bold", "skip-white-space", "skips spaces", "thick")]
    public async Task UnavailableCombinationsDiagnoseThePropertyTheyLose(string pattern, string type, string width,
        string mode, string diagnostic, string fallback)
    {
        using var source = Source(Declaration(pattern, type, width, mode) + " " + FixedColor);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message);
        source.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message);
        await DocumentOutputAssertions.Inspect(bytes, path => Check(path, "AA BB CC", fallback, "D72931"));
    }

    [Fact]
    public async Task UsedResetsCanRepairOtherwiseUnrepresentableInheritedUnderlines()
    {
        var named = "<office:styles>"
            + Style("Unused", "text", null, Declaration("dash", "double", "bold", "skip-white-space"))
            + Style("Fixed", "text", "Unused", "style:text-underline-type='single' style:text-underline-mode='continuous'")
            + Style("Off", "text", "Unused", "style:text-underline-style='none'") + "</office:styles>";
        using var input = Package("<text:p><text:span text:style-name='Fixed'>fixed</text:span><text:span text:style-name='Off'>off</text:span></text:p>", "", named);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            Check(path, "fixed", "dashedHeavy", "font-color");
            Check(path, "off", "none", null);
        });
    }

    [Fact]
    public async Task ListLabelsHaveTheirOwnPatternAndColorBinding()
    {
        var styles = "<office:styles>" + Style("Body", "paragraph", null, Solid + " " + FixedColor)
            + "<text:list-style style:name='List'><text:list-level-style-number text:level='1' style:num-format='1'>"
            + "<style:text-properties style:text-underline-style='wave' style:text-underline-type='double' "
            + FollowFont + "/></text:list-level-style-number></text:list-style></office:styles>";
        using var source = Package("<text:list text:style-name='List'><text:list-item><text:p text:style-name='Body'>body</text:p></text:list-item></text:list>", "", styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var run = Read(zip, "word/document.xml").Descendants(W + "r").Single();
        Assert.Equal("D72931", (string?)run.Descendants(W + "u").Single().Attribute(W + "color"));
        var label = Read(zip, "word/numbering.xml").Descendants(W + "lvl")
            .First(level => (string?)level.Attribute(W + "ilvl") == "0").Descendants(W + "u").Single();
        Assert.Equal("wavyDouble", (string?)label.Attribute(W + "val"));
        Assert.Null(label.Attribute(W + "color"));
    }

    [Theory]
    [InlineData("style", "wavy")]
    [InlineData("type", "triple")]
    [InlineData("mode", "words")]
    public async Task InvalidUnderlineTokensFailEvenInUnusedStyles(string property, string value)
    {
        using var input = Package("<text:p>plain</text:p>", Style("Unused", "text", null, $"style:text-underline-{property}='{value}'"), "");
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, new()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
    }

    private static MemoryStream Source(string attributes)
        => Package("<text:p><text:span text:style-name='Effect'>AA BB CC</text:span></text:p>",
            Style("Effect", "text", null, "fo:color='#293B74' " + attributes), "");
    private static string Declaration(string pattern, string type, string width, string mode)
        => $"style:text-underline-style='{pattern}' style:text-underline-type='{type}' style:text-underline-width='{width}' style:text-underline-mode='{mode}'";
    private static void Check(string path, string text, string underline, string? underlineColor)
    {
        var expected = new Dictionary<string, string> { ["text"] = text, ["underline"] = underline };
        if (underlineColor is not null) { expected["underlineColor"] = underlineColor; }
        Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { expected })));
    }
}

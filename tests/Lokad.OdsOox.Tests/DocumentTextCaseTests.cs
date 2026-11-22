using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SmallCapsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentTextCaseTests
{
    private const string Upper = "fo:text-transform=\"uppercase\"";
    private const string None = "fo:text-transform=\"none\"";

    [Fact]
    public async Task InheritedUppercaseAndExplicitResetsCoexistWithSmallCaps()
    {
        var styles = "<office:styles>"
            + Style("Small", "paragraph", null, "fo:font-variant=\"small-caps\"")
            + Style("Upper", "paragraph", "Small", Upper + " fo:font-variant=\"normal\"")
            + Style("Plain", "paragraph", "Upper", None)
            + Style("Words", "text", null, Upper)
            + Style("Reset", "text", "Words", None)
            + Style("Variant", "text", "Reset", "fo:font-variant=\"small-caps\"")
            + "</office:styles>";
        using var source = Package("<text:p text:style-name=\"Small\">small para</text:p>"
            + "<text:p text:style-name=\"Upper\">mIxEd"
            + "<text:span text:style-name=\"Reset\">reset</text:span>"
            + "<text:span text:style-name=\"Variant\">small span</text:span>again</text:p>"
            + "<text:p text:style-name=\"Plain\">plain para<text:span text:style-name=\"Words\">upper span</text:span></text:p>", "", styles);

        var bytes = await ConvertBytes(source);
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            Check(path, "small para", allCaps: false, smallCaps: true);
            Check(path, "mIxEd", allCaps: true);
            Check(path, "reset", allCaps: false);
            Check(path, "small span", allCaps: false, smallCaps: true);
            Check(path, "again", allCaps: true);
            Check(path, "plain para", allCaps: false);
            Check(path, "upper span", allCaps: true);
        });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Empty(Read(zip, "word/styles.xml").Descendants(W + "caps"));
        Assert.All(Read(zip, "word/document.xml").Descendants(W + "caps"), caps =>
            Assert.Null(caps.Parent!.Element(W + "smallCaps")));
    }

    [Theory]
    [InlineData("tr-TR", "istanbul küçük ı i I İ")]
    [InlineData("en-US", "café Ångström άλφα ёж հայ Ａｂｃ 漢字 العربية 🧮")]
    [InlineData("vi-VN", "tiếng Việt")]
    [InlineData("el-GR", "αλφα ωμεγα ϋ")]
    public async Task QualifiedScriptsRetainOriginalCharactersAndNativeAllCaps(string language, string value)
    {
        using var source = Package("<text:p text:style-name=\"Body\">" + value + "</text:p>",
            Style("Body", "paragraph", null, Upper + " style:rfc-language-tag=\"" + language + "\""), "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path => Check(path, value, allCaps: true));
    }

    [Theory]
    [InlineData("uppercase", "de-DE", "Straße", "U+00DF")]
    [InlineData("uppercase", "el-GR", "άλφα", "U+03AC")]
    [InlineData("uppercase", "az-Latn-AZ", "iki", "U+0069")]
    [InlineData("uppercase", "ka-GE", "ქართული", "U+10E5")]
    [InlineData("uppercase", "en-US", "ﬁnal", "U+FB01")]
    [InlineData("uppercase", "und", "ⓐ", "U+24D0")]
    [InlineData("uppercase", "und", "𐐷", "U+10437")]
    [InlineData("lowercase", "en-US", "MiXeD", "Lowercase display")]
    [InlineData("capitalize", "en-US", "MiXeD", "Capitalized display")]
    public async Task UnqualifiedDisplayRequiresLossPermissionAndKeepsText(string transform, string lang, string value, string diagnostic)
    {
        using var input = Package("<text:p text:style-name=\"Case\">" + value + "</text:p>",
            Style("Case", "paragraph", null, "fo:text-transform=\"" + transform + "\" style:rfc-language-tag=\"" + lang + "\""), "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message);

        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains(diagnostic, warning.Message);
        await DocumentOutputAssertions.Inspect(bytes, path => Check(path, value, allCaps: false));
    }

    [Fact]
    public async Task UnusedAndOverriddenTransformsRequireNoLossPermission()
    {
        var styles = "<office:styles>"
            + Style("Unused", "text", null, "fo:text-transform=\"capitalize\"")
            + Style("Lower", "paragraph", null, "fo:text-transform=\"lowercase\"")
            + Style("Plain", "paragraph", "Lower", None) + "</office:styles>";
        using var source = Package("<text:p text:style-name=\"Plain\">Keep MiXeD</text:p>", "", styles);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path => Check(path, "Keep MiXeD", allCaps: false));
    }

    [Fact]
    public async Task ListTemplateAndLiteralNoteMarkKeepTheirOriginalLabels()
    {
        var styles = "<office:styles>" + Style("Label", "text", null, Upper)
            + "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"a\" style:num-prefix=\"item \" style:num-suffix=\":\" text:style-name=\"Label\"/></text:list-style></office:styles>";
        using var source = Package("<text:list text:style-name=\"N\"><text:list-item><text:p>item</text:p></text:list-item></text:list>"
            + "<text:p><text:span text:style-name=\"Label\">text<text:note text:note-class=\"footnote\"><text:note-citation text:label=\"note\">note</text:note-citation>"
            + "<text:note-body><text:p>body</text:p></text:note-body></text:note></text:span></text:p>", "", styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        Assert.Contains(Read(zip, "word/numbering.xml").Descendants(W + "lvl"), level =>
            (string?)level.Element(W + "lvlText")?.Attribute(W + "val") == "item %1:"
            && (string?)level.Element(W + "rPr")?.Element(W + "caps")?.Attribute(W + "val") == "1");
        XElement run = Read(zip, "word/document.xml").Descendants(W + "r")
            .Single(r => r.Element(W + "t")?.Value == "note");
        Assert.Equal("1", (string?)run.Element(W + "rPr")?.Element(W + "caps")?.Attribute(W + "val"));
    }

    private static void Check(string path, string text, bool allCaps, bool smallCaps = false)
        => Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text, allCaps, smallCaps } })));
}

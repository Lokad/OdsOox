using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class SmallCapsTests
{
    [Theory]
    [InlineData("small-caps", true)]
    [InlineData("normal", false)]
    [InlineData(" \tsmall-caps\r\n", true)]
    public async Task FontVariantsRetainTheirNativePolicyAndOriginalCharacters(string value, bool enabled)
    {
        using var input = Package("<text:p text:style-name=\"P\">Mixed Abc βγ Жя 🧮</text:p>", Style("P", "paragraph", null, "fo:font-variant=\"" + value + "\""), "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => Check(path, "Mixed Abc βγ Жя 🧮", enabled));
    }

    [Theory]
    [InlineData("false")]
    [InlineData(" &#x9;0 ")]
    public async Task EightyPercentSmallCapsUseNativeFormattingWithoutExtraSettings(string value)
    {
        using var baseline = ScalingSource();
        using var source = ScalingSource();
        AddScale(source, value);
        var actual = await ConvertBytes(source);
        Assert.Equal(await ConvertBytes(baseline), actual);
        using var zip = new ZipArchive(new MemoryStream(actual));
        Assert.Null(zip.GetEntry("word/settings.xml"));
    }

    [Fact]
    public async Task LegacySmallCapsScaleRequiresLossPermission()
    {
        using var source = ScalingSource();
        AddScale(source, "true");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("SmallCapsPercentage66=true", Assert.Single(sink.Diagnostics).Message);

        source.Position = 0; sink.Diagnostics.Clear();
        var actual = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        await DocumentOutputAssertions.Inspect(actual, path => Check(path, "Keep MiXeD", true));
    }

    [Theory]
    [InlineData("")] [InlineData("SMALL-CAPS")] [InlineData("inherit")] [InlineData("smallcaps")]
    [InlineData("all-small-caps")] [InlineData(" normal ")]
    public async Task InvalidUnusedVariantsFailUnderBothPolicies(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:p>untouched</text:p>", Style("Unused", "text", null, "fo:font-variant=\"" + value + "\""), "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("uppercase")] [InlineData("lowercase")] [InlineData("capitalize")]
    public async Task ActiveCaseTransformsRequireLossPermissionWithoutRewritingCharacters(string transform)
    {
        var definition = Style("P", "paragraph", null, "fo:font-variant=\"small-caps\" fo:text-transform=\"" + transform + "\"");
        using var strict = Package("<text:p text:style-name=\"P\">Keep MiXeD</text:p>", definition, "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        using var lossy = Package("<text:p text:style-name=\"P\">Keep MiXeD</text:p>", definition, ""); output.SetLength(0); sink.Diagnostics.Clear();
        await TextDocumentConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(ConversionDiagnosticSeverity.Warning, sink.Diagnostics[0].Severity); Assert.Equal(0, budget.Current);
        await DocumentOutputAssertions.Inspect(output.ToArray(), path => Check(path, "Keep MiXeD", true));
    }

    [Theory]
    [InlineData("")] [InlineData("inherit")] [InlineData("UPPERCASE")] [InlineData(" smallcaps ")]
    public async Task KnownMalformedTransformsAreNotTreatedAsLossyContent(string transform)
    {
        using var input = Package("<text:p>unused</text:p>", Style("Unused", "paragraph", null, "fo:text-transform=\"" + transform + "\""), "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task DefaultsNamedParentsAutomaticOverridesAndNestedResetsStayIndependent()
    {
        var common = "<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties fo:font-variant=\"small-caps\"/></style:default-style>"
            + Style("Base", "text", null, "fo:font-variant=\"small-caps\"") + Style("Reset", "text", "Base", "fo:font-variant=\"normal\"")
            + Style("Child", "text", "Base", "fo:text-transform=\"none\"") + "</office:styles>";
        using var input = Package("<text:p>DEFAULT <text:span text:style-name=\"Base\">OUTER <text:span text:style-name=\"Reset\">NORMAL</text:span> AGAIN</text:span>"
            + "<text:span text:style-name=\"Child\"> INHERITED</text:span><text:span text:style-name=\"Local\"> LOCAL</text:span></text:p>", Style("Local", "text", "Base", "fo:font-variant=\"normal\""), common);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            foreach (var text in new[] { "DEFAULT", "OUTER", "AGAIN", "INHERITED" }) { Check(path, text, true); }
            foreach (var text in new[] { "NORMAL", "LOCAL" }) { Check(path, text, false); }
        });
    }

    [Fact]
    public async Task MissingVariantInventsNoNativeSmallCapsProperty()
    {
        using var input = Package("<text:p>Unchanged</text:p>", "", ""); using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        foreach (var part in new[] { "word/document.xml", "word/styles.xml" }) { Assert.Empty(Read(zip, part).Descendants(W + "smallCaps")); }
    }

    [Fact]
    public async Task NamespaceAliasesAttributeOrderAndInactiveTransformAreEquivalent()
    {
        using var first = Package("<text:p text:style-name=\"P\">Mixed Abc</text:p>", Style("P", "paragraph", null, "fo:font-variant=\"small-caps\""), "");
        using var equivalent = Package("<text:p text:style-name=\"P\">Mixed Abc</text:p>", Style("P", "paragraph", null, "xmlns:case=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" case:text-transform=\" none \" case:font-variant=\" small-caps \""), "");
        Assert.Equal(await ConvertBytes(first), await ConvertBytes(equivalent));
    }

    [Theory]
    [InlineData("header")] [InlineData("note")] [InlineData("comment")]
    public async Task SecondaryStoriesReuseTheSameInheritedSmallCapsAndResets(string story)
    {
        var common = "<office:styles>" + Style("Small", "text", null, "fo:font-variant=\"small-caps\"") + Style("Normal", "text", "Small", "fo:font-variant=\"normal\"") + "</office:styles>";
        const string inner = "<text:p><text:span text:style-name=\"Small\">SMALL</text:span><text:span text:style-name=\"Normal\">NORMAL</text:span></text:p>";
        var body = "<text:p>body";
        if (story == "header")
        {
            common += "<office:automatic-styles><style:page-layout style:name=\"L\"/></office:automatic-styles><office:master-styles><style:master-page style:name=\"Standard\" style:page-layout-name=\"L\"><style:header>" + inner + "</style:header></style:master-page></office:master-styles>";
        }
        else if (story == "note") { body += "<text:note text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body>" + inner + "</text:note-body></text:note>"; }
        else { body += "<office:annotation>" + inner + "</office:annotation>"; }
        using var input = Package(body + "</text:p>", "", common); using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var xml = Read(zip, story == "header" ? "word/header1.xml" : story == "note" ? "word/footnotes.xml" : "word/comments.xml");
        foreach (var (text, enabled) in new[] { ("SMALL", true), ("NORMAL", false) })
        {
            var run = xml.Descendants(W + "r").Single(r => r.Elements(W + "t").Any(t => t.Value == text));
            Assert.Equal(enabled ? "1" : "0", (string?)run.Element(W + "rPr")?.Element(W + "smallCaps")?.Attribute(W + "val"));
        }
    }

    [Fact]
    public async Task RepeatedCellContentAndNumberingLabelsRetainTheirDistinctPolicies()
    {
        var common = "<office:styles>" + Style("Small", "text", null, "fo:font-variant=\"small-caps\"") + "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"a\" text:style-name=\"Small\"/></text:list-style></office:styles>";
        using var input = Package("<table:table><table:table-column/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell><text:p><text:span text:style-name=\"Small\">REPEAT</text:span></text:p></table:table-cell></table:table-row></table:table>"
            + "<text:list text:style-name=\"N\"><text:list-item><text:p>item</text:p></text:list-item></text:list>", "", common);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input))); var document = Read(zip, "word/document.xml");
        var repeated = document.Descendants(W + "r").Where(r => r.Elements(W + "t").Any(t => t.Value == "REPEAT")).ToArray(); Assert.Equal(2, repeated.Length);
        Assert.All(repeated, r => Assert.Equal("1", (string?)r.Element(W + "rPr")?.Element(W + "smallCaps")?.Attribute(W + "val")));
        Assert.Contains(Read(zip, "word/numbering.xml").Descendants(W + "lvl").Elements(W + "rPr").Elements(W + "smallCaps"), n => (string?)n.Attribute(W + "val") == "1");
    }

    internal static string Style(string name, string family, string? parent, string attributes)
        => "<style:style style:name=\"" + name + "\" style:family=\"" + family + "\"" + (parent is null ? "" : " style:parent-style-name=\"" + parent + "\"") + "><style:text-properties " + attributes + "/></style:style>";
    private static MemoryStream ScalingSource() => Package("<text:p text:style-name=\"Caps\">Keep MiXeD</text:p>",
        Style("Caps", "paragraph", null, "fo:font-variant=\"small-caps\""), "");
    private static void AddScale(MemoryStream source, string value)
        => DocumentSettingsTests.AddSettings(source, DocumentSettingsTests.Group("configuration-settings",
            DocumentSettingsTests.Item("SmallCapsPercentage66", "boolean", value)));
    private static void Check(string path, string text, bool smallCaps) => Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text, smallCaps, allCaps = false } })));
}

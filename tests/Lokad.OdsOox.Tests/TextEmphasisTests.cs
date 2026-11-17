using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextEmphasisFixture() : SemanticFeatureFixture("text-emphasis.odt.xml", "features/text-emphasis-expectations.json", ["content", "emphasis"]);

public sealed class TextEmphasisTests
{
    [Theory]
    [InlineData("disc above", "dot")] [InlineData("disc below", "underDot")]
    [InlineData("circle above", "circle")] [InlineData("accent above", "comma")]
    [InlineData("none", "none")] [InlineData("none above", "none")] [InlineData("none below", "none")]
    [InlineData(" \tdisc \r\nabove\t", "dot")]
    public async Task MarksApplyToAsianScalarsWithoutChangingLatinOrComplexCharacters(string source, string expected)
    {
        using var input = Package("<text:p text:style-name=\"P\">漢字 Latin العربية</text:p>", SmallCapsTests.Style("P", "paragraph", null, "style:text-emphasize=\"" + source + "\""), "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => Check(path, [("漢字", expected), ("Latin", "none"), ("العربية", "none")]));
    }

    [Theory]
    [InlineData("")] [InlineData("disc")] [InlineData("dot")] [InlineData("inherit")]
    [InlineData("DISC above")] [InlineData("circle left")] [InlineData("accent ABOVE")]
    [InlineData("none above below")] [InlineData("none above")] [InlineData("disc above extra")]
    public async Task MalformedUnusedDeclarationsFailUnderBothPolicies(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:p>Unchanged</text:p>", SmallCapsTests.Style("Unused", "text", null, "style:text-emphasize=\"" + value + "\""), "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("dot above")] [InlineData("dot below")] [InlineData("circle below")] [InlineData("accent below")]
    public async Task UnrepresentableMarksRequireLossAndDoNotReviveParentEmphasis(string value)
    {
        var styles = SmallCapsTests.Style("Parent", "paragraph", null, "style:text-emphasize=\"disc above\"")
            + SmallCapsTests.Style("Child", "paragraph", "Parent", "style:text-emphasize=\"" + value + "\"");
        using var strict = Package("<text:p text:style-name=\"Child\">保留 Latin</text:p>", "", "<office:styles>" + styles + "</office:styles>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        using var lossy = Package("<text:p text:style-name=\"Child\">保留 Latin</text:p>", "", "<office:styles>" + styles + "</office:styles>"); output.SetLength(0); sink.Diagnostics.Clear();
        await TextDocumentConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(ConversionDiagnosticSeverity.Warning, sink.Diagnostics[0].Severity); Assert.Equal(0, budget.Current);
        await DocumentOutputAssertions.Inspect(output.ToArray(), path => Check(path, [("保留", "none"), ("Latin", "none")]));
    }

    [Fact]
    public async Task ParentAndChildResetsRemainIndependentOfOtherAsianFontMetrics()
    {
        var common = "<office:styles>" + SmallCapsTests.Style("On", "text", null, "style:text-emphasize=\"circle above\" style:font-size-asian=\"20pt\"")
            + SmallCapsTests.Style("Off", "text", "On", "style:text-emphasize=\"none\"") + "</office:styles>";
        using var input = Package("<text:p><text:span text:style-name=\"On\">始終 <text:span text:style-name=\"Off\">解除</text:span> 戻る</text:span></text:p>", "", common);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => Check(path, [("始終", "circle"), ("解除", "none"), ("戻る", "circle")]));
    }

    [Fact]
    public async Task DefaultEmphasisFollowsSupplementaryAndWeakScalarsAcrossTextWindows()
    {
        var text = new string('漢', 4095) + "𠀀Ａ\uFE00\u0301 Latin العربية";
        using var input = Package("<text:p>" + text + "</text:p>", "", "<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties style:text-emphasize=\"disc above\"/></style:default-style></office:styles>");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            Check(path, [("𠀀Ａ\uFE00", "dot"), ("\u0301", "none"), ("Latin", "none"), ("العربية", "none")]);
            using var zip = ZipFile.OpenRead(path); Assert.Equal(text, string.Concat(Read(zip, "word/document.xml").Descendants(W + "t").Select(t => t.Value)));
        });
    }

    [Theory]
    [InlineData("漢", false)] [InlineData("A", false)] [InlineData("第1章", true)]
    public async Task LabelScriptSelectionDiagnosesOnlyMixedActiveEmphasis(string label, bool mixed)
    {
        var common = "<office:styles>" + SmallCapsTests.Style("On", "text", null, "style:text-emphasize=\"disc above\"")
            + "<text:list-style style:name=\"N\"><text:list-level-style-bullet text:level=\"1\" text:bullet-char=\"" + label + "\" text:style-name=\"On\"/></text:list-style></office:styles>";
        // A bullet is one scalar; use an ordered label for the mixed case.
        if (mixed) { common = common.Replace("<text:list-level-style-bullet text:level=\"1\" text:bullet-char=\"第1章\"", "<text:list-level-style-number text:level=\"1\" style:num-format=\"1\" style:num-prefix=\"第\" style:num-suffix=\"章\"", StringComparison.Ordinal); }
        using var input = Package("<text:list text:style-name=\"N\"><text:list-item><text:p>item</text:p></text:list-item></text:list>", "", common);
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (mixed)
        {
            using var strict = Package("<text:list text:style-name=\"N\"><text:list-item><text:p>item</text:p></text:list-item></text:list>", "", common);
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current); output.SetLength(0); sink.Diagnostics.Clear();
        }
        await TextDocumentConverter.ConvertAsync(input, output, new(mixed ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Equal(mixed ? 1 : 0, sink.Diagnostics.Count); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(new MemoryStream(output.ToArray()));
        var marks = Read(zip, "word/numbering.xml").Descendants(W + "lvl").Elements(W + "rPr").Elements(W + "em").ToArray(); Assert.Equal(9, marks.Length);
        Assert.All(marks, mark => Assert.Equal(label == "漢" ? "dot" : "none", (string?)mark.Attribute(W + "val")));
    }

    private static void Check(string path, (string Text, string Mark)[] wanted)
    {
        var intent = JsonSerializer.SerializeToElement(wanted.Select(x => new { text = x.Text, emphasis = x.Mark }));
        Assert.Empty(RunFormattingExpectations.Check(path, intent));
    }
}

public sealed class TextEmphasisIntentTests(TextEmphasisFixture fixture) : IClassFixture<TextEmphasisFixture>
{
    [Theory]
    [InlineData("kind")] [InlineData("position")] [InlineData("clear")] [InlineData("latin")]
    [InlineData("reset")] [InlineData("live-main")] [InlineData("live-styles")]
    public async Task SchemaValidMarkChangesFailFormattingWithoutChangingStoredCharacters(string mutation)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.CopyOutput());
        if (mutation == "live-main") { NativeDocumentMutation.Redirect(stream, "document.xml", "active-document.xml", "officeDocument"); }
        if (mutation == "live-styles") { NativeDocumentMutation.Redirect(stream, "styles.xml", "active-styles.xml", "styles"); }
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var part = mutation == "live-main" ? "word/active-document.xml" : "word/document.xml";
            var xml = Read(zip, part); var needle = mutation == "latin" ? "Latin" : mutation == "reset" ? "取消" : "漢字";
            var run = xml.Descendants(W + "r").Single(r => r.Elements(W + "t").Any(t => t.Value.Contains(needle, StringComparison.Ordinal)));
            var properties = run.Element(W + "rPr") ?? throw new InvalidDataException();
            var value = mutation is "clear" ? "none" : mutation == "position" ? "underDot" : mutation is "reset" or "latin" ? "dot" : "circle";
            if (mutation == "live-styles")
            {
                properties.Element(W + "em")?.Remove(); var styles = Read(zip, "word/active-styles.xml"); var id = (string?)properties.Element(W + "rStyle")?.Attribute(W + "val");
                var definition = styles.Descendants(W + "style").Single(s => (string?)s.Attribute(W + "styleId") == id);
                definition.Element(W + "rPr")?.Element(W + "em")?.SetAttributeValue(W + "val", value); Write(zip, "word/active-styles.xml", styles);
            }
            else { properties.Element(W + "em")?.SetAttributeValue(W + "val", value); }
            Write(zip, part, xml);
        }
        await DocumentOutputAssertions.Inspect(stream.ToArray(), path =>
        {
            var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/text-emphasis-expectations.json");
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "emphasis")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        });
    }

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsSharedTextOwners()
    {
        var source = await FeatureFixtureSource.CreateAsync("text-emphasis.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public Task EquivalentInheritedNativeMarksRetainBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = Read(zip, "word/document.xml");
            foreach (var mark in document.Descendants(W + "r").Elements(W + "rPr").Elements(W + "em").ToArray()) { mark.Remove(); }
            Write(zip, "word/document.xml", document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "emphasis"));
    });

    [Fact]
    public Task ChangingStoredCharactersFailsTheIndependentContentIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = Read(zip, "word/document.xml"); document.Descendants(W + "t").Single(t => t.Value == "漢字 ").Value = "漢語 "; Write(zip, "word/document.xml", document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

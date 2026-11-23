using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentHeadingTests
{
    internal const string Outline = """
        <text:outline-style style:name="O"><text:outline-level-style text:level="1" style:num-format="1" style:num-suffix="."/>
        <text:outline-level-style text:level="2" style:num-format="a" text:display-levels="2" text:start-value="2" style:num-suffix=")"/></text:outline-style>
        """;

    [Fact]
    public async Task AuthoredHeadingStructureNumberingKeepsAndNavigationMeetIntent()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "headings.odt.xml"), source);
            using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path =>
            {
                Assert.Empty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "headings"));
                using var zip = ZipFile.OpenRead(path);
                var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
                var first = paragraphs[0].Descendants(W + "rPr").First();
                Assert.Equal("224488", (string?)first.Element(W + "color")?.Attribute(W + "val"));
                Assert.Equal("32", (string?)first.Element(W + "sz")?.Attribute(W + "val"));
                Assert.Equal("1", (string?)first.Element(W + "b")?.Attribute(W + "val"));
                Assert.Contains(paragraphs[2].Descendants(W + "r"), run => Text(run) == "bold" && (string?)run.Element(W + "rPr")?.Element(W + "i")?.Attribute(W + "val") == "1");
            });
        }
        finally { File.Delete(source); }
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("text:outline-level=\" +009 \"", 9)]
    public async Task PlainHeadingsHaveNativeOutlineLevelsWithoutInventedFormatting(string attributes, int level)
    {
        using var input = Package("<text:h " + attributes + "> title <text:span> bold </text:span> tail </text:h>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            Assert.Equal(new(level, false, false), Assert.Single(DocumentOutline.Read(path)));
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal("title bold tail", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
            Assert.Null(zip.GetEntry("word/numbering.xml"));
        });
    }

    [Fact]
    public async Task AssignmentDefaultsDoNotChangeExistingParagraphsOrExplicitHeadingLevels()
    {
        using var input = Package("<text:p text:style-name=\"H\">ordinary</text:p><text:h text:style-name=\"H\" text:outline-level=\"2\">heading</text:h><text:h text:style-name=\"Clear\" text:outline-level=\"1\">clear</text:h>", "",
            "<office:styles><style:style style:name=\"H\" style:family=\"paragraph\" style:default-outline-level=\"4\"/><style:style style:name=\"Clear\" style:family=\"paragraph\" style:parent-style-name=\"H\" style:default-outline-level=\"\"/></office:styles>");
        await Inspect(await ConvertBytes(input), path =>
        {
            Assert.Equal(new[] { 0, 2, 1 }, DocumentOutline.Read(path).Select(p => p.Level));
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal(new[] { "3", "9" }, Read(zip, "word/styles.xml").Descendants(W + "style").Select(s => (string?)s.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val")));
        });
    }

    [Fact]
    public async Task SkippedAncestorsConsumeTheirInitialValueWithoutInventedParagraphs()
    {
        using var input = Package(H(2, "child", "") + H(1, "parent", "") + H(2, "child", ""), "", "<office:styles>" + Outline + "</office:styles>");
        await Inspect(await ConvertBytes(input), path => Assert.Equal(new[] { "1.b)", "2.", "2.b)" }, DocumentNumbering.Labels(path)));
    }

    [Theory]
    [InlineData("omitted", true)]
    [InlineData(" &#x9;1 ", true)]
    [InlineData("false", false)]
    [InlineData("view", false)]
    public async Task WriterOutlinePolicyDeterminesWhetherMissingAncestorsCount(string mode, bool legacy)
    {
        var body = H(2, "first child", "") + H(2, "second child", "") + H(1, "first parent", "") + H(2, "third child", "");
        using var input = Package(body, "", "<office:styles>" + Outline + "</office:styles>");
        var setting = mode == "omitted" ? DocumentSettingsTests.Item("SaveGlobalDocumentLinks", "boolean", "false")
            : DocumentSettingsTests.Item("UseOldNumbering", "boolean", mode);
        var groups = mode == "view"
            ? DocumentSettingsTests.Group("view-settings", DocumentSettingsTests.Item("InBrowseMode", "boolean", "false"))
            : DocumentSettingsTests.Group("configuration-settings", setting);
        DocumentSettingsTests.AddSettings(input, groups);

        await Inspect(await ConvertBytes(input), path =>
        {
            Assert.Equal(legacy ? ["0.b)", "0.c)", "1.", "1.b)"] : new[] { "1.b)", "1.c)", "2.", "2.b)" },
                DocumentNumbering.Labels(path));
            Assert.Equal(new[] { 2, 2, 1, 2 }, DocumentOutline.Read(path).Select(heading => heading.Level));
        });
    }

    [Theory]
    [InlineData(4, 7, "III.f.2)", "IV)", "IV.f.2)", "IV.g)")]
    [InlineData(1, 1, "0.0.2)", "I)", "I.0.2)", "I.a)")]
    public async Task LegacyAncestorTextUsesTheNumberFormatAndStartWithoutCounting(int root, int middle,
        string initial, string firstRoot, string skipped, string firstMiddle)
    {
        var outline = $"""
            <text:outline-style style:name="O">
              <text:outline-level-style text:level="1" style:num-format="I" text:start-value="{root}" style:num-suffix=")"/>
              <text:outline-level-style text:level="2" style:num-format="a" text:start-value="{middle}" text:display-levels="2" style:num-suffix=")"/>
              <text:outline-level-style text:level="3" style:num-format="1" text:start-value="2" text:display-levels="3" style:num-suffix=")"/>
            </text:outline-style>
            """;
        using var input = Package(H(3, "initial", "") + H(1, "root", "") + H(3, "skipped", "") + H(2, "middle", ""), "",
            "<office:styles>" + outline + "</office:styles>");
        DocumentSettingsTests.AddSettings(input,
            DocumentSettingsTests.Group("configuration-settings", DocumentSettingsTests.Item("UseOldNumbering", "boolean", "true")));

        await Inspect(await ConvertBytes(input), path =>
        {
            Assert.Equal(new[] { initial, firstRoot, skipped, firstMiddle }, DocumentNumbering.Labels(path));
            using var package = ZipFile.OpenRead(path);
            Assert.Null(package.GetEntry("word/settings.xml"));
        });
    }

    [Fact]
    public async Task HeadingListStyleFormatsShareCountersAndEmptyOverrideReturnsToOutline()
    {
        const string custom = "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"A\" style:num-suffix=\")\"/></text:list-style><style:style style:name=\"C\" style:family=\"paragraph\" style:list-style-name=\"N\"/><style:style style:name=\"Empty\" style:family=\"paragraph\" style:parent-style-name=\"C\" style:list-style-name=\"\"/>";
        using var input = Package(H(1, "one", "") + H(1, "custom", "text:style-name=\"C\"") + H(1, "two", "text:style-name=\"Empty\"") + H(1, "custom-next", "text:style-name=\"C\""), "", "<office:styles>" + Outline + custom + "</office:styles>");
        await Inspect(await ConvertBytes(input), path => Assert.Equal(new[] { "1.", "B)", "3.", "D)" }, DocumentNumbering.Labels(path)));
    }

    [Fact]
    public async Task RestartEnablementHeaderSuppressionAndSparseLevelsPreserveCounters()
    {
        using var input = Package(H(1, "one", "") + H(1, "inactive", "text:start-value=\"7\"") + H(1, "header", "text:is-list-header=\"true\"")
            + H(1, "restart", "text:restart-numbering=\"true\" text:start-value=\"5\"") + H(2, "child", "") + H(3, "sparse", "")
            + H(1, "default-restart", "text:restart-numbering=\"true\"") + H(1, "next", ""), "", "<office:styles>" + Outline + "</office:styles>");
        await Inspect(await ConvertBytes(input), path => Assert.Equal(new string?[] { "1.", "2.", null, "5.", "5.b)", null, "0.", "1." }, DocumentNumbering.Labels(path)));
    }

    [Theory]
    [InlineData("text:outline-level=\"0\"", ConversionFailure.InvalidInput)]
    [InlineData("text:outline-level=\"10\"", ConversionFailure.UnsupportedInput)]
    [InlineData("text:outline-level=\"x\"", ConversionFailure.InvalidInput)]
    [InlineData("text:restart-numbering=\"yes\"", ConversionFailure.InvalidInput)]
    [InlineData("text:is-list-header=\"yes\"", ConversionFailure.InvalidInput)]
    [InlineData("text:start-value=\"-1\"", ConversionFailure.InvalidInput)]
    [InlineData("text:start-value=\"2147483648\"", ConversionFailure.UnsupportedInput)]
    public async Task InvalidOrUnrepresentableHeadingAttributesFailWithCleanup(string attributes, ConversionFailure failure)
    {
        using var input = Package("<text:h " + attributes + ">text</text:h>", "", "");
        await TextDocumentTableEdgeTests.Reject(input, failure);
    }

    [Theory]
    [InlineData("<text:outline-style style:name=\"Second\"/>", "", ConversionFailure.InvalidInput)]
    [InlineData("<text:outline-style style:name=\"Bad\"><text:outline-level-style text:level=\"10\" style:num-format=\"1\"/></text:outline-style>", "", ConversionFailure.UnsupportedContent)]
    [InlineData("<style:style style:name=\"Bad\" style:family=\"paragraph\" style:default-outline-level=\"10\"/>", "", ConversionFailure.UnsupportedInput)]
    [InlineData("", "<text:outline-style style:name=\"O\"/>", ConversionFailure.InvalidInput)]
    [InlineData("<style:style style:name=\"Bad\" style:family=\"paragraph\"><style:paragraph-properties fo:keep-with-next=\"maybe\"/></style:style>", "", ConversionFailure.InvalidInput)]
    public async Task InvalidOutlineContainersLevelsAndKeepPropertiesFail(string named, string automatic, ConversionFailure failure)
    {
        using var input = Package(H(1, "title", ""), automatic, "<office:styles>" + Outline + named + "</office:styles>");
        await TextDocumentTableEdgeTests.Reject(input, failure);
    }

    [Fact]
    public async Task HeadingCounterOverflowIsAFormatLimit()
    {
        using var input = Package(H(1, "last", "text:restart-numbering=\"true\" text:start-value=\"2147483647\"") + H(1, "overflow", ""), "", "<office:styles>" + Outline + "</office:styles>");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedInput);
    }

    [Fact]
    public async Task ImplicitListsCanDiscoverTheirStyleFromALaterHeading()
    {
        using var input = Package("<text:list><text:list-item>" + H(1, "before", "") + "</text:list-item><text:list-item>" + H(2, "after", "text:style-name=\"P\"") + "</text:list-item></text:list>",
            TextDocumentListTests.Numbers + "<style:style style:name=\"P\" style:family=\"paragraph\" style:list-style-name=\"N\"/>", "");
        await Inspect(await ConvertBytes(input), path => Assert.Equal(new[] { "1.", "2." }, DocumentNumbering.Labels(path)));
    }

    [Fact]
    public async Task HeadingRestartsInsideListHeadersRequireLossPermissionAndKeepText()
    {
        using var input = Package("<text:list text:style-name=\"N\"><text:list-header>" + H(1, "keep", "text:restart-numbering=\"true\"") + "</text:list-header></text:list>", TextDocumentListTests.Numbers, "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path =>
        {
            Assert.Equal(1, Assert.Single(DocumentOutline.Read(path)).Level);
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal("keep", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        });
    }

    [Fact]
    public async Task HeadingSuppressionAndRestartsAffectOnlyTheirEnclosingListCounters()
    {
        const string style = "<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"A\" style:num-suffix=\")\"/></text:list-style>";
        using var input = Package(H(1, "one", "") + "<text:list text:style-name=\"N\"><text:list-item>" + H(2, "hidden", "text:is-list-header=\"true\"")
            + "</text:list-item><text:list-item><text:p>first</text:p></text:list-item><text:list-item>" + H(2, "restart", "text:restart-numbering=\"true\" text:start-value=\"5\"")
            + "</text:list-item><text:list-item>" + H(1, "inactive", "text:start-value=\"9\"") + "</text:list-item></text:list>" + H(1, "two", ""), style, "<office:styles>" + Outline + "</office:styles>");
        await Inspect(await ConvertBytes(input), path => Assert.Equal(new string?[] { "1.", null, "A)", "E)", "F)", "2." }, DocumentNumbering.Labels(path)));
    }

    [Fact]
    public async Task FirstPageAndInlinePicturesUseTheSameHeadingParagraphPath()
    {
        const string page = "<draw:frame text:anchor-type=\"page\" text:anchor-page-number=\"1\" svg:width=\"20pt\" svg:height=\"12pt\"><draw:image xlink:href=\"Pictures/image.png\"/></draw:frame>";
        using var input = TextDocumentImageTests.ImagePackage(page + H(2, "picture " + TextDocumentImageTests.Frame("svg:width=\"30pt\" svg:height=\"18pt\""), ""), TextDocumentImageTests.InlineStyle, "", TextDocumentImageTests.Png, "image/png");
        await Inspect(await ConvertBytes(input), path =>
        {
            Assert.Equal(2, Assert.Single(DocumentOutline.Read(path)).Level);
            var pictures = DocumentPictures.Read(path);
            Assert.Empty(pictures.Errors); Assert.Equal(2, pictures.Placements.Count);
            Assert.All(pictures.Placements, picture => Assert.Equal(0, picture.Paragraph));
            Assert.False(pictures.Placements[0].Inline); Assert.True(pictures.Placements[1].Inline);
        });
    }

    [Fact]
    public async Task IndependentReadersResolveStyleBoundOutlineAndNumbering()
    {
        using var input = Package(H(1, "one", "text:style-name=\"H\"") + H(1, "two", "text:style-name=\"H\""), "",
            "<office:styles>" + Outline + "<style:style style:name=\"H\" style:family=\"paragraph\" style:default-outline-level=\"1\"/></office:styles>");
        using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var document = Read(zip, "word/document.xml"); var styles = Read(zip, "word/styles.xml");
            var paragraphs = document.Descendants(W + "pPr").ToArray();
            styles.Descendants(W + "style").Single().Element(W + "pPr")?.AddFirst(new XElement(paragraphs[0].Element(W + "numPr") ?? throw new InvalidDataException()));
            foreach (var properties in paragraphs) { properties.Element(W + "numPr")?.Remove(); properties.Element(W + "outlineLvl")?.Remove(); }
            Write("word/document.xml", document); Write("word/styles.xml", styles);
            void Write(string name, XDocument xml) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); xml.Save(stream); }
        }
        await Inspect(bytes.ToArray(), path =>
        {
            Assert.Equal(new[] { "1.", "2." }, DocumentNumbering.Labels(path));
            Assert.Equal(new[] { 1, 1 }, DocumentOutline.Read(path).Select(p => p.Level));
        });
    }

    [Theory]
    [InlineData("outline")]
    [InlineData("keep")]
    [InlineData("label")]
    [InlineData("text")]
    public async Task SchemaValidStructureAndLabelChangesFailIndependentIntent(string mutation)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "headings.odt.xml"), source);
            using var input = File.OpenRead(source);
            using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
            {
                var name = mutation == "label" ? "word/numbering.xml" : "word/document.xml";
                var document = Read(zip, name);
                if (mutation == "outline") { document.Descendants(W + "outlineLvl").First().SetAttributeValue(W + "val", "1"); }
                else if (mutation == "keep") { document.Descendants(W + "keepNext").First().SetAttributeValue(W + "val", "0"); }
                else if (mutation == "text") { document.Descendants(W + "t").First().Value = "changed"; }
                else { document.Descendants(W + "lvlText").First().SetAttributeValue(W + "val", "%1)"); }
                zip.GetEntry(name)?.Delete();
                using var stream = zip.CreateEntry(name).Open(); document.Save(stream);
            }
            await Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "headings")));
        }
        finally { File.Delete(source); }
    }

    internal static string H(int level, string text, string attributes) => "<text:h text:outline-level=\"" + level + "\" " + attributes + ">" + text + "</text:h>";
    internal static async Task Inspect(byte[] bytes, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); inspect(path); }
        finally { File.Delete(path); }
    }
}

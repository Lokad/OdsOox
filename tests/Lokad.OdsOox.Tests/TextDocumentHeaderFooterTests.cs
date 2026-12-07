using System.IO.Compression;
using System.Xml.Linq;
using System.Text.Json;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeadingTests;
using static Lokad.OdsOox.Tests.TextDocumentPageTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentHeaderFooterTests
{
    [Fact]
    public async Task AuthoredHeaderFooterStoriesMatchIndependentIntent()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "headers.odt.xml"), source);
            using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path => Assert.Empty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "headers")));
        }
        finally { File.Delete(source); }
    }

    internal const string Layout = """
        <style:page-layout style:name="Page"><style:page-layout-properties fo:page-width="6in" fo:page-height="8in" fo:margin="0.5in"/>
        <style:header-style><style:header-footer-properties fo:min-height="0.3in" fo:margin-bottom="0.1in" style:dynamic-spacing="false"/></style:header-style>
        <style:footer-style><style:header-footer-properties fo:min-height="0.2in" fo:margin-top="0.1in" style:dynamic-spacing="false"/></style:footer-style></style:page-layout>
        """;
    internal static string Styles(string headers, string automatic, string masters)
        => "<office:automatic-styles>" + Layout + automatic + "</office:automatic-styles><office:master-styles><style:master-page style:name=\"A\" style:page-layout-name=\"Page\">" + headers + "</style:master-page>" + masters + "</office:master-styles>";
    internal static string BodyStyles => "<style:style style:name=\"A\" style:family=\"paragraph\" style:master-page-name=\"A\"/><style:style style:name=\"B\" style:family=\"paragraph\" style:master-page-name=\"B\"/>";

    [Fact]
    public async Task NativeHeaderFooterPartsPreserveSourceTextAndBodyOffsets()
    {
        using var input = Package("<text:p text:style-name=\"A\">body</text:p>", BodyStyles, Styles("<style:header><text:p>header</text:p></style:header><style:footer><text:p>footer</text:p></style:footer>", "", ""));
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal("header", string.Concat(Read(zip, "word/header1.xml").Descendants(W + "t").Select(t => t.Value)));
            Assert.Equal("footer", string.Concat(Read(zip, "word/footer2.xml").Descendants(W + "t").Select(t => t.Value)));
            var section = Read(zip, "word/document.xml").Descendants(W + "sectPr").Single();
            Assert.Equal("1152", (string?)section.Element(W + "pgMar")?.Attribute(W + "top"));
            Assert.Equal("1008", (string?)section.Element(W + "pgMar")?.Attribute(W + "bottom"));
            Assert.Equal("720", (string?)section.Element(W + "pgMar")?.Attribute(W + "header"));
            Assert.Equal(3, section.Elements(W + "headerReference").Count());
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task APlainNamedMinimumFollowsItsStyleOnlyInAnOrdinaryAutomaticFooter(bool automaticHeight)
        => VerifyPlainNamedMinimum(automaticHeight, separateGap: false, footer: true);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public Task APlainNamedMinimumFollowsItsStyleOnlyInAnOrdinaryAutomaticHeader(bool automaticHeight, bool separateGap)
        => VerifyPlainNamedMinimum(automaticHeight, separateGap, footer: false);

    private static async Task VerifyPlainNamedMinimum(bool automaticHeight, bool separateGap, bool footer)
    {
        const string named = """
            <office:styles>
              <style:style style:name="Root" style:family="paragraph">
                <style:paragraph-properties style:line-height-at-least="18pt"/>
              </style:style>
              <style:style style:name="Mid" style:family="paragraph" style:parent-style-name="Root"/>
              <style:style style:name="Leaf" style:family="paragraph" style:parent-style-name="Mid"/>
              <style:style style:name="Equal" style:family="paragraph" style:parent-style-name="Mid">
                <style:paragraph-properties style:line-height-at-least="18pt"/>
              </style:style>
            </office:styles>
            """;
        const string paragraphs = """
              <text:p text:style-name="Leaf">ordinary story paragraph</text:p>
              <text:p text:style-name="Equal">authored equal minimum</text:p>
              <text:p text:style-name="Direct">local minimum</text:p>
              <table:table><table:table-column/><table:table-row><table:table-cell>
                <text:p text:style-name="Leaf">nested cell</text:p>
              </table:table-cell></table:table-row></table:table>
            """;
        const string neighbor = "<text:p text:style-name=\"Leaf\">neighbor story paragraph</text:p>";
        var stories = $"<style:header>{(footer ? neighbor : paragraphs)}</style:header>"
            + $"<style:footer>{(footer ? paragraphs : neighbor)}</style:footer>";
        const string automatic = """
            <style:style style:name="Direct" style:family="paragraph" style:parent-style-name="Leaf">
              <style:paragraph-properties style:line-height-at-least="26pt"/>
            </style:style>
            """;
        var layout = Styles(stories, automatic, "")
            .Replace("style:name=\"A\"", "style:name=\"Standard\"", StringComparison.Ordinal);
        if (!separateGap)
        {
            var margin = footer ? "margin-top" : "margin-bottom";
            layout = layout.Replace($"fo:{margin}=\"0.1in\"", $"fo:{margin}=\"0in\"", StringComparison.Ordinal);
        }
        if (!automaticHeight)
        {
            var size = footer ? "0.2in" : "0.3in";
            layout = layout.Replace($"fo:min-height=\"{size}\"", $"svg:height=\"{size}\"", StringComparison.Ordinal);
        }
        using var input = Package("<text:p text:style-name=\"Leaf\">body</text:p>", "", named + layout);
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var story = Read(zip, footer ? "word/footer2.xml" : "word/header1.xml");
            var otherStory = Read(zip, footer ? "word/header1.xml" : "word/footer2.xml");
            var section = Assert.Single(document.Descendants(W + "sectPr"));
            var referenceName = footer ? "footerReference" : "headerReference";
            var primary = Assert.Single(section.Elements(W + referenceName), reference => (string?)reference.Attribute(W + "type") == "default");
            Assert.Equal(footer ? "s2" : "s1", (string?)primary.Attribute(XName.Get("id", DocxRelationships)));
            AssertFloor(At(document, "body"), null);
            AssertFloor(At(otherStory, "neighbor story paragraph"), "360");
            var ordinary = At(story, "ordinary story paragraph");
            AssertFloor(ordinary, automaticHeight && !separateGap ? null : "360");
            AssertFloor(At(story, "authored equal minimum"), "360");
            AssertFloor(At(story, "local minimum"), "520");
            AssertFloor(At(story, "nested cell"), "360");
            Assert.Equal(2, At(story, "nested cell").Ancestors(W + "tbl").Count());
            var wrapper = Assert.Single(Assert.IsType<XElement>(story.Root).Elements(W + "tbl"));
            Assert.Equal(separateGap ? 2 : 1, wrapper.Elements(W + "tr").Count());
            var height = Assert.Single(ordinary.Ancestors(W + "tr")).Element(W + "trPr")?.Element(W + "trHeight");
            Assert.Equal(automaticHeight ? "atLeast" : "exact", (string?)height?.Attribute(W + "hRule"));
        });

        static XElement At(XDocument story, string text) => Assert.Single(story.Descendants(W + "p"), p => Text(p) == text);
        static void AssertFloor(XElement paragraph, string? line)
        {
            var spacing = paragraph.Element(W + "pPr")?.Element(W + "spacing");
            Assert.Equal(line, (string?)spacing?.Attribute(W + "line"));
            Assert.Equal(line is null ? null : "atLeast", (string?)spacing?.Attribute(W + "lineRule"));
        }
    }

    [Fact]
    public async Task ContinuousColumnSectionsKeepInheritedHeaderFooterBindings()
    {
        using var input = Package("<text:p text:style-name=\"A\">before</text:p><text:section text:name=\"s\" text:style-name=\"Columns\"><text:p>columns</text:p></text:section><text:p>after</text:p>",
            BodyStyles + "<style:style style:name=\"Columns\" style:family=\"section\"><style:section-properties><style:columns fo:column-count=\"2\"/></style:section-properties></style:style>",
            Styles("<style:header><text:p>normal</text:p></style:header><style:header-first><text:p>first</text:p></style:header-first>", "", ""));
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var sections = Read(zip, "word/document.xml").Descendants(W + "sectPr").ToArray();
            Assert.Equal("1", (string?)sections[0].Element(W + "titlePg")?.Attribute(W + "val"));
            Assert.All(sections.Skip(1), section =>
            {
                Assert.Empty(section.Elements(W + "headerReference")); Assert.Empty(section.Elements(W + "footerReference")); Assert.Null(section.Element(W + "titlePg"));
            });
        });
    }

    [Fact]
    public async Task HeaderHeadingCountersRemainSeparateFromBodyCounters()
    {
        using var input = Package(H(1, "one", "text:style-name=\"A\"") + H(1, "two", "text:style-name=\"A\""), BodyStyles,
            "<office:styles>" + Outline + "</office:styles>" + Styles("<style:header>" + H(1, "header", "") + "</style:header>", "", ""));
        await Inspect(await ConvertBytes(input), path =>
        {
            Assert.Equal(new[] { "1.", "2." }, DocumentNumbering.Labels(path));
            Assert.Equal(new[] { "1." }, DocumentNumbering.Labels(path, "word/header1.xml").Where(label => label is not null));
        });
    }

    [Fact]
    public async Task LossyHeaderFormattingRetainsContentAndReportsItsSourcePart()
    {
        var named = Styles("<style:header><text:p>retained</text:p></style:header>", "", "").Replace("fo:min-height=\"0.3in\"", "fo:min-height=\"0.3in\" fo:background-color=\"#FF0000\"", StringComparison.Ordinal);
        using var input = Package("<text:p text:style-name=\"A\">body</text:p>", BodyStyles, named);
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, d => d.Part == "styles.xml" && d.Severity == ConversionDiagnosticSeverity.Warning); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path => { using var zip = ZipFile.OpenRead(path); Assert.Contains(Read(zip, "word/header1.xml").Descendants(W + "t"), t => t.Value == "retained"); });
    }

    [Fact]
    public async Task AbsentHeadersOnALaterMasterExplicitlyClearInheritedWordParts()
    {
        using var input = Package("<text:p text:style-name=\"A\">one</text:p><text:p text:style-name=\"B\">two</text:p>", BodyStyles, Styles("<style:header><text:p>header</text:p></style:header>", "", "<style:master-page style:name=\"B\" style:page-layout-name=\"Page\"/>"));
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); XNamespace r = DocxRelationships;
            var sections = Read(zip, "word/document.xml").Descendants(W + "sectPr").ToArray();
            Assert.Equal("s1", (string?)sections[0].Elements(W + "headerReference").First().Attribute(r + "id"));
            Assert.All(sections[1].Elements(W + "headerReference"), h => Assert.Equal("header0", (string?)h.Attribute(r + "id")));
            Assert.Equal("720", (string?)sections[1].Element(W + "pgMar")?.Attribute(W + "top"));
        });
    }

    [Fact]
    public async Task FirstPageVariantsDoNotRestartOnRepeatedAssignmentsOfTheSameMaster()
    {
        using var input = Package("<text:p text:style-name=\"A\">one</text:p><text:p text:style-name=\"A\">two</text:p><text:p text:style-name=\"B\">other</text:p><text:p text:style-name=\"A\">new first</text:p>", BodyStyles, Styles("<style:header><text:p>normal</text:p></style:header><style:header-first><text:p>first</text:p></style:header-first><style:header-left><text:p>even</text:p></style:header-left>", "", "<style:master-page style:name=\"B\" style:page-layout-name=\"Page\"/>"));
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal(new[] { "1", "0", "0", "1" }, Read(zip, "word/document.xml").Descendants(W + "titlePg").Select(t => (string?)t.Attribute(W + "val")));
            Assert.Single(Read(zip, "word/settings.xml").Descendants(W + "evenAndOddHeaders"));
        });
    }

    [Fact]
    public async Task AutomaticTextStylesStayInTheirDeclaringPart()
    {
        const string content = "<style:style style:name=\"Same\" style:family=\"paragraph\"><style:text-properties fo:color=\"#FF0000\"/></style:style>";
        const string automatic = "<style:style style:name=\"Same\" style:family=\"paragraph\"><style:text-properties fo:color=\"#0000FF\" fo:font-weight=\"bold\"/></style:style>";
        using var input = Package("<text:p text:style-name=\"A\">start</text:p><text:p text:style-name=\"Same\">body</text:p>", BodyStyles + content, Styles("<style:header><text:p text:style-name=\"Same\">header</text:p></style:header>", automatic, ""));
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Contains(Read(zip, "word/header1.xml").Descendants(W + "color"), c => (string?)c.Attribute(W + "val") == "0000FF");
            Assert.DoesNotContain(Read(zip, "word/header1.xml").Descendants(W + "color"), c => (string?)c.Attribute(W + "val") == "FF0000");
            Assert.Contains(Read(zip, "word/document.xml").Descendants(W + "color"), c => (string?)c.Attribute(W + "val") == "FF0000");
        });
    }

    [Fact]
    public async Task ExternalLinksBelongToTheReferencingHeaderOrFooterPart()
    {
        using var input = Package("<text:p text:style-name=\"A\"><text:a xlink:href=\"https://example.invalid/body\">body</text:a></text:p>", BodyStyles, Styles("<style:header><text:p><text:a xlink:href=\"https://example.invalid/header\">header</text:a></text:p></style:header><style:footer><text:p><text:a xlink:href=\"https://example.invalid/footer\">footer</text:a></text:p></style:footer>", "", ""));
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var (part, target) in new[] { ("document", "body"), ("header1", "header"), ("footer2", "footer") })
            {
                Assert.Equal("https://example.invalid/" + target, (string?)Read(zip, "word/_rels/" + part + ".xml.rels").Root?.Elements().Single(e => (string?)e.Attribute("Type") == DocxRelationships + "/hyperlink").Attribute("Target"));
            }
        });
    }

    [Fact]
    public async Task HeaderLayoutPropertiesInheritIndividuallyFromTheDefaultPageLayout()
    {
        const string defaults = "<office:styles><style:default-page-layout><style:header-style><style:header-footer-properties fo:margin-bottom=\"0.1in\"/></style:header-style></style:default-page-layout></office:styles>";
        var named = Styles("<style:header><text:p>header</text:p></style:header>", "", "").Replace(" fo:margin-bottom=\"0.1in\"", "", StringComparison.Ordinal);
        using var input = Package("<text:p text:style-name=\"A\">body</text:p>", BodyStyles, defaults + named);
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal(new[] { "288", "144" }, Read(zip, "word/header1.xml").Descendants(W + "trHeight").Select(h => (string?)h.Attribute(W + "val")));
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FixedMinimumAndDynamicHeaderGeometryUseDistinctNativeControls(bool fixedHeight, bool dynamic)
    {
        var named = Styles("<style:header><text:p>header</text:p></style:header>", "", "");
        if (fixedHeight) { named = named.Replace("fo:min-height=\"0.3in\"", "svg:height=\"0.3in\"", StringComparison.Ordinal); }
        if (dynamic) { named = named.Replace("style:dynamic-spacing=\"false\"", "style:dynamic-spacing=\"true\"", StringComparison.Ordinal); }
        using var input = Package("<text:p text:style-name=\"A\">body</text:p>", BodyStyles, named);
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var rows = Read(zip, "word/header1.xml").Descendants(W + "tr").ToArray();
            Assert.Equal(dynamic ? 1 : 2, rows.Length);
            Assert.Equal("288", (string?)rows[0].Element(W + "trPr")?.Element(W + "trHeight")?.Attribute(W + "val"));
            Assert.Equal(fixedHeight ? "exact" : "atLeast", (string?)rows[0].Element(W + "trPr")?.Element(W + "trHeight")?.Attribute(W + "hRule"));
        });
    }

    [Theory]
    [InlineData("header")]
    [InlineData("footer")]
    public async Task DisabledVariantsRetainCachedTextWithoutDisplayingIt(string kind)
    {
        using var input = Package("<text:p text:style-name=\"A\">body</text:p>", BodyStyles, Styles("<style:" + kind + " style:display=\"false\"><text:p>cached</text:p></style:" + kind + ">", "", ""));
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); XNamespace r = DocxRelationships;
            Assert.Contains(Read(zip, "word/" + kind + "1.xml").Descendants(W + "t"), t => t.Value == "cached");
            Assert.All(Read(zip, "word/document.xml").Descendants(W + kind + "Reference"), h => Assert.Equal(kind + "0", (string?)h.Attribute(r + "id")));
        });
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("unclosedRange")]
    [InlineData("wrongScope")]
    public async Task MalformedStoryMetadataAndReferencesFailWithCleanup(string condition)
    {
        var header = condition switch
        {
            "duplicate" => "<style:header/><style:header/>",
            "unclosedRange" => "<style:header><text:p><text:bookmark-start text:name=\"open\"/>header</text:p></style:header><style:footer><text:p><text:bookmark-end text:name=\"open\"/>footer</text:p></style:footer>",
            _ => "<style:header><text:p text:style-name=\"OnlyBody\">header</text:p></style:header>"
        };
        using var input = Package("<text:p text:style-name=\"A\">body</text:p>", BodyStyles + "<style:style style:name=\"OnlyBody\" style:family=\"paragraph\"/>", Styles(header, "", ""));
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("text")]
    [InlineData("variant")]
    [InlineData("counter")]
    [InlineData("link")]
    [InlineData("image")]
    [InlineData("table")]
    [InlineData("activation")]
    public async Task ValidSchemaStoryMutationsFailIndependentIntent(string mutation)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "headers.odt.xml"), source);
            using var input = File.OpenRead(source); using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
            {
                var name = mutation switch { "variant" => "word/document.xml", "counter" => "word/numbering.xml", "link" => "word/_rels/header1.xml.rels", "image" => "word/media/image0.png", "table" => "word/footer4.xml", "activation" => "word/settings.xml", _ => "word/header1.xml" };
                if (mutation == "image")
                {
                    zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open();
                    stream.Write(File.ReadAllBytes(Path.Combine(fixtures, "features", "images.odt.parts", "Pictures", "unused.png")));
                }
                else
                {
                    var document = Read(zip, name);
                    if (mutation == "text") { document.Descendants(W + "t").First().Value = "changed"; }
                    else if (mutation == "variant") { document.Descendants(W + "headerReference").First().SetAttributeValue(XName.Get("id", DocxRelationships), "s2"); }
                    else if (mutation == "counter") { document.Descendants(W + "lvlText").First().SetAttributeValue(W + "val", "%1."); }
                    else if (mutation == "table") { document.Descendants(W + "tbl").Single(t => (string?)t.Element(W + "tblPr")?.Element(W + "tblCaption")?.Attribute(W + "val") == "Footer table").Element(W + "tblPr")?.Element(W + "tblW")?.SetAttributeValue(W + "w", "2880"); }
                    else if (mutation == "activation") { document.Descendants(W + "evenAndOddHeaders").Single().SetAttributeValue(W + "val", "0"); }
                    else { document.Root?.Elements().Single(e => (string?)e.Attribute("Type") == DocxRelationships + "/hyperlink").SetAttributeValue("Target", "https://example.invalid/changed"); }
                    zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream);
                }
            }
            await Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "headers")));
        }
        finally { File.Delete(source); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrdinaryEmptySourceParagraphsRemainDistinctFromExplicitLayoutCarriers(bool remove)
    {
        using var input = Package("<text:p text:style-name=\"A\">body</text:p>", BodyStyles, Styles("<style:header><text:p>before</text:p><text:p/><text:p>after</text:p></style:header>", "", ""));
        using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
        if (remove)
        {
            using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true); var header = Read(zip, "word/header1.xml");
            header.Descendants(W + "p").Single(p => !p.Descendants(W + "t").Any() && p.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line") is null).Remove();
            zip.GetEntry("word/header1.xml")?.Delete(); using var stream = zip.CreateEntry("word/header1.xml").Open(); header.Save(stream);
        }
        using var intent = JsonDocument.Parse("""
            {"headerFooterParts":[{"key":"h","footer":false,"paragraphs":["before","","after"]},{"key":"f","footer":true,"paragraphs":[""]}],
             "headerFooterSections":[{"endParagraph":0,"firstPage":false,"header":["h","h","h"],"footer":["f","f","f"]}]}
            """);
        await Inspect(bytes.ToArray(), path => Assert.Equal(remove, HeaderFooterExpectations.Check(path, intent.RootElement).Count != 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WriterHeaderTabsStayOnTheNamedOwnerWithoutACompetingChild(bool childOfHeader) =>
        AssertWriterStoryTabOwnershipAsync("header", "Header", "bottom", childOfHeader);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WriterFooterTabsStayOnTheNamedOwnerWithoutACompetingChild(bool childOfFooter) =>
        AssertWriterStoryTabOwnershipAsync("footer", "Footer", "top", childOfFooter);

    private static async Task AssertWriterStoryTabOwnershipAsync(string story, string owner, string gapSide, bool competingChild)
    {
        var directParent = competingChild ? owner : "Standard";
        using var source = Package("<text:p>body</text:p>", "",
            $$"""
            <office:styles>
              <style:style style:name="Standard" style:family="paragraph"/>
              <style:style style:name="Header_20_and_20_Footer" style:display-name="Header and Footer"
                           style:family="paragraph" style:parent-style-name="Standard"/>
              <style:style style:name="{{owner}}" style:family="paragraph" style:parent-style-name="Header_20_and_20_Footer">
                <style:paragraph-properties><style:tab-stops>
                  <style:tab-stop style:position="2in" style:type="center"/>
                  <style:tab-stop style:position="4in" style:type="right"/>
                </style:tab-stops></style:paragraph-properties>
              </style:style>
            </office:styles>
            <office:automatic-styles>
              <style:page-layout style:name="Page">
                <style:page-layout-properties fo:page-width="8in" fo:page-height="10in" fo:margin="1in"/>
                <style:{{story}}-style>
                  <style:header-footer-properties fo:min-height="0.2in" fo:margin-{{gapSide}}="0in"/>
                </style:{{story}}-style>
              </style:page-layout>
              <style:style style:name="P1" style:family="paragraph" style:parent-style-name="{{directParent}}">
                <style:paragraph-properties><style:tab-stops>
                  <style:tab-stop style:position="1in" style:type="center"/>
                  <style:tab-stop style:position="3in" style:type="right"/>
                </style:tab-stops></style:paragraph-properties>
              </style:style>
            </office:automatic-styles>
            <office:master-styles>
              <style:master-page style:name="Standard" style:page-layout-name="Page">
                <style:{{story}}>
                  <text:p text:style-name="{{owner}}">owner<text:tab/>center<text:tab/>right</text:p>
                  <text:p text:style-name="P1">local<text:tab/>center<text:tab/>right</text:p>
                </style:{{story}}>
              </style:master-page>
            </office:master-styles>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var converted = Read(zip, $"word/{story}1.xml");
        var named = Assert.Single(converted.Descendants(W + "p"), p => Text(p).StartsWith("owner", StringComparison.Ordinal));
        var direct = Assert.Single(converted.Descendants(W + "p"), p => Text(p).StartsWith("local", StringComparison.Ordinal));
        var namedProperties = Assert.IsType<XElement>(named.Element(W + "pPr"));
        var styleId = (string?)namedProperties.Element(W + "pStyle")?.Attribute(W + "val");
        var styles = Read(zip, "word/styles.xml");
        var style = Assert.Single(styles.Descendants(W + "style"), p => (string?)p.Attribute(W + "styleId") == styleId);
        Assert.Equal(["center", "right"], Tabs(style));
        Assert.Equal(competingChild ? ["center", "right"] : [], Tabs(named));
        Assert.Equal(["center", "right"], Tabs(direct));

        static string[] Tabs(XElement p) => p.Element(W + "pPr")?.Element(W + "tabs")?.Elements(W + "tab")
            .Select(t => (string?)t.Attribute(W + "val") ?? "").ToArray() ?? [];
    }

    private const string DocxRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
}

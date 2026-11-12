using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentHyperlinkTests
{
    [Theory]
    [InlineData("https://example.invalid/a%20b?q=1&b=2#section", "https://example.invalid/a%20b?q=1&b=2#section")]
    [InlineData("mailto:info@example.invalid?subject=One%20two", "mailto:info@example.invalid?subject=One%20two")]
    [InlineData("../manuals/guide%20fr.pdf#page=2", "./manuals/guide%20fr.pdf#page=2")]
    [InlineData("../../manuals/guide.pdf#page=2", "./../manuals/guide.pdf#page=2")]
    [InlineData("./../../guide.pdf", "./../guide.pdf")]
    [InlineData("/manuals/guide.pdf", "/manuals/guide.pdf")]
    [InlineData("//example.invalid/guide.pdf", "//example.invalid/guide.pdf")]
    [InlineData("https://example.invalid/路径/_x0041_?q=%2f", "https://example.invalid/路径/_x0041_?q=%2f")]
    public async Task ExternalTargetsResolveTheOdfPackageBaseAndRetainLinkedRuns(string href, string expected)
    {
        using var input = Package("<text:p>before " + Link(href, "Guide <text:span text:style-name=\"B\">bold</text:span><text:tab/>end", "Tip 🧮") + " after</text:p>", Bold, "");
        var bytes = await ConvertBytes(input);
        await Inspect(bytes, path =>
        {
            var navigation = DocumentNavigation.Read(path);
            Assert.Empty(navigation.Errors);
            var link = Assert.Single(navigation.Links);
            Assert.Equal(new DocumentHyperlink(new(0, 7), 14, expected, null, "Tip 🧮", null), link);
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal("before Guide bold\tend after", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
            var bold = Read(zip, "word/document.xml").Descendants(W + "r").Single(run => Text(run) == "bold");
            Assert.Equal("1", (string?)bold.Element(W + "rPr")?.Element(W + "b")?.Attribute(W + "val"));
        });
    }

    [Fact]
    public async Task ForwardLinksPointRangesCrossParagraphsAndOverlapsKeepTheirBoundaries()
    {
        using var input = Package("""
            <text:p><text:a xlink:href="#Later">forward</text:a><text:bookmark-start text:name="A"/>a<text:bookmark-start text:name="B"/>b</text:p>
            <text:p>c<text:bookmark-end text:name="A"/>d<text:bookmark-end text:name="B"/><text:bookmark text:name="Later"/>e</text:p>
            """, "", "");
        var bytes = await ConvertBytes(input);
        await Inspect(bytes, path =>
        {
            var navigation = DocumentNavigation.Read(path);
            Assert.Empty(navigation.Errors);
            Assert.Contains(new BookmarkRange("A", new(0, 7), new(1, 1)), navigation.Bookmarks);
            Assert.Contains(new BookmarkRange("B", new(0, 8), new(1, 2)), navigation.Bookmarks);
            Assert.Contains(new BookmarkRange("Later", new(1, 2), new(1, 2)), navigation.Bookmarks);
            Assert.Equal("Later", Assert.Single(navigation.Links).Anchor);
        });
    }

    [Theory]
    [InlineData("a <text:bookmark text:name=\"M\"/>b", "a b", 2)]
    [InlineData("a<text:bookmark text:name=\"M\"/> b", "a b", 1)]
    [InlineData("a <text:bookmark text:name=\"M\"/> ", "a", 1)]
    [InlineData(" <text:bookmark text:name=\"M\"/> a", "a", 0)]
    [InlineData("a <text:span text:style-name=\"B\"><text:bookmark text:name=\"M\"/></text:span> b", "a b", 2)]
    public async Task ZeroWidthMarkersDoNotChangeWhitespaceOrBookmarkPositions(string markup, string expected, int position)
    {
        using var input = Package("<text:p>" + markup + "</text:p>", Bold, "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var bookmark = Assert.Single(DocumentNavigation.Read(path).Bookmarks);
            Assert.Equal(new BookmarkRange("M", new(0, position), new(0, position)), bookmark);
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal(expected, Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        });
    }

    [Theory]
    [InlineData("<text:a xlink:href=\"#M\"/>", "", 0)]
    [InlineData("<text:a xlink:href=\"#M\"> </text:a>", "", 0)]
    [InlineData("a<text:a xlink:href=\"#M\"> </text:a>b", "a b", 1)]
    [InlineData("a <text:a xlink:href=\"#M\"> </text:a>b", "a b", 0)]
    [InlineData("<text:a xlink:href=\"#M\"> a </text:a>", "a", 1)]
    public async Task EmptyAndWhitespaceOnlyAnchorsRetainDestinationsWithoutAddingText(string markup, string expected, int linkedCharacters)
    {
        using var input = Package("<text:p>" + markup + "<text:bookmark text:name=\"M\"/></text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var links = DocumentNavigation.Read(path).Links;
            Assert.NotEmpty(links);
            Assert.Equal(linkedCharacters, links.Sum(link => link.Length));
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal(expected, Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        });
    }

    [Fact]
    public async Task NativeNameRemappingAvoidsCaseAndGeneratedNameCollisionsAndPreservesInternalTargets()
    {
        var names = new[] { "Dest", "Finance 2026", "ALPHA", "alpha", "OdsOox1", new string('x', 41), "世界🧮" };
        var body = string.Concat(names.Select(name => Link("#" + Uri.EscapeDataString(name), "go", null) + "<text:bookmark text:name=\"" + name + "\"/>"));
        using var input = Package("<text:p>" + body + "</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var navigation = DocumentNavigation.Read(path);
            Assert.Empty(navigation.Errors);
            Assert.Equal(names.Length, navigation.Bookmarks.Count);
            Assert.Equal(names.Length, navigation.Bookmarks.Select(bookmark => bookmark.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(navigation.Bookmarks, bookmark => Assert.InRange(bookmark.Name.Length, 1, 40));
            Assert.Equal(new[] { "Dest", "OdsOox2", "ALPHA", "OdsOox3", "OdsOox1", "OdsOox4", "OdsOox5" }, navigation.Links.Select(link => link.Anchor));
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("#")]
    public async Task SelfDocumentLinksResolveToASyntheticTopAnchorWithoutAnExtraParagraph(string href)
    {
        using var input = Package("<text:p>" + Link(href, "top", null) + "</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var navigation = DocumentNavigation.Read(path);
            Assert.Empty(navigation.Errors);
            Assert.Equal(new(0, 0), Assert.Single(navigation.Bookmarks).Start);
            Assert.Equal(navigation.Bookmarks[0].Name, Assert.Single(navigation.Links).Anchor);
            using var zip = ZipFile.OpenRead(path);
            Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        });
    }

    [Theory]
    [InlineData("<text:bookmark-start text:name=\"A\"/>")]
    [InlineData("<text:bookmark-end text:name=\"A\"/>")]
    [InlineData("<text:bookmark text:name=\"A\"/><text:bookmark text:name=\"A\"/>")]
    [InlineData("<text:bookmark text:name=\"A\"/><text:bookmark-end text:name=\"A\"/>")]
    [InlineData("<text:bookmark/>")]
    [InlineData("<text:a>label</text:a>")]
    [InlineData("<text:a xlink:href=\"https://example.invalid/%xy\">label</text:a>")]
    [InlineData("<text:a xlink:href=\"#A\"><text:span><text:a xlink:href=\"#A\">inner</text:a></text:span></text:a><text:bookmark text:name=\"A\"/>")]
    public async Task InvalidSourceIdentityRangesAndUrisFailWithRefunds(string markup)
    {
        using var input = Package("<text:p>" + markup + "</text:p>", "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("#missing")]
    [InlineData("#Heading|outline")]
    [InlineData("content.xml#A")]
    [InlineData("internal/package.pdf")]
    [InlineData("?query")]
    public async Task UnmappedDestinationsRequireLossPermissionAndRetainRichLabelText(string href)
    {
        using var input = Package("<text:p>" + Link(href, "label <text:span text:style-name=\"B\">bold</text:span>", null) + "</text:p>", Bold, "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Lossy(input, sink);
        Assert.Single(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = Read(zip, "word/document.xml");
        Assert.Equal("label bold", Text(document.Root ?? throw new InvalidDataException()));
        Assert.Empty(document.Descendants(W + "hyperlink"));
        Assert.Contains(document.Descendants(W + "b"), bold => (string?)bold.Attribute(W + "val") == "1");
    }

    [Theory]
    [InlineData("new", null, "_blank")]
    [InlineData("replace", null, "_self")]
    [InlineData("replace", "named", "named")]
    public async Task DisplayModeMapsToNativeTargetFrame(string show, string? frame, string expected)
    {
        using var input = Package("<text:p><text:a xlink:href=\"https://example.invalid/\" xlink:show=\"" + show + "\"" + (frame is null ? "" : " office:target-frame-name=\"" + frame + "\"") + ">link</text:a></text:p>", "", "");
        await Inspect(await ConvertBytes(input), path => Assert.Equal(expected, Assert.Single(DocumentNavigation.Read(path).Links).Frame));
    }

    [Fact]
    public async Task EmptySourceBookmarkNamesRemainDistinctFromTheWholeDocumentTarget()
    {
        using var input = Package("<text:p><text:bookmark text:name=\"\"/>" + Link("#", "top", null) + "</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var navigation = DocumentNavigation.Read(path);
            Assert.Empty(navigation.Errors);
            Assert.Equal(new[] { "OdsOox2", "OdsOox1" }, navigation.Bookmarks.Select(bookmark => bookmark.Name));
            Assert.Equal("OdsOox2", Assert.Single(navigation.Links).Anchor);
        });
    }

    [Theory]
    [InlineData("none")]
    [InlineData("relationship")]
    [InlineData("anchor")]
    [InlineData("bookmark-position")]
    [InlineData("linked-text")]
    [InlineData("linked-range")]
    public async Task FeatureFixtureAndSchemaValidNavigationMutationsHaveIndependentChecks(string mutation)
    {
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "document-links.odt.xml"), source);
            using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path =>
            {
                Assert.Empty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "document-links"));
                if (mutation == "none") { return; }
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    var part = mutation == "relationship" ? "word/_rels/document.xml.rels" : "word/document.xml";
                    var document = Read(zip, part);
                    if (mutation == "relationship")
                    {
                        document.Descendants().First(e => (string?)e.Attribute("TargetMode") == "External").SetAttributeValue("Target", "https://example.invalid/changed");
                    }
                    else if (mutation == "anchor")
                    {
                        document.Descendants(W + "hyperlink").First(h => h.Attribute(W + "anchor") is not null).SetAttributeValue(W + "anchor", "Range");
                    }
                    else if (mutation == "bookmark-position")
                    {
                        var start = document.Descendants(W + "bookmarkStart").Single(b => (string?)b.Attribute(W + "name") == "OdsOox2");
                        var end = document.Descendants(W + "bookmarkEnd").Single(b => (string?)b.Attribute(W + "id") == (string?)start.Attribute(W + "id"));
                        var paragraph = start.Parent ?? throw new InvalidDataException();
                        start.Remove(); end.Remove(); paragraph.Add(start, end);
                    }
                    else if (mutation == "linked-range")
                    {
                        var paragraph = document.Descendants(W + "p").Last();
                        var run = paragraph.Elements(W + "r").Last();
                        run.Remove(); paragraph.Element(W + "hyperlink")?.Add(run);
                    }
                    else { document.Descendants(W + "hyperlink").First().Descendants(W + "t").First().Value += "changed"; }
                    (zip.GetEntry(part) ?? throw new InvalidDataException()).Delete();
                    using var stream = zip.CreateEntry(part).Open();
                    document.Save(stream);
                }
                Assert.Empty(TargetValidation.Validate(path));
                Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "document-links"));
            });
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public async Task RepeatedBookmarkTemplatesRequireLossPermissionAndOnlyTheFirstCopyKeepsTheIdentity()
    {
        using var input = Package(TextDocumentTableEdgeTests.Table("<table:table-row table:number-rows-repeated=\"2\"><table:table-cell><text:p><text:bookmark-start text:name=\"A\"/>a<text:bookmark-end text:name=\"A\"/>" + Link("#A", "go", null) + "</text:p></table:table-cell></table:table-row>"), "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        var sink = new DiagnosticSink();
        await Inspect(await Lossy(input, sink), path =>
        {
            Assert.Single(sink.Diagnostics);
            var navigation = DocumentNavigation.Read(path);
            Assert.Empty(navigation.Errors);
            Assert.Equal(new BookmarkRange("A", new(0, 0), new(0, 1)), Assert.Single(navigation.Bookmarks));
            Assert.Equal(new[] { "A", "A" }, navigation.Links.Select(link => link.Anchor));
        });
    }

    [Theory]
    [InlineData("xlink:actuate=\"onLoad\"")]
    [InlineData("text:visited-style-name=\"V\"")]
    [InlineData("office:name=\"named\"")]
    [InlineData("xlink:show=\"new\" office:target-frame-name=\"_self\"")]
    public async Task UnsupportedBehaviorKeepsTheOrdinaryLabelAndReportsItsLoss(string attribute)
    {
        using var input = Package("<text:p><text:a xlink:href=\"https://example.invalid/\" " + attribute + ">label</text:a></text:p>", "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Lossy(input, sink);
        Assert.NotEmpty(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal("label", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OversizeTooltipOrFrameHasAnExplicitLossPolicy(bool tooltip)
    {
        var attribute = tooltip ? "office:title=\"" + new string('x', 261) + "\"" : "office:target-frame-name=\"" + new string('x', 256) + "\"";
        using var input = Package("<text:p><text:a xlink:href=\"https://example.invalid/\" " + attribute + ">label</text:a></text:p>", "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        var sink = new DiagnosticSink();
        await Inspect(await Lossy(input, sink), path =>
        {
            Assert.Single(sink.Diagnostics);
            var link = Assert.Single(DocumentNavigation.Read(path).Links);
            Assert.Null(tooltip ? link.Tooltip : link.Frame);
            Assert.Equal("https://example.invalid/", link.Target);
        });
    }

    [Fact]
    public async Task NativeMetadataAndBookmarkNameLengthBoundariesAreRetained()
    {
        var name = new string('A', 40);
        var tooltip = new string('t', 260);
        var frame = new string('f', 255);
        using var input = Package("<text:p><text:bookmark text:name=\"" + name + "\"/><text:a xlink:href=\"#" + name + "\" office:title=\"" + tooltip + "\" office:target-frame-name=\"" + frame + "\">label</text:a></text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var navigation = DocumentNavigation.Read(path);
            Assert.Equal(name, Assert.Single(navigation.Bookmarks).Name);
            var link = Assert.Single(navigation.Links);
            Assert.Equal(name, link.Anchor);
            Assert.Equal(tooltip, link.Tooltip);
            Assert.Equal(frame, link.Frame);
        });
    }

    internal const string Bold = "<style:style style:name=\"B\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style>";
    internal static string Link(string href, string markup, string? tooltip) => "<text:a xlink:" + new XAttribute("href", href)
        + (tooltip is null ? "" : " office:" + new XAttribute("title", tooltip)) + ">" + markup + "</text:a>";
    internal static async Task Inspect(byte[] bytes, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".docx");
        try
        {
            await File.WriteAllBytesAsync(path, bytes);
            var errors = TargetValidation.Validate(path);
            Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
            inspect(path);
        }
        finally { File.Delete(path); }
    }
    internal static async Task<byte[]> Lossy(Stream source, DiagnosticSink sink)
    {
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var output = new MemoryStream();
        await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        return output.ToArray();
    }
}

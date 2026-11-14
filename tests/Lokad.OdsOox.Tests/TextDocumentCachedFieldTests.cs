using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeadingTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentCachedFieldTests
{
    [Fact]
    public async Task KnownCharacterOnlyFieldsRetainExactCachesWithoutInventingInstructions()
    {
        string[] names = ["author-name", "author-initials", "sender-firstname", "sender-lastname", "sender-initials", "sender-title",
            "sender-position", "sender-email", "sender-phone-private", "sender-phone-work", "sender-fax", "sender-company",
            "sender-street", "sender-city", "sender-postal-code", "sender-country", "sender-state-or-province",
            "file-name", "template-name", "sheet-name", "chapter", "page-continuation", "database-display", "database-name", "database-row-number"];
        var body = string.Concat(names.Select((name, index) => "<text:p>Before<text:span text:style-name=\"Bold\"><text:" + name + "> cache  " + index + " 世界 _x0041_ </text:" + name + "></text:span>After</text:p>"));
        using var input = Package(body, "<style:style style:name=\"Bold\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style>", "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(names.Length, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic => Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var document = Read(zip, "word/document.xml");
        Assert.Equal(names.Select((_, index) => "Before cache  " + index + " 世界 _x0041_ After"), document.Descendants(W + "p").Select(Text));
        Assert.Empty(document.Descendants(W + "fldChar"));
        Assert.Empty(document.Descendants(W + "instrText"));
        var cacheRuns = document.Descendants(W + "r").Where(run => run.Element(W + "t")?.Value.Contains("cache", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(names.Length, cacheRuns.Length);
        Assert.All(cacheRuns, run => Assert.Equal("1", (string?)run.Element(W + "rPr")?.Element(W + "b")?.Attribute(W + "val")));
    }

    [Fact]
    public async Task CachedFieldsUseTheOrdinaryBodyHeaderFooterAndNotePaths()
    {
        var body = "<text:p text:style-name=\"A\"><text:author-initials>body cache</text:author-initials>"
            + TextDocumentNoteTests.Note("footnote", "1", "<text:p><text:author-name>note cache</text:author-name></text:p>", "") + "</text:p>";
        var stories = TextDocumentHeaderFooterTests.Styles("<style:header><text:p><text:author-initials>header cache</text:author-initials></text:p></style:header>"
            + "<style:footer><text:p><text:sender-city>footer cache</text:sender-city></text:p></style:footer>", "", "");
        using var input = Package(body, TextDocumentHeaderFooterTests.BodyStyles, stories);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var (part, cache) in new[] { ("word/document.xml", "body cache"), ("word/header1.xml", "header cache"),
                ("word/footer2.xml", "footer cache"), ("word/footnotes.xml", "note cache") })
            {
                var document = Read(zip, part);
                Assert.Contains(cache, string.Concat(document.Descendants(W + "t").Select(text => text.Value)));
                Assert.Empty(document.Descendants(W + "instrText"));
            }
        });
    }

    [Theory]
    [InlineData("author-initials")]
    [InlineData("database-display")]
    public async Task StrictModeStillRejectsUnmappedLiveBehavior(string name)
    {
        using var input = Package("<text:p><text:" + name + ">cache</text:" + name + "></text:p>", "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData("<text:author-initials text:fixed=\"invalid\">cache</text:author-initials>")]
    [InlineData("<text:database-display><text:span>nested</text:span></text:database-display>")]
    public async Task LossPermissionDoesNotAcceptMalformedCachedFields(string field)
    {
        using var input = Package("<text:p>" + field + "</text:p>", "", "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task UnknownMarkupIsNotFlattenedIntoVisibleFieldCacheText()
    {
        using var input = Package("<text:p>Before<text:unknown><text:author-initials>omitted</text:author-initials></text:unknown>After</text:p>", "", "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("BeforeAfter", Text(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
    }
}

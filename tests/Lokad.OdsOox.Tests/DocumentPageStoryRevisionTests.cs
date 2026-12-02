using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.DocumentInsertionTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeaderFooterTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentPageStoryRevisionTests
{
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Date = "2026-11-17T13:00:00Z";
    private const string BodyStart = "<text:p text:style-name=\"A\">body</text:p>";

    [Fact]
    public async Task OrdinaryDefaultHeadersAndFootersPreserveIndependentTextAndParagraphHistory()
    {
        using var source = Source("false", "false");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var body = Read(zip, "word/document.xml");
            var section = Assert.Single(body.Descendants(W + "sectPr"));
            foreach (var kind in new[] { "header", "footer" })
            {
                var reference = Assert.Single(section.Elements(W + kind + "Reference"));
                Assert.Equal("default", (string?)reference.Attribute(W + "type"));
            }
            var parts = new[] { ("main", "word/document.xml"), ("header", "word/header1.xml"), ("footer", "word/footer2.xml") };
            foreach (var (kind, part) in parts)
            {
                var actual = DocumentRevisionHistory.Read(path, part);
                Assert.Empty(actual.Errors);
                var prefix = kind == "main" ? new[] { "body" } : [];
                Assert.Equal(prefix.Concat([$"{kind}-leftadded1", "added2right", $"{kind}-leftright"]), actual.AcceptedParagraphs.Where(text => text.Length != 0));
                Assert.Equal(prefix.Concat([$"{kind}-leftright", $"{kind}-leftprior1", "prior2right"]), actual.RejectedParagraphs.Where(text => text.Length != 0));
                Assert.Equal(new[] { "del", "ins" }, actual.Atoms.Where(atom => atom.Kind == "paragraph")
                    .SelectMany(atom => atom.Changes).Select(change => change.Kind).Order());
                Assert.All(actual.Atoms.SelectMany(atom => atom.Changes), change =>
                {
                    Assert.StartsWith(kind + "-", change.Author);
                    Assert.Equal(Date, change.Date);
                });
            }
            var ids = parts.SelectMany(part => Read(zip, part.Item2).Descendants())
                .Where(element => element.Name == W + "ins" || element.Name == W + "del")
                .Select(element => (string?)element.Attribute(W + "id")).ToArray();
            Assert.Equal(18, ids.Length);
            Assert.All(ids, id => Assert.NotNull(id));
            Assert.Equal(ids.Length, ids.Distinct().Count());
        });
    }

    [Theory]
    [InlineData("header-left", "header", "even")]
    [InlineData("header-first", "header", "first")]
    [InlineData("footer-left", "footer", "even")]
    [InlineData("footer-first", "footer", "first")]
    public async Task AuthoredPageVariantsRetainTheirOwnTrackedHistory(string odf, string kind, string nativeType)
    {
        var story = $"<style:{odf}>" + Story("alternate", "", "false", "") + $"</style:{odf}>";
        var ordinary = $"<style:{kind}><text:p>default control</text:p></style:{kind}>";
        using var source = Package(BodyStart, BodyStyles, Styles(ordinary + story, "", ""));
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var section = Assert.Single(document.Descendants(W + "sectPr"));
            var activation = nativeType == "first" ? document : Read(zip, "word/settings.xml");
            Assert.Equal("1", (string?)activation.Descendants(W + (nativeType == "first" ? "titlePg" : "evenAndOddHeaders"))
                .Single().Attribute(W + "val"));
            var relationship = (string?)section.Elements(W + kind + "Reference")
                .Single(node => (string?)node.Attribute(W + "type") == nativeType).Attribute(R + "id");
            var part = Read(zip, "word/_rels/document.xml.rels").Root?.Elements()
                .Single(node => (string?)node.Attribute("Id") == relationship).Attribute("Target")?.Value;
            var history = DocumentRevisionHistory.Read(path, "word/" + part);
            Assert.Empty(history.Errors);
            Assert.Equal(["alternate-leftadded1", "added2right", "alternate-leftright"],
                history.AcceptedParagraphs.Where(text => text.Length != 0));
            Assert.Equal(["alternate-leftright", "alternate-leftprior1", "prior2right"],
                history.RejectedParagraphs.Where(text => text.Length != 0));
            Assert.Contains("default control", Read(zip, $"word/{kind}1.xml").Descendants(W + "t").Select(text => text.Value));
        });
    }

    [Fact]
    public async Task ADisabledAlternateStillOmitsUnsupportedHistory()
    {
        var story = "<style:header-left style:display=\"false\">" + Story("disabled", "", "false", "") + "</style:header-left>";
        using var source = Package(BodyStart, BodyStyles, Styles(story, "", ""));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("secondary story", failure.Diagnostic.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PageHistoryKeepsActiveVariantsAndInterSectionResets(bool variants)
    {
        const string extra = """
            <style:header-left><text:p>even</text:p></style:header-left>
            <style:footer-first><text:p>first</text:p></style:footer-first>
            """;
        const string reset = "<style:master-page style:name=\"B\" style:page-layout-name=\"Page\"/>";
        using var source = Package(BodyStart + (variants ? "" : "<text:p text:style-name=\"B\">other</text:p>"), BodyStyles,
            Styles(PageStories("false", "false") + (variants ? extra : ""), "", variants ? "" : reset));
        using var converted = new MemoryStream(await ConvertBytes(source));
        using var zip = new ZipArchive(converted);
        var sections = Read(zip, "word/document.xml").Descendants(W + "sectPr").ToArray();
        if (variants)
        {
            var section = Assert.Single(sections);
            Assert.Equal("1", (string?)section.Element(W + "titlePg")?.Attribute(W + "val"));
            Assert.Equal("1", (string?)Read(zip, "word/settings.xml").Descendants(W + "evenAndOddHeaders").Single().Attribute(W + "val"));
            Assert.Equal("s3", Reference(section, "header", "even"));
            Assert.Equal("s4", Reference(section, "footer", "first"));
        }
        else
        {
            Assert.Equal(2, sections.Length);
            foreach (var kind in new[] { "header", "footer" })
            {
                Assert.Equal(3, sections[0].Elements(W + kind + "Reference").Count());
                Assert.All(sections[1].Elements(W + kind + "Reference"), reference =>
                    Assert.Equal(kind + "0", (string?)reference.Attribute(R + "id")));
            }
        }

        static string? Reference(XElement section, string kind, string type) =>
            (string?)section.Elements(W + kind + "Reference").Single(reference => (string?)reference.Attribute(W + "type") == type).Attribute(R + "id");
    }

    [Theory]
    [InlineData(null, "false")]
    [InlineData("false", "true")]
    public async Task AConflictingPageRecordingPolicyRequiresLossPermissionButKeepsItsHistory(string? header, string body)
    {
        using var source = Source(header, body);
        var sink = new DiagnosticSink();
        await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("styles.xml", diagnostic.Part);
        Assert.Contains("different future change recording policy", diagnostic.Message);
        source.Position = 0;
        sink.Diagnostics.Clear();
        var output = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Single(sink.Diagnostics);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var history = DocumentRevisionHistory.Read(path, "word/header1.xml");
            Assert.Equal(body == "true", history.Tracking);
            Assert.Contains("header-leftprior1", history.RejectedParagraphs);
            Assert.Empty(history.Errors);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PageRevisionPlansAndDeletedBodiesRefundAfterAdmissionFailureOrCancellation(bool cancel)
    {
        using var source = Source("false", "false");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), Convert, cancel, 16 * 1024 * 1024);
    }

    [Fact]
    public async Task AChangeMarkerOnlyResolvesWithinItsPageStory()
    {
        var footer = Story("footer", "f", "false", "").Replace("change-id=\"fi\"", "change-id=\"i\"", StringComparison.Ordinal);
        using var source = Package(BodyStart, BodyStyles, Styles(
            "<style:header>" + Story("header", "", "false", "") + "</style:header><style:footer>" + footer + "</style:footer>", "", ""));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Contains("undeclared region identity", error.Diagnostic.Message);
    }

    private static MemoryStream Source(string? headerTracking, string bodyTracking)
        => Package(Story("main", "", bodyTracking, BodyStart), BodyStyles, Styles(PageStories(headerTracking, bodyTracking), "", ""));

    private static string PageStories(string? headerTracking, string footerTracking)
        => "<style:header>" + Story("header", "", headerTracking, "") + "</style:header>"
            + "<style:footer>" + Story("footer", "f", footerTracking, "") + "</style:footer>";

    private static string Story(string name, string idPrefix, string? tracking, string leading)
    {
        var insert = idPrefix + "i";
        var delete = idPrefix + "d";
        var definitions = Definition(insert, name + "-insert", Date)
            + $"""
            <text:changed-region xml:id="{delete}" text:id="{delete}"><text:deletion>
              <office:change-info xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:creator>{name}-delete</dc:creator><dc:date>{Date}</dc:date>
              </office:change-info><text:p>prior1</text:p><text:p>prior2</text:p>
            </text:deletion></text:changed-region>
            """;
        return Content(leading
            + $"<text:p>{name}-left{Start(insert)}added1</text:p><text:p>added2{End(insert)}right</text:p>"
            + $"<text:p>{name}-left<text:change text:change-id=\"{delete}\"/>right</text:p>", definitions, tracking);
    }
}

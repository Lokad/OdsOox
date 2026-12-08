using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentCommentTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private const string MetadataNamespaces = "xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:meta=\"urn:oasis:names:tc:opendocument:xmlns:meta:1.0\"";
    private const string WriterGenerator = "<meta:generator>LibreOffice/26.8.2.2</meta:generator>";
    private const string WriterStaleHelper = "__Annotation__16_449662880____ Copy 1";

    [Fact]
    public async Task APointCommentKeepsMetadataAndBodySeparateFromDocumentText()
    {
        using var input = Source("<text:p>before" + Annotation(null, "<dc:creator>Zoë 🧮</dc:creator><dc:date>2026-11-16T12:34:56.123456789+02:30</dc:date><meta:creator-initials>Z</meta:creator-initials>", "<text:p>comment body</text:p>") + "after</text:p>");
        var output = await Convert(input);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors); var comment = Assert.Single(found.Annotations);
            Assert.Equal("Zoë 🧮", comment.Author); Assert.Equal("Z", comment.Initials); Assert.Equal("2026-11-16T12:34:56.123456789+02:30", comment.Date);
            Assert.Equal(new DocumentPosition(0, 6), comment.Start); Assert.Null(comment.End); Assert.Equal(new[] { "comment body" }, comment.Paragraphs);
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal("beforeafter", TextDocumentConversionTests.Text(TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "p").Single()));
        });
    }

    [Fact]
    public async Task ResolvedCommentsBindTheTerminalBodyParagraphForEachNativeOccurrence()
    {
        const string end = """<office:annotation-end office:name="range"/>""";
        var first = ResolvedAnnotation("range", "true", "<text:p>First.</text:p><text:p>Last.</text:p>");
        var open = ResolvedAnnotation(null, "false", "<text:p>Open.</text:p>");
        var second = ResolvedAnnotation(null, "true", "<text:p>Resolved point.</text:p>");
        using var source = Source("<text:p>" + first + "range" + end + open + " next" + second + ".</text:p>");
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Equal(3, annotations.Annotations.Count);
            Assert.Equal(new DocumentPosition(0, 0), annotations.Annotations[0].Start);
            Assert.Equal(new DocumentPosition(0, 5), annotations.Annotations[0].End);
            Assert.Equal(new DocumentPosition(0, 5), annotations.Annotations[1].Start);
            Assert.Null(annotations.Annotations[1].End);
            Assert.Equal(new DocumentPosition(0, 10), annotations.Annotations[2].Start);
            Assert.Null(annotations.Annotations[2].End);
            Assert.Equal(["First.", "Last."], annotations.Annotations[0].Paragraphs);
            Assert.Equal(["Open."], annotations.Annotations[1].Paragraphs);
            Assert.Equal(["Resolved point."], annotations.Annotations[2].Paragraphs);

            using var zip = ZipFile.OpenRead(path);
            XNamespace w14 = "http://schemas.microsoft.com/office/word/2010/wordml";
            XNamespace w15 = "http://schemas.microsoft.com/office/word/2012/wordml";
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Null(comments[0].Elements(W + "p").First().Attribute(w14 + "paraId"));
            Assert.Null(comments[1].Elements(W + "p").Single().Attribute(w14 + "paraId"));
            var terminalIds = new[] { comments[0], comments[2] }.Select(comment => comment.Elements(W + "p").Last()
                .Attribute(w14 + "paraId")?.Value).ToArray();
            Assert.All(terminalIds, id => Assert.NotNull(id));
            Assert.NotEqual(terminalIds[0], terminalIds[1]);
            var state = TextDocumentConversionTests.Read(zip, "word/commentsExtended.xml").Descendants(w15 + "commentEx").ToArray();
            Assert.Equal(terminalIds, state.Select(entry => entry.Attribute(w15 + "paraId")?.Value));
            Assert.All(state, entry => Assert.Equal("1", entry.Attribute(w15 + "done")?.Value));
            Assert.Null(zip.GetEntry("word/commentsIds.xml"));
        });
    }

    [Fact]
    public async Task ExplicitOpenAndAbsentCommentStateProduceTheSamePackage()
    {
        using var authored = Source("<text:p>" + ResolvedAnnotation(null, "false", "<text:p>Open.</text:p>") + "text</text:p>");
        using var absent = Source("<text:p>" + Annotation(null, "", "<text:p>Open.</text:p>") + "text</text:p>");
        Assert.Equal(await Convert(absent), await Convert(authored));
    }

    [Theory]
    [InlineData("styled-body")]
    [InlineData("repeated-row")]
    [InlineData("ambiguous-name")]
    [InlineData("reply")]
    public async Task UnqualifiedResolvedCommentsKeepTheirBodiesAndDiagnoseTheOpenState(string boundary)
    {
        var annotation = ResolvedAnnotation("known", "true", "<text:p>Keep comment.</text:p>");
        var content = boundary switch
        {
            "styled-body" => "<text:p>" + annotation.Replace("Keep comment.", "<text:span>Keep comment.</text:span>", StringComparison.Ordinal) + "live</text:p>",
            "ambiguous-name" => "<text:p>" + annotation + "live" + Annotation("known", "", "<text:p>Neighbor.</text:p>") + "</text:p>",
            "reply" => "<text:p>" + annotation.Replace("loext:resolved=", "loext:parent-name='parent' loext:resolved=", StringComparison.Ordinal) + "live</text:p>",
            _ => "<table:table><table:table-column/><table:table-row table:number-rows-repeated='2'><table:table-cell><text:p>"
                + annotation + "live</text:p></table:table-cell></table:table-row></table:table>"
        };
        using var strict = Source(content);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        using var lossy = Source(content);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Contains(annotations.Annotations, comment => comment.Paragraphs.SequenceEqual(["Keep comment."]));
            using var zip = ZipFile.OpenRead(path);
            Assert.Null(zip.GetEntry("word/commentsExtended.xml"));
        });
        Assert.Contains(sink.Diagnostics, item => item.Message.Contains("comment remains open", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACoextensiveReplyKeepsBothAnchorsAndBindsToTheRootsLastParagraph()
    {
        using var source = Source(CoextensiveReply("ordinary"));
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Equal(3, annotations.Annotations.Count);
            var reply = annotations.Annotations.Single(comment => comment.Author == "Reply");
            var root = annotations.Annotations.Single(comment => comment.Author == "Root");
            var neighbor = annotations.Annotations.Single(comment => comment.Author == "Independent");
            Assert.Equal(["Reply body."], reply.Paragraphs);
            Assert.Equal(["Root first.", "Root last."], root.Paragraphs);
            Assert.Equal(new DocumentPosition(0, 0), root.Start);
            Assert.Equal(new DocumentPosition(0, 16), root.End);
            Assert.Equal(root.Start, reply.Start);
            Assert.Equal(root.End, reply.End);
            Assert.Equal(new DocumentPosition(0, 17), neighbor.Start);
            Assert.Null(neighbor.End);

            using var zip = ZipFile.OpenRead(path);
            XNamespace w14 = "http://schemas.microsoft.com/office/word/2010/wordml";
            XNamespace w15 = "http://schemas.microsoft.com/office/word/2012/wordml";
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Null(comments[1].Elements(W + "p").First().Attribute(w14 + "paraId"));
            var replyId = comments[0].Elements(W + "p").Single().Attribute(w14 + "paraId")?.Value;
            var rootId = comments[1].Elements(W + "p").Last().Attribute(w14 + "paraId")?.Value;
            Assert.NotNull(replyId);
            Assert.NotNull(rootId);
            Assert.NotEqual(replyId, rootId);
            Assert.Null(comments[2].Elements(W + "p").Single().Attribute(w14 + "paraId"));
            var entry = Assert.Single(TextDocumentConversionTests.Read(zip, "word/commentsExtended.xml").Descendants(w15 + "commentEx"));
            Assert.Equal(replyId, entry.Attribute(w15 + "paraId")?.Value);
            Assert.Equal(rootId, entry.Attribute(w15 + "paraIdParent")?.Value);
            Assert.Null(entry.Attribute(w15 + "done"));
        });
    }

    [Theory]
    [InlineData("point")]
    [InlineData("nested")]
    [InlineData("wrong-parent")]
    [InlineData("styled-body")]
    [InlineData("separate-story")]
    public async Task UnqualifiedReplyTopologiesKeepTheUnsupportedParentDiagnostic(string boundary)
    {
        using var strict = Source(CoextensiveReply(boundary));
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, strictSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("parent-name", Assert.Single(strictSink.Diagnostics).Message, StringComparison.Ordinal);

        using var lossy = Source(CoextensiveReply(boundary));
        var lossySink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, lossySink), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Contains(annotations.Annotations, comment => comment.Paragraphs.SequenceEqual(["Reply body."]));
            using var zip = ZipFile.OpenRead(path);
            Assert.Null(zip.GetEntry("word/commentsExtended.xml"));
        });
        Assert.Contains(lossySink.Diagnostics, item => item.Message.Contains("parent-name", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("nonadjacent-start", 7, 23)]
    [InlineData("nonadjacent-end", 0, 16)]
    public async Task AReplyWithOneUnsharedEdgeKeepsItsOwnRangeAndParent(string boundary, int rootStart, int rootEnd)
    {
        using var source = Source(CoextensiveReply(boundary));
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            var root = Assert.Single(annotations.Annotations, comment => comment.Author == "Root");
            var reply = Assert.Single(annotations.Annotations, comment => comment.Author == "Reply");
            var neighbor = Assert.Single(annotations.Annotations, comment => comment.Author == "Independent");
            Assert.Equal(new DocumentPosition(0, rootStart), root.Start);
            Assert.Equal(new DocumentPosition(0, rootEnd), root.End);
            Assert.Equal(new DocumentPosition(0, 0), reply.Start);
            Assert.Equal(new DocumentPosition(0, 23), reply.End);
            Assert.Equal(new DocumentPosition(0, 24), neighbor.Start);
            Assert.Null(neighbor.End);
            using var zip = ZipFile.OpenRead(path);
            AssertOpenThreadLinks(zip, ["Reply"]);
        });
    }

    [Fact]
    public async Task AReplyInsideItsRootKeepsBothIndependentEdges()
    {
        using var source = Source(CoextensiveReply("reply-inside-root"));
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            var root = Assert.Single(annotations.Annotations, comment => comment.Author == "Root");
            var reply = Assert.Single(annotations.Annotations, comment => comment.Author == "Reply");
            Assert.Equal(new DocumentPosition(0, 0), root.Start);
            Assert.Equal(new DocumentPosition(0, 17), root.End);
            Assert.Equal(new DocumentPosition(0, 5), reply.Start);
            Assert.Equal(new DocumentPosition(0, 11), reply.End);
            using var zip = ZipFile.OpenRead(path);
            AssertOpenThreadLinks(zip, ["Reply"]);
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("First")]
    [InlineData("Second")]
    public async Task TwoSeparatedRepliesInsideTheirRootKeepIndependentRanges(string? resolved)
    {
        using var source = SeparatedReplyThread(resolved is null ? [] : [resolved],
            modern: resolved is not null, adjacent: false, third: false);
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            var paragraph = resolved is null ? 0 : 1;
            AssertRange("Root", 0, 21);
            AssertRange("First", 5, 8);
            AssertRange("Second", 13, 16);
            using var zip = ZipFile.OpenRead(path);
            AssertThreadLinks(zip, ["First", "Second"], resolved is null ? [] : [resolved]);
            if (resolved is not null)
            {
                var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
                var mode = Assert.Single(settings.Descendants(W + "compatSetting"),
                    item => item.Attribute(W + "name")?.Value == "compatibilityMode");
                Assert.Equal("15", mode.Attribute(W + "val")?.Value);
            }

            void AssertRange(string author, int start, int end)
            {
                var comment = Assert.Single(annotations.Annotations, candidate => candidate.Author == author);
                Assert.Equal(new DocumentPosition(paragraph, start), comment.Start);
                Assert.Equal(new DocumentPosition(paragraph, end), comment.End);
            }
        });
    }

    [Theory]
    [InlineData("legacy")]
    [InlineData("both-resolved")]
    [InlineData("resolved-root")]
    [InlineData("adjacent")]
    [InlineData("three-first-resolved")]
    [InlineData("three-last-resolved")]
    public async Task MixedSeparatedRepliesOutsideTheQualifiedProfileReportParentLoss(string boundary)
    {
        string[] resolved = boundary switch
        {
            "both-resolved" => ["First", "Second"],
            "resolved-root" => ["Root", "First"],
            "three-last-resolved" => ["Third"],
            _ => ["First"],
        };
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = SeparatedReplyThread(resolved, boundary != "legacy", boundary == "adjacent",
            boundary.StartsWith("three-", StringComparison.Ordinal));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("parent-name", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    private static MemoryStream SeparatedReplyThread(string[] resolved, bool modern, bool adjacent, bool third)
    {
        var root = Member("Root");
        var first = Member("First");
        var second = Member("Second");
        var gap = adjacent ? "" : " gap ";
        var extra = third ? " gap " + Member("Third") + "three" + End("Third") : "";
        var body = "<text:p>" + root + "Lead " + first + "one" + End("First")
            + gap + second + "two" + End("Second") + extra + " tail" + End("Root") + "</text:p>";
        if (!modern) { return Source(body); }
        const string styles = """<style:style style:name="J" style:family="paragraph"><style:paragraph-properties fo:text-align="justify"/></style:style>""";
        var package = TextDocumentConversionTests.Package("<text:p text:style-name='J'>Justified lead.</text:p>" + body, styles, "");
        var policy = DocumentSettingsTests.Item("JustifyLinesWithShrinking", "boolean", "true");
        DocumentSettingsTests.AddSettings(package, DocumentSettingsTests.Group("configuration-settings", policy));
        return package;

        string Member(string author)
        {
            var state = resolved.Contains(author) ? "true" : "false";
            var annotation = ResolvedAnnotation(author, state, $"<dc:creator>{author}</dc:creator><text:p>{author} body.</text:p>");
            return author == "Root" ? annotation
                : annotation.Replace("loext:resolved=", "loext:parent-name='Root' loext:resolved=", StringComparison.Ordinal);
        }
        static string End(string name) => $"""<office:annotation-end office:name="{name}"/>""";
    }

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    public async Task MultipleSeparatedRepliesKeepTheirActualAnchorsAndParent(int count)
    {
        const string rootEnd = """<office:annotation-end office:name="root"/>""";
        var root = Annotation("root", "<dc:creator>Root</dc:creator>", "<text:p>Root body.</text:p>");
        var authors = Enumerable.Range(1, count).Select(i => "Reply" + i).ToArray();
        var segments = authors.Select(author => ContainedReply(author) + "tag" + End(author));
        using var source = Source("<text:p>" + root + "lead " + string.Join(" gap ", segments) + " tail" + rootEnd + "</text:p>");
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Equal(count + 1, annotations.Annotations.Count);
            var rootAnnotation = Assert.Single(annotations.Annotations, annotation => annotation.Author == "Root");
            Assert.Equal(new DocumentPosition(0, 0), rootAnnotation.Start);
            Assert.Equal(new DocumentPosition(0, 8 * count + 5), rootAnnotation.End);
            for (var index = 0; index < count; index++)
            {
                var author = authors[index];
                var child = Assert.Single(annotations.Annotations, annotation => annotation.Author == author);
                Assert.Equal(new DocumentPosition(0, 5 + 8 * index), child.Start);
                Assert.Equal(new DocumentPosition(0, 8 + 8 * index), child.End);
            }
            using var zip = ZipFile.OpenRead(path);
            AssertOpenThreadLinks(zip, authors);
        });

        static string ContainedReply(string author) =>
            Annotation(author, $"<dc:creator>{author}</dc:creator>", "<text:p>Reply body.</text:p>")
                .Replace("<office:annotation", """<office:annotation xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" loext:parent-name="root" """,
                    StringComparison.Ordinal);
        static string End(string name) => $"""<office:annotation-end office:name="{name}"/>""";
    }

    [Fact]
    public async Task ASharedPointReplyKeepsBothReferencesAndTheExactRootIdentity()
    {
        using var source = Source(PointReply("ordinary"));
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Equal(3, annotations.Annotations.Count);
            var root = annotations.Annotations.Single(comment => comment.Author == "Root");
            var reply = annotations.Annotations.Single(comment => comment.Author == "Reply");
            Assert.Equal(["Root first.", "Root last."], root.Paragraphs);
            Assert.Equal(["Reply body."], reply.Paragraphs);
            Assert.Equal(new DocumentPosition(0, 6), root.Start);
            Assert.Equal(root.Start, reply.Start);
            Assert.Null(root.End);
            Assert.Null(reply.End);

            using var zip = ZipFile.OpenRead(path);
            XNamespace w14 = "http://schemas.microsoft.com/office/word/2010/wordml";
            XNamespace w15 = "http://schemas.microsoft.com/office/word/2012/wordml";
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Null(comments[0].Elements(W + "p").First().Attribute(w14 + "paraId"));
            var rootId = comments[0].Elements(W + "p").Last().Attribute(w14 + "paraId")?.Value;
            var replyId = comments[1].Elements(W + "p").Single().Attribute(w14 + "paraId")?.Value;
            Assert.NotNull(rootId);
            Assert.NotNull(replyId);
            Assert.NotEqual(rootId, replyId);
            var entry = Assert.Single(TextDocumentConversionTests.Read(zip, "word/commentsExtended.xml").Descendants(w15 + "commentEx"));
            Assert.Equal(replyId, entry.Attribute(w15 + "paraId")?.Value);
            Assert.Equal(rootId, entry.Attribute(w15 + "paraIdParent")?.Value);
            Assert.Null(entry.Attribute(w15 + "done"));
        });
    }

    [Theory]
    [InlineData("separated")]
    [InlineData("ranged-root")]
    [InlineData("named-reply")]
    [InlineData("wrong-parent")]
    [InlineData("second-reply")]
    [InlineData("fourth-same-point")]
    [InlineData("ambiguous-root")]
    public async Task OnlyTheQualifiedSharedPointShapeImportsItsParent(string boundary)
    {
        using var strict = Source(PointReply(boundary));
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, strictSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("parent-name", Assert.Single(strictSink.Diagnostics).Message, StringComparison.Ordinal);

        using var lossy = Source(PointReply(boundary));
        var lossySink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, lossySink), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            var reply = Assert.Single(annotations.Annotations, comment => comment.Author == "Reply");
            Assert.Equal(["Reply body."], reply.Paragraphs);
            Assert.Null(reply.End);
            using var zip = ZipFile.OpenRead(path);
            Assert.Null(zip.GetEntry("word/commentsExtended.xml"));
        });
        Assert.Contains(lossySink.Diagnostics, item => item.Message.Contains("parent-name", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("siblings", 2)]
    [InlineData("third-same-point", 3)]
    public async Task ConsecutivePointRepliesKeepDistinctNativeEdgesToTheirOneRoot(string boundary, int replyCount)
    {
        using var source = Source(PointReply(boundary));
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Equal(replyCount + 2, annotations.Annotations.Count);
            var thread = annotations.Annotations.Where(comment => comment.Author != "Independent").ToArray();
            var authors = new[] { "Root", "Reply", "Second", "Third" };
            Assert.Equal(authors[..(replyCount + 1)], thread.Select(comment => comment.Author));
            Assert.Equal(["Second body."], thread[2].Paragraphs);
            if (replyCount == 3) { Assert.Equal(["Third body."], thread[3].Paragraphs); }
            Assert.All(thread, comment =>
            {
                Assert.Equal(new DocumentPosition(0, 6), comment.Start);
                Assert.Null(comment.End);
            });

            using var zip = ZipFile.OpenRead(path);
            XNamespace w14 = "http://schemas.microsoft.com/office/word/2010/wordml";
            XNamespace w15 = "http://schemas.microsoft.com/office/word/2012/wordml";
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            var ids = comments.Take(replyCount + 1).Select(comment => comment.Elements(W + "p").Last()
                .Attribute(w14 + "paraId")?.Value).ToArray();
            Assert.All(ids, Assert.NotNull);
            Assert.Equal(replyCount + 1, ids.Distinct().Count());
            var entries = TextDocumentConversionTests.Read(zip, "word/commentsExtended.xml").Descendants(w15 + "commentEx").ToArray();
            Assert.Equal(ids[1..], entries.Select(entry => entry.Attribute(w15 + "paraId")?.Value));
            Assert.All(entries, entry =>
            {
                Assert.Equal(ids[0], entry.Attribute(w15 + "paraIdParent")?.Value);
                Assert.Null(entry.Attribute(w15 + "done"));
            });
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SameCellPointRepliesRetainTheirCellAndParent(bool siblings)
        => CheckSameCellPointReplies(siblings ? 2 : 1);

    [Fact]
    public Task ThreeSameCellPointRepliesRetainTheirCellAndParent()
        => CheckSameCellPointReplies(3);

    private static async Task CheckSameCellPointReplies(int replyCount)
    {
        var shape = replyCount switch { 1 => "ordinary", 2 => "siblings", _ => "third-same-point" };
        using var source = Source(CellCommentThread(PointReply(shape), ""));
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var cell = document.Descendants(W + "tc").First();
            var markers = cell.Descendants(W + "commentReference").Select(item => item.Attribute(W + "id")?.Value ?? "").ToArray();
            Assert.Equal(new[] { "0", "1", "2", "3", "4" }[..(replyCount + 2)], markers);
            Assert.Empty(document.Descendants(W + "commentRangeStart"));
            Assert.Contains("neighbor", document.Descendants(W + "tc").Last().Value, StringComparison.Ordinal);

            AssertOpenThreadLinks(zip, new[] { "Reply", "Second", "Third" }[..replyCount]);
        });
    }

    [Fact]
    public async Task RepeatedRowKeepsItsUnqualifiedPointReplyDiagnostic()
    {
        using var source = Source(CellCommentThread(PointReply("ordinary"), """ table:number-rows-repeated="2" """));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("parent-name", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    private static string CellCommentThread(string body, string rowAttributes)
        => "<table:table><table:table-column table:number-columns-repeated='2'/><table:table-row" + rowAttributes + ">"
           + "<table:table-cell>" + body + "</table:table-cell>"
           + "<table:table-cell><text:p>neighbor</text:p></table:table-cell></table:table-row></table:table>";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task SeparatedCellRepliesKeepTheirRangesAndRoot(int count)
    {
        using var source = SeparatedCellThread(count, "qualified");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(source, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Equal(count + 1, annotations.Annotations.Count);
            var root = Assert.Single(annotations.Annotations, annotation => annotation.Author == "Root");
            Assert.Equal(new DocumentPosition(0, 0), root.Start);
            Assert.Equal(new DocumentPosition(0, count * 8 + 5), root.End);
            var replies = Enumerable.Range(1, count).Select(i => "Reply" + i).ToArray();
            for (var i = 0; i < replies.Length; i++)
            {
                var reply = Assert.Single(annotations.Annotations, annotation => annotation.Author == replies[i]);
                Assert.Equal(new DocumentPosition(0, 5 + i * 8), reply.Start);
                Assert.Equal(new DocumentPosition(0, 8 + i * 8), reply.End);
            }
            using var zip = ZipFile.OpenRead(path);
            AssertOpenThreadLinks(zip, replies);
            var cell = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "tc").First();
            Assert.Equal(count + 1, cell.Descendants(W + "commentRangeStart").Count());
            Assert.Equal(count + 1, cell.Descendants(W + "commentRangeEnd").Count());
        });
        Assert.Contains("Word opens the replies", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SeparatedCellRepliesNeedLossPermissionForWordThreadOwnership()
    {
        using var source = SeparatedCellThread(2, "qualified");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("Word opens the replies", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2, "touching")]
    [InlineData(2, "spaces-only")]
    [InlineData(2, "styled")]
    [InlineData(2, "resolved")]
    [InlineData(4, "qualified")]
    [InlineData(2, "repeated")]
    public async Task SeparatedCellRepliesKeepTheParentDiagnosticOutsideThePlainProfile(int count, string boundary)
    {
        using var source = SeparatedCellThread(count, boundary);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("parent-name", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    private static MemoryStream SeparatedCellThread(int count, string boundary)
    {
        var root = Annotation("root", "<dc:creator>Root</dc:creator>", "<text:p>Root body.</text:p>");
        var word = boundary == "styled" ? "<text:span text:style-name='Strong'>tag</text:span>" : "tag";
        var segments = Enumerable.Range(1, count).Select(i => Reply("Reply" + i) + word + End("Reply" + i));
        var gap = boundary switch { "touching" => "", "spaces-only" => " ", _ => " gap " };
        var body = "<text:p>" + root + "lead " + string.Join(gap, segments) + " tail" + End("root") + "</text:p>";
        return Source(CellCommentThread(body, boundary == "repeated" ? " table:number-rows-repeated='2'" : ""));

        string Reply(string author) => Annotation(author, $"<dc:creator>{author}</dc:creator>", "<text:p>Reply body.</text:p>")
            .Replace("<office:annotation", """<office:annotation xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" loext:parent-name="root" """
                + (boundary == "resolved" ? " loext:resolved='true' " : ""), StringComparison.Ordinal);
        static string End(string name) => $"""<office:annotation-end office:name="{name}"/>""";
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameCellRangeReplyKeepsBothNonemptySelectionsAndTheirParent(bool rootFirst)
    {
        const string rootEnd = """<office:annotation-end office:name="root"/>""";
        const string replyEnd = """<office:annotation-end office:name="reply"/>""";
        var body = rootFirst ? CoextensiveReply("root-first")
            : CoextensiveReply("ordinary").Replace(rootEnd + replyEnd, replyEnd + rootEnd, StringComparison.Ordinal);
        using var source = Source(CellCommentThread(body, ""));
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            var thread = annotations.Annotations.Where(comment => comment.Author != "Independent").ToArray();
            Assert.Equal(rootFirst ? new[] { "Root", "Reply" } : new[] { "Reply", "Root" }, thread.Select(comment => comment.Author));
            Assert.All(thread, comment =>
            {
                Assert.Equal(new DocumentPosition(0, 0), comment.Start);
                Assert.Equal(new DocumentPosition(0, 16), comment.End);
            });
            using var zip = ZipFile.OpenRead(path);
            var cell = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "tc").First();
            Assert.Equal(2, cell.Descendants(W + "commentRangeStart").Count());
            Assert.Equal(2, cell.Descendants(W + "commentRangeEnd").Count());
            AssertOpenThreadLinks(zip, ["Reply"]);
        });
    }

    [Fact]
    public async Task SameCellRangeReplyKeepsItsLeadingStyledText()
    {
        using var source = StyledCellRangeThread("<text:span text:style-name='Strong'>North</text:span> range text", false);
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            AssertOpenThreadLinks(zip, ["Reply"]);
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            var thread = annotations.Annotations.Where(comment => comment.Author is "Root" or "Reply").ToArray();
            Assert.Equal(2, thread.Length);
            Assert.All(thread, comment =>
            {
                Assert.Equal(new DocumentPosition(0, 0), comment.Start);
                Assert.Equal(new DocumentPosition(0, 16), comment.End);
            });
            var cell = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "tc").First();
            var leading = Assert.Single(cell.Descendants(W + "r"), run => (string?)run.Element(W + "t") == "North");
            Assert.NotNull(leading.Element(W + "rPr")?.Element(W + "b"));
            var trailing = Assert.Single(cell.Descendants(W + "r"), run => (string?)run.Element(W + "t") == " range text");
            Assert.Equal("0", (string?)trailing.Element(W + "rPr")?.Element(W + "b")?.Attribute(W + "val"));
        });
    }

    [Theory]
    [InlineData("<text:span text:style-name='Strong'>North<text:tab/></text:span> range text")]
    [InlineData("<text:span text:style-name='Strong'></text:span>North range text")]
    public Task StyledCellRangeReplyRequiresTextOnlyInsideTheLeadingSpan(string selection)
        => AssertStyledCellRangeReplyIsUnsupported(selection);

    private static async Task AssertStyledCellRangeReplyIsUnsupported(string selection)
    {
        using var source = StyledCellRangeThread(selection, false);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("parent-name", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameCellRangeReplyKeepsTwoStyledTextSpans(bool rootFirst)
    {
        const string spans = "<text:span text:style-name='Strong'>range</text:span><text:span text:style-name='Emphasis'> text</text:span>";
        var selection = rootFirst ? "North " + spans : spans;
        using var source = StyledCellRangeThread(selection, rootFirst);
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            AssertOpenThreadLinks(zip, ["Reply"]);
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            var thread = annotations.Annotations.Where(comment => comment.Author is "Root" or "Reply").ToArray();
            Assert.Equal(rootFirst ? new[] { "Root", "Reply" } : new[] { "Reply", "Root" }, thread.Select(comment => comment.Author));
            Assert.All(thread, comment =>
            {
                Assert.Equal(new DocumentPosition(0, 0), comment.Start);
                Assert.Equal(new DocumentPosition(0, rootFirst ? 16 : 10), comment.End);
            });
            var cell = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "tc").First();
            var bold = Assert.Single(cell.Descendants(W + "r"), run => (string?)run.Element(W + "t") == "range");
            Assert.NotNull(bold.Element(W + "rPr")?.Element(W + "b"));
            var italic = Assert.Single(cell.Descendants(W + "r"), run => (string?)run.Element(W + "t") == " text");
            Assert.NotNull(italic.Element(W + "rPr")?.Element(W + "i"));
        });
    }

    [Fact]
    public Task StyledCellRangeReplyKeepsTheThreeSpanDiagnostic()
        => AssertStyledCellRangeReplyIsUnsupported(
            "<text:span text:style-name='Strong'>North</text:span>" +
            "<text:span text:style-name='Emphasis'> range</text:span>" +
            "<text:span text:style-name='Strong'> text</text:span>");

    private static MemoryStream StyledCellRangeThread(string selection, bool rootFirst)
    {
        const string styles = """
            <style:style style:name="Strong" style:family="text"><style:text-properties fo:font-weight="bold"/></style:style>
            <style:style style:name="Emphasis" style:family="text"><style:text-properties fo:font-style="italic"/></style:style>
            """;
        const string rootEnd = """<office:annotation-end office:name="root"/>""";
        const string replyEnd = """<office:annotation-end office:name="reply"/>""";
        var body = CoextensiveReply(rootFirst ? "root-first" : "ordinary")
            .Replace("North range text", selection, StringComparison.Ordinal);
        if (!rootFirst) { body = body.Replace(rootEnd + replyEnd, replyEnd + rootEnd, StringComparison.Ordinal); }
        return TextDocumentConversionTests.Package(CellCommentThread(body, ""), styles, "");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SameCellRangeRepliesPreserveBothRangesAndParent(bool resolved)
        => CheckRangeReplies(resolved, styled: false, rootFirst: false, cell: true, reversed: false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SameCellStyledRangeRepliesPreserveBothRangesAndFormatting(bool resolved)
        => CheckRangeReplies(resolved, styled: true, rootFirst: false, cell: true, reversed: false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RootFirstSameCellRangeRepliesPreserveBothRangesAndFormatting(bool resolved)
        => CheckRangeReplies(resolved, styled: true, rootFirst: true, cell: true, reversed: false);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task OrdinaryBodyRangeRepliesPreserveBothRangesAndFormatting(bool rootFirst, bool resolved)
        => CheckRangeReplies(resolved, styled: true, rootFirst, cell: false, reversed: false);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task OrdinaryBodyRangeRepliesPreserveReversedEnds(bool rootFirst, bool resolved)
        => CheckRangeReplies(resolved, styled: true, rootFirst, cell: false, reversed: true);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task SameCellRangeRepliesPreserveReversedEnds(bool rootFirst, bool resolved)
        => CheckRangeReplies(resolved, styled: true, rootFirst, cell: true, reversed: true);

    private static async Task CheckRangeReplies(bool resolved, bool styled, bool rootFirst, bool cell, bool reversed)
    {
        using var source = TwoRangeReplies(resolved, reversed ? "reverse-ends" : "", styled, rootFirst, cell);
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            var authors = rootFirst ? new[] { "Root", "Second", "Reply" } : ["Second", "Reply", "Root"];
            Assert.Equal(authors, annotations.Annotations.Select(comment => comment.Author));
            Assert.All(annotations.Annotations, comment =>
            {
                Assert.Equal(new DocumentPosition(resolved ? 1 : 0, 0), comment.Start);
                Assert.Equal(new DocumentPosition(resolved ? 1 : 0, 16), comment.End);
            });

            using var zip = ZipFile.OpenRead(path);
            if (styled)
            {
                var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
                var story = cell ? document.Descendants(W + "tc").First()
                    : document.Descendants(W + "p").ElementAt(resolved ? 1 : 0);
                var leading = Assert.Single(story.Descendants(W + "r"),
                    run => (string?)run.Element(W + "t") == (rootFirst ? "range" : "North"));
                Assert.NotNull(leading.Element(W + "rPr")?.Element(W + "b"));
                var tailText = rootFirst ? " text" : resolved ? " range" : " range text";
                var tail = Assert.Single(story.Descendants(W + "r"), run => (string?)run.Element(W + "t") == tailText);
                var italic = tail.Element(W + "rPr")?.Element(W + "i");
                Assert.Equal(resolved, italic is not null && (string?)italic.Attribute(W + "val") != "0");
            }
            if (!resolved) { AssertOpenThreadLinks(zip, ["Second", "Reply"]); return; }
            XNamespace w14 = "http://schemas.microsoft.com/office/word/2010/wordml";
            XNamespace w15 = "http://schemas.microsoft.com/office/word/2012/wordml";
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            var ids = comments.Select(comment => (string?)comment.Elements(W + "p").Last().Attribute(w14 + "paraId")).ToArray();
            Assert.All(ids, Assert.NotNull);
            Assert.Equal(3, ids.Distinct().Count());
            var entries = TextDocumentConversionTests.Read(zip, "word/commentsExtended.xml").Descendants(w15 + "commentEx").ToArray();
            Assert.Equal(3, entries.Length);
            foreach (var id in ids)
            {
                var entry = Assert.Single(entries, item => (string?)item.Attribute(w15 + "paraId") == id);
                Assert.Equal("1", (string?)entry.Attribute(w15 + "done"));
                var rootId = ids[rootFirst ? 0 : 2];
                Assert.Equal(id == rootId ? null : rootId, (string?)entry.Attribute(w15 + "paraIdParent"));
            }
            var mode = Assert.Single(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "compatSetting"),
                item => item.Attribute(W + "name")?.Value == "compatibilityMode");
            Assert.Equal("15", mode.Attribute(W + "val")?.Value);
        });
    }

    [Theory]
    [InlineData("mismatched-end")]
    [InlineData("second-has-reply")]
    public Task SameCellRangeRepliesRejectUnprovedGeometry(string boundary)
        => CheckRangeReplyFallback(boundary, rootFirst: false, cell: true);

    [Fact]
    public Task RootFirstSameCellRangeRepliesRejectOutOfOrderEnds()
        => CheckRangeReplyFallback("wrong-end-order", rootFirst: true, cell: true);

    [Fact]
    public Task OrdinaryBodyRangeRepliesRejectPartiallyReversedEnds()
        => CheckRangeReplyFallback("partial-reverse", rootFirst: true, cell: false);

    [Fact]
    public Task SameCellRangeRepliesRejectPartiallyReversedEnds()
        => CheckRangeReplyFallback("partial-reverse", rootFirst: true, cell: true);

    [Fact]
    public Task OrdinaryBodyRangeRepliesPreserveOneInteriorTab()
        => CheckRangeRepliesWithInteriorTab(cell: false, styled: false);

    [Fact]
    public Task SameCellRangeRepliesPreserveOneInteriorTab()
        => CheckRangeRepliesWithInteriorTab(cell: true, styled: false);

    [Fact]
    public Task SameCellRangeRepliesPreserveStyledSelectionWithInteriorTab()
        => CheckRangeRepliesWithInteriorTab(cell: true, styled: true);

    [Fact]
    public Task SameCellRangeRepliesPreserveTwoSpacedTabsInStyledSelection()
        => CheckRangeRepliesWithInteriorTabs("two-spaced-tabs", cell: true, styled: true, tabCount: 2, end: 23);

    private static Task CheckRangeRepliesWithInteriorTab(bool cell, bool styled)
        => CheckRangeRepliesWithInteriorTabs(styled ? "styled-interior-tab" : "interior-tab",
            cell, styled, tabCount: 1, end: 16);

    private static async Task CheckRangeRepliesWithInteriorTabs(string boundary, bool cell, bool styled,
        int tabCount, int end)
    {
        using var source = TwoRangeReplies(false, boundary, styled, rootFirst: false, cell);
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Equal(new[] { "Second", "Reply", "Root" }, annotations.Annotations.Select(comment => comment.Author));
            Assert.All(annotations.Annotations, comment =>
            {
                Assert.Equal(new DocumentPosition(0, 0), comment.Start);
                Assert.Equal(new DocumentPosition(0, end), comment.End);
            });

            using var zip = ZipFile.OpenRead(path);
            AssertOpenThreadLinks(zip, ["Second", "Reply"]);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var directRuns = document.Descendants(W + "tc").FirstOrDefault() ?? Assert.IsType<XElement>(document.Root);
            var tabs = directRuns.Descendants(W + "r").Elements(W + "tab").ToArray();
            Assert.Equal(tabCount, tabs.Length);
            if (tabCount == 2)
            {
                var intervening = Assert.IsType<XElement>(tabs[0].Parent).ElementsAfterSelf().TakeWhile(run => run != tabs[1].Parent);
                Assert.Equal("middle", string.Concat(intervening.Select(run => run.Element(W + "t")?.Value)));
            }
            if (styled)
            {
                var runs = document.Descendants(W + "r").Where(run => run.Element(W + "t") is not null).ToArray();
                var bold = Assert.Single(runs, run => (string?)run.Element(W + "rPr")?.Element(W + "b")?.Attribute(W + "val") == "1");
                Assert.Equal("Nor", bold.Element(W + "t")?.Value);
                var italic = Assert.Single(runs, run => (string?)run.Element(W + "rPr")?.Element(W + "i")?.Attribute(W + "val") == "1");
                Assert.Equal("text", italic.Element(W + "t")?.Value);
            }
        });
    }

    [Theory]
    [InlineData("leading-tab")]
    [InlineData("trailing-tab")]
    [InlineData("repeated-tab")]
    public Task OrdinaryBodyRangeRepliesRejectOtherTabPositions(string boundary)
        => CheckRangeReplyFallback(boundary, rootFirst: false, cell: false);

    [Fact]
    public Task SameCellRangeRepliesRejectTwoInteriorTabs()
        => CheckRangeReplyFallback("repeated-tab", rootFirst: false, cell: true);

    [Fact]
    public Task SameCellRangeRepliesRejectThreeSpacedTabs()
        => CheckRangeReplyFallback("three-spaced-tabs", rootFirst: false, cell: true);

    [Fact]
    public Task OrdinaryBodyRangeRepliesRejectTwoSpacedTabs()
        => CheckRangeReplyFallback("two-spaced-tabs", rootFirst: false, cell: false);

    [Fact]
    public Task SameCellRangeRepliesRejectTabInsideStyledSpan()
        => CheckRangeReplyFallback("nested-styled-tab", rootFirst: false, cell: true);

    private static async Task CheckRangeReplyFallback(string boundary, bool rootFirst, bool cell)
    {
        var styled = rootFirst || boundary == "nested-styled-tab";
        using var source = TwoRangeReplies(false, boundary, styled, rootFirst, cell);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("parent-name", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var fallback = TwoRangeReplies(false, boundary, styled, rootFirst, cell);
        await DocumentOutputAssertions.Inspect(await Convert(fallback, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Null(zip.GetEntry("word/commentsExtended.xml"));
        });
    }

    private static MemoryStream TwoRangeReplies(bool resolved, string boundary, bool styled, bool rootFirst, bool cell)
    {
        const string justified = """<style:style style:name="J" style:family="paragraph"><style:paragraph-properties fo:text-align="justify"/></style:style>""";
        var value = resolved ? "true" : "false";
        var root = ResolvedAnnotation("root", value, "<dc:creator>Root</dc:creator><text:p>Root.</text:p>");
        var markers = rootFirst ? End("root") + End("second") + End("reply")
            : End("second") + (boundary == "mismatched-end" ? "x" : "") + End("reply") + End("root");
        if (boundary == "wrong-end-order") { markers = End("second") + End("root") + End("reply"); }
        if (boundary == "reverse-ends")
        {
            markers = rootFirst ? End("reply") + End("second") + End("root") : End("root") + End("reply") + End("second");
        }
        if (boundary == "partial-reverse") { markers = End("reply") + End("root") + End("second"); }
        var extra = boundary == "second-has-reply" ? Reply("Nested").Replace("'root'", "'second'", StringComparison.Ordinal) : "";
        const string styles = """
            <style:style style:name="Strong" style:family="text"><style:text-properties fo:font-weight="bold"/></style:style>
            <style:style style:name="Emphasis" style:family="text"><style:text-properties fo:font-style="italic"/></style:style>
            """;
        var selection = boundary switch
        {
            "interior-tab" => "North<text:tab/>range text",
            "leading-tab" => "<text:tab/>North range text",
            "trailing-tab" => "North range text<text:tab/>",
            "repeated-tab" => "North<text:tab/><text:tab/>range text",
            "two-spaced-tabs" => "North<text:tab/>middle<text:tab/>range text",
            "three-spaced-tabs" => "North<text:tab/>middle<text:tab/>center<text:tab/>range text",
            _ => "North range text"
        };
        if (boundary == "styled-interior-tab" || boundary == "two-spaced-tabs" && styled)
        {
            var middle = boundary == "two-spaced-tabs" ? "middle<text:tab/>" : "";
            selection = "<text:span text:style-name='Strong'>Nor</text:span>th<text:tab/>" + middle
                + "range <text:span text:style-name='Emphasis'>text</text:span>";
        }
        else if (boundary == "nested-styled-tab")
        {
            selection = "<text:span text:style-name='Strong'>North<text:tab/>range</text:span> text";
        }
        else if (styled)
        {
            selection = rootFirst
                ? "North <text:span text:style-name='Strong'>range</text:span>"
                    + (resolved ? "<text:span text:style-name='Emphasis'> text</text:span>" : " text")
                : "<text:span text:style-name='Strong'>North</text:span>"
                    + (resolved ? "<text:span text:style-name='Emphasis'> range</text:span> text" : " range text");
        }
        var replies = Reply("Second") + Reply("Reply");
        var starts = rootFirst ? root + replies : replies + root;
        var paragraph = "<text:p>" + starts + selection + markers + extra + "</text:p>";
        var lead = resolved ? """<text:p text:style-name="J">Justified lead.</text:p>""" : "";
        var source = TextDocumentConversionTests.Package(lead + (cell ? CellCommentThread(paragraph, "") : paragraph),
            justified + (styled ? styles : ""), "");
        if (resolved)
        {
            var policy = DocumentSettingsTests.Item("JustifyLinesWithShrinking", "boolean", "true");
            DocumentSettingsTests.AddSettings(source, DocumentSettingsTests.Group("configuration-settings", policy));
        }
        return source;

        string Reply(string author) => ResolvedAnnotation(author.ToLowerInvariant(), value, $"<dc:creator>{author}</dc:creator><text:p>{author}.</text:p>")
            .Replace("loext:resolved=", "loext:parent-name='root' loext:resolved=", StringComparison.Ordinal);

        static string End(string name) => $"""<office:annotation-end office:name="{name}"/>""";
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task SameCellRangeRepliesPreserveThreeBindings(bool rootFirst, bool reverseEnds)
        => CheckThreeCellRangeReplies(rootFirst, reverseEnds, tab: false);

    [Fact]
    public Task ThreeSameCellRangeRepliesPreserveOneInteriorTab()
        => CheckThreeCellRangeReplies(rootFirst: false, reverseEnds: true, tab: true);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task ThreeSameCellRangeRepliesPreserveOneInteriorLineBreak(bool rootFirst, bool reverseEnds)
        => CheckRangeReplyBindings(3, cell: true, rootFirst, reverseEnds, control: "line-break", plain: false);

    private static Task CheckThreeCellRangeReplies(bool rootFirst, bool reverseEnds, bool tab)
        => CheckRangeReplyBindings(3, cell: true, rootFirst, reverseEnds, control: tab ? "tab" : null, plain: false);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public Task OrdinaryBodyRangeRepliesPreserveThreeBindings(bool rootFirst, bool reverseEnds)
        => CheckRangeReplyBindings(3, cell: false, rootFirst, reverseEnds, control: null, plain: true);

    [Theory]
    [InlineData(4, true, false)]
    [InlineData(4, false, true)]
    [InlineData(6, false, false)]
    [InlineData(8, true, true)]
    public Task OrdinaryBodyRangeRepliesPreserveLargerThreadBindings(int count, bool rootFirst, bool reverseEnds)
        => CheckRangeReplyBindings(count, cell: false, rootFirst, reverseEnds, control: null, plain: true);

    [Theory]
    [InlineData(4, false, false)]
    [InlineData(9, true, false)]
    [InlineData(8, true, true)]
    public Task LargerBodyRangeRepliesRejectUnqualifiedSelectionOrOrdering(int count, bool plain, bool splitEnds)
        => CheckRangeReplyFallback(count, cell: false, splitEnds, tabMarkup: "", plain);

    [Fact]
    public Task ThreeBodyRangeRepliesRejectAnInteriorTab()
        => CheckRangeReplyFallback(3, cell: false, splitEnds: false, tabMarkup: "<text:tab/>", plain: true);

    [Theory]
    [InlineData(true, false, "Root")]
    [InlineData(false, true, "Reply")]
    [InlineData(true, true, "Root", "Second")]
    [InlineData(false, false, "Reply 4", "Third", "Second", "Reply")]
    public Task OrdinaryBodyRangeRepliesPreserveIndividualResolution(bool rootFirst, bool reverseEnds, params string[] resolved)
        => CheckRangeReplyBindings(4, cell: false, rootFirst, reverseEnds, control: null, plain: true, resolved, RangeReplyLayout.Modern);

    [Theory]
    [InlineData(true, false, "Reply 4", "Second")]
    [InlineData(false, true, "Root", "Second")]
    public Task OrdinaryBodyRangeRepliesPreserveIndividualResolutionInMode14(bool rootFirst, bool reverseEnds, params string[] resolved)
        => CheckRangeReplyBindings(4, cell: false, rootFirst, reverseEnds, control: null, plain: true, resolved, RangeReplyLayout.Legacy);

    [Theory]
    [InlineData(4, false, false)]
    [InlineData(3, false, true)]
    [InlineData(5, false, true)]
    [InlineData(3, true, true)]
    public async Task MixedRangeRepliesOutsideQualifiedBodyProfileKeepLossDiagnostic(int count, bool cell, bool modern)
    {
        using var source = RangeReplyPackage(RangeReplyAuthors(count), cell, rootFirst: true, reverseEnds: false,
            splitEnds: false, tabMarkup: "", plain: true, ["Root", "Second"], modern ? RangeReplyLayout.Modern : RangeReplyLayout.LegacyConflict);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(cell ? "resolved annotation" : "parent-name", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    private static Task CheckRangeReplyBindings(int count, bool cell, bool rootFirst, bool reverseEnds, string? control, bool plain)
        => CheckRangeReplyBindings(count, cell, rootFirst, reverseEnds, control, plain, [], RangeReplyLayout.Default);

    private static async Task CheckRangeReplyBindings(int count, bool cell, bool rootFirst, bool reverseEnds, string? control, bool plain,
        string[] resolved, RangeReplyLayout layout)
    {
        var authors = RangeReplyAuthors(count);
        using var source = RangeReplyPackage(authors, cell, rootFirst, reverseEnds, splitEnds: false,
            tabMarkup: control is null ? "" : $"<text:{control}/>", plain, resolved, layout);
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Equal(count + 1, annotations.Annotations.Count);
            Assert.All(annotations.Annotations, comment =>
            {
                Assert.Equal(new DocumentPosition(0, 0), comment.Start);
                Assert.Equal(new DocumentPosition(0, control is null ? 16 : 17), comment.End);
            });
            using var zip = ZipFile.OpenRead(path);
            AssertThreadLinks(zip, authors, resolved);
            if (layout == RangeReplyLayout.Legacy)
            {
                var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
                Assert.Equal("1", settings.Descendants(W + "noLeading").Single().Attribute(W + "val")?.Value);
                var mode = Assert.Single(settings.Descendants(W + "compatSetting"),
                    item => item.Attribute(W + "name")?.Value == "compatibilityMode");
                Assert.Equal("14", mode.Attribute(W + "val")?.Value);
            }
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            Assert.Equal(control == "tab" ? 1 : 0, document.Descendants(W + "r").Elements(W + "tab").Count());
            Assert.Equal(control == "line-break" ? 1 : 0, document.Descendants(W + "r").Elements(W + "br").Count());
        });
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public Task ThreeRangeRepliesRejectUnqualifiedScopeOrOrder(bool cell, bool splitEnds, bool extraReply)
        => CheckRangeReplyFallback(extraReply ? 4 : 3, cell, splitEnds, tabMarkup: "", plain: false);

    [Fact]
    public Task ThreeSameCellRangeRepliesRejectTwoInteriorTabs()
        => CheckRangeReplyFallback(3, cell: true, splitEnds: false, tabMarkup: "<text:tab/>x<text:tab/>", plain: false);

    [Theory]
    [InlineData(false, "<text:line-break/>")]
    [InlineData(true, "<text:line-break/>x<text:tab/>")]
    [InlineData(true, "<text:line-break/>x<text:line-break/>")]
    public Task ThreeRangeRepliesRejectUnqualifiedInteriorLineBreaks(bool cell, string markup)
        => CheckRangeReplyFallback(3, cell, splitEnds: false, tabMarkup: markup, plain: false);

    [Fact]
    public Task ThreeResolvedSameCellRangeRepliesRejectAnInteriorLineBreak()
        => CheckRangeReplyFallback(3, cell: true, splitEnds: false, tabMarkup: "<text:line-break/>", plain: false,
            ["Root", "Reply", "Second", "Third"]);

    private static Task CheckRangeReplyFallback(int count, bool cell, bool splitEnds, string tabMarkup, bool plain)
        => CheckRangeReplyFallback(count, cell, splitEnds, tabMarkup, plain, []);

    private static async Task CheckRangeReplyFallback(int count, bool cell, bool splitEnds, string tabMarkup, bool plain,
        string[] resolved)
    {
        var authors = RangeReplyAuthors(count);
        using var source = RangeReplyPackage(authors, cell, rootFirst: true, reverseEnds: false, splitEnds, tabMarkup, plain, resolved, RangeReplyLayout.Default);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(resolved.Length == 0 ? "parent-name" : "resolved annotation",
            Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var fallback = RangeReplyPackage(authors, cell, rootFirst: true, reverseEnds: false, splitEnds, tabMarkup, plain, resolved, RangeReplyLayout.Default);
        await DocumentOutputAssertions.Inspect(await Convert(fallback, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Null(zip.GetEntry("word/commentsExtended.xml"));
        });
    }

    private static string[] RangeReplyAuthors(int count)
        => [.. Enumerable.Range(4, count - 3).Reverse().Select(index => $"Reply {index}"), "Third", "Second", "Reply"];

    private static MemoryStream RangeReplyPackage(string[] authors, bool cell, bool rootFirst, bool reverseEnds, bool splitEnds,
        string tabMarkup, bool plain, string[] resolved, RangeReplyLayout layout)
    {
        var starts = rootFirst ? authors.Prepend("Root").ToArray() : authors.Append("Root").ToArray();
        var markers = reverseEnds ? starts.Reverse().ToArray() : starts.ToArray();
        if (splitEnds) { (markers[1], markers[2]) = (markers[2], markers[1]); }
        var selection = plain ? "North ra" + tabMarkup + "nge text"
            : "<text:span text:style-name='Strong'>North</text:span> ra" + tabMarkup
                + "nge <text:span text:style-name='Emphasis'>text</text:span>";
        var hasLayout = layout != RangeReplyLayout.Default;
        var firstTag = hasLayout && !cell ? "<text:p text:style-name='J'>" : "<text:p>";
        var paragraph = firstTag + string.Concat(starts.Select(Annotation)) + selection
            + string.Concat(markers.Select(name => $"<office:annotation-end office:name='{name}'/>")) + "</text:p>";
        const string styles = """
            <style:style style:name="Strong" style:family="text"><style:text-properties fo:font-weight="bold"/></style:style>
            <style:style style:name="Emphasis" style:family="text"><style:text-properties fo:font-style="italic"/></style:style>
            """;
        const string justified = """<style:style style:name="J" style:family="paragraph"><style:paragraph-properties fo:text-align="justify"/></style:style>""";
        var body = cell ? CellCommentThread(paragraph, "") : paragraph;
        if (cell && hasLayout) { body = "<text:p text:style-name='J'>Justified lead.</text:p>" + body; }
        var input = TextDocumentConversionTests.Package(body, hasLayout ? styles + justified : styles, "");
        if (hasLayout)
        {
            var policy = DocumentSettingsTests.Item("JustifyLinesWithShrinking", "boolean", layout == RangeReplyLayout.Legacy ? "false" : "true");
            if (layout is RangeReplyLayout.Legacy or RangeReplyLayout.LegacyConflict) { policy += DocumentSettingsTests.Item("AddExternalLeading", "boolean", "false"); }
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", policy));
        }
        return input;

        string Annotation(string author)
        {
            var state = resolved.Contains(author) ? "true" : "false";
            var annotation = ResolvedAnnotation(author, state, $"<dc:creator>{author}</dc:creator><text:p>{author}.</text:p>");
            return author == "Root" ? annotation
                : annotation.Replace("loext:resolved=", "loext:parent-name='Root' loext:resolved=", StringComparison.Ordinal);
        }
    }

    private enum RangeReplyLayout { Default, Modern, LegacyConflict, Legacy }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task BodyRangeReplyPreservesOneUnsharedEdge(bool sameStart, bool rootStartsFirst, bool rootEndsFirst)
    {
        using var source = UnequalRangeReply(sameStart, rootStartsFirst, rootEndsFirst, splitBoth: false);
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            Assert.Equal(2, annotations.Annotations.Count);
            var root = Assert.Single(annotations.Annotations, note => note.Author == "Root");
            var reply = Assert.Single(annotations.Annotations, note => note.Author == "Reply");
            Assert.Equal(new DocumentPosition(0, sameStart || rootStartsFirst ? 0 : 7), root.Start);
            Assert.Equal(new DocumentPosition(0, sameStart || !rootStartsFirst ? 0 : 7), reply.Start);
            Assert.Equal(new DocumentPosition(0, sameStart ? rootEndsFirst ? 6 : 13 : 13), root.End);
            Assert.Equal(new DocumentPosition(0, sameStart ? rootEndsFirst ? 13 : 6 : 13), reply.End);
            using var zip = ZipFile.OpenRead(path);
            AssertOpenThreadLinks(zip, ["Reply"]);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoUnsharedEdgesRetainParentLossDiagnostic(bool rootStartsFirst)
    {
        using var source = UnequalRangeReply(sameStart: false, rootStartsFirst, rootEndsFirst: true, splitBoth: true);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("parent-name", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    private static MemoryStream UnequalRangeReply(bool sameStart, bool rootStartsFirst, bool rootEndsFirst, bool splitBoth)
    {
        const string rootName = "__Annotation__1_5";
        const string replyName = "__Annotation__2_5";
        var root = ResolvedAnnotation(rootName, "false", "<dc:creator>Root</dc:creator><text:p>Root body.</text:p>");
        var reply = ResolvedAnnotation(replyName, "false", "<dc:creator>Reply</dc:creator><text:p>Reply body.</text:p>")
            .Replace("loext:resolved=", $"loext:parent-name='{rootName}' loext:resolved=", StringComparison.Ordinal);
        var rootEnd = $"<office:annotation-end office:name='{rootName}'/>";
        var replyEnd = $"<office:annotation-end office:name='{replyName}'/>";
        var starts = (rootStartsFirst ? root : reply) + (sameStart ? "" : "Before ") + (rootStartsFirst ? reply : root);
        var ends = (rootEndsFirst ? rootEnd : replyEnd) + (sameStart || splitBoth ? " behind" : "") + (rootEndsFirst ? replyEnd : rootEnd);
        return TextDocumentConversionTests.Package("<text:p>" + starts + "shared" + ends + "</text:p>", "", "");
    }

    private static void AssertOpenThreadLinks(ZipArchive zip, string[] replyAuthors)
        => AssertThreadLinks(zip, replyAuthors, []);

    private static void AssertThreadLinks(ZipArchive zip, string[] replyAuthors, string[] resolved)
    {
        XNamespace w14 = "http://schemas.microsoft.com/office/word/2010/wordml";
        XNamespace w15 = "http://schemas.microsoft.com/office/word/2012/wordml";
        var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
        var root = Assert.Single(comments, comment => comment.Attribute(W + "author")?.Value == "Root");
        var rootId = root.Elements(W + "p").Last().Attribute(w14 + "paraId")?.Value;
        Assert.NotNull(rootId);
        var ids = replyAuthors.Select(author => Assert.Single(comments, comment => comment.Attribute(W + "author")?.Value == author)
            .Elements(W + "p").Last().Attribute(w14 + "paraId")?.Value).ToArray();
        Assert.All(ids, Assert.NotNull);
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.DoesNotContain(rootId, ids);
        var entries = TextDocumentConversionTests.Read(zip, "word/commentsExtended.xml").Descendants(w15 + "commentEx").ToArray();
        var rootEntry = entries.SingleOrDefault(entry => entry.Attribute(w15 + "paraId")?.Value == rootId);
        if (resolved.Contains("Root"))
        {
            Assert.NotNull(rootEntry);
            Assert.Equal("1", rootEntry.Attribute(w15 + "done")?.Value);
            Assert.Null(rootEntry.Attribute(w15 + "paraIdParent"));
        }
        else { Assert.Null(rootEntry); }
        var replyEntries = entries.Where(entry => entry != rootEntry).ToArray();
        Assert.Equal(ids, replyEntries.Select(entry => entry.Attribute(w15 + "paraId")?.Value));
        for (var index = 0; index < replyEntries.Length; index++)
        {
            var entry = replyEntries[index];
            Assert.Equal(rootId, entry.Attribute(w15 + "paraIdParent")?.Value);
            Assert.Equal(resolved.Contains(replyAuthors[index]) ? "1" : null, entry.Attribute(w15 + "done")?.Value);
        }
    }

    [Fact]
    public Task ResolvedPointPairUsesAnAlreadySelectedModernLayout() => CheckResolvedThreadInModernLayout("modern", ["Root", "Reply"], false);

    [Fact]
    public Task ResolvedRangePairUsesAnAlreadySelectedModernLayout() => CheckResolvedThreadInModernLayout("range", ["Reply", "Root"], false);

    [Fact]
    public Task ResolvedPointSiblingsUseAnAlreadySelectedModernLayout()
        => CheckResolvedThreadInModernLayout("two-resolved-replies", ["Root", "Reply", "Second"], false);

    [Fact]
    public Task ResolvedCellPointPairUsesAnAlreadySelectedModernLayout()
        => CheckResolvedThreadInModernLayout("modern", ["Root", "Reply"], true);

    [Fact]
    public Task ResolvedCellPointSiblingsUseAnAlreadySelectedModernLayout()
        => CheckResolvedThreadInModernLayout("two-resolved-replies", ["Root", "Reply", "Second"], true);

    [Fact]
    public Task ResolvedCellReplyFirstRangeUsesAnAlreadySelectedModernLayout()
        => CheckResolvedThreadInModernLayout("range", ["Reply", "Root"], true);

    [Fact]
    public Task ResolvedCellRootFirstRangeUsesAnAlreadySelectedModernLayout()
        => CheckResolvedThreadInModernLayout("root-first-range", ["Root", "Reply"], true);

    [Fact]
    public Task ThreeResolvedBodyPointRepliesUseAnAlreadySelectedModernLayout()
        => CheckResolvedThreadInModernLayout("three-resolved-replies", ["Root", "Reply", "Second", "Third"], false);

    [Fact]
    public Task ThreeResolvedCellPointRepliesUseAnAlreadySelectedModernLayout()
        => CheckResolvedThreadInModernLayout("three-resolved-replies", ["Root", "Reply", "Second", "Third"], true);

    private static async Task CheckResolvedThreadInModernLayout(string boundary, string[] authors, bool cell)
    {
        var range = boundary is "range" or "root-first-range";
        using var source = range ? ResolvedRangeThread("modern", cell, boundary == "root-first-range") : ResolvedPointThread(boundary, cell);
        await DocumentOutputAssertions.Inspect(await Convert(source), path =>
        {
            var annotations = DocumentAnnotations.Read(path);
            Assert.Empty(annotations.Errors);
            var thread = annotations.Annotations.Where(comment => comment.Author != "Independent").ToArray();
            Assert.Equal(authors, thread.Select(comment => comment.Author));
            Assert.All(thread, comment =>
            {
                Assert.Equal(new DocumentPosition(cell ? 1 : 0, range ? 0 : 6), comment.Start);
                Assert.Equal(range ? new DocumentPosition(cell ? 1 : 0, 16) : (DocumentPosition?)null, comment.End);
            });

            using var zip = ZipFile.OpenRead(path);
            XNamespace w14 = "http://schemas.microsoft.com/office/word/2010/wordml";
            XNamespace w15 = "http://schemas.microsoft.com/office/word/2012/wordml";
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            var root = Assert.Single(comments, comment => comment.Attribute(W + "author")?.Value == "Root");
            Assert.Null(root.Elements(W + "p").First().Attribute(w14 + "paraId"));
            var rootId = root.Elements(W + "p").Last().Attribute(w14 + "paraId")?.Value;
            var ids = authors.Select(author => Assert.Single(comments, comment => comment.Attribute(W + "author")?.Value == author)
                .Elements(W + "p").Last().Attribute(w14 + "paraId")?.Value).ToArray();
            Assert.All(ids, Assert.NotNull);
            Assert.Equal(authors.Length, ids.Distinct().Count());
            var entries = TextDocumentConversionTests.Read(zip, "word/commentsExtended.xml").Descendants(w15 + "commentEx").ToArray();
            Assert.Equal(authors.Length, entries.Length);
            if (!range) { Assert.Equal(ids, entries.Select(entry => entry.Attribute(w15 + "paraId")?.Value)); }
            foreach (var id in ids)
            {
                var entry = Assert.Single(entries, item => item.Attribute(w15 + "paraId")?.Value == id);
                Assert.Equal("1", entry.Attribute(w15 + "done")?.Value);
                Assert.Equal(id == rootId ? null : rootId, entry.Attribute(w15 + "paraIdParent")?.Value);
            }
            var mode = Assert.Single(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "compatSetting"),
                item => item.Attribute(W + "name")?.Value == "compatibilityMode");
            Assert.Equal("15", mode.Attribute(W + "val")?.Value);
        });
    }

    [Theory]
    [InlineData("default-mode")]
    [InlineData("legacy-leading")]
    [InlineData("later-justification")]
    [InlineData("later-positive-zone")]
    [InlineData("later-drawing")]
    [InlineData("mixed-resolution")]
    [InlineData("mixed-second-reply")]
    [InlineData("four-resolved-replies")]
    public async Task ResolvedThreadFallbackReportsTheParentAttributeAtItsSource(string boundary)
    {
        using var strict = ResolvedPointThread(boundary);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, strictSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("parent-name", Assert.Single(strictSink.Diagnostics).Message, StringComparison.Ordinal);

        using var lossy = ResolvedPointThread(boundary);
        var lossySink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, lossySink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            XNamespace w15 = "http://schemas.microsoft.com/office/word/2012/wordml";
            var state = Assert.Single(TextDocumentConversionTests.Read(zip, "word/commentsExtended.xml").Descendants(w15 + "commentEx"));
            Assert.Equal("1", state.Attribute(w15 + "done")?.Value);
            Assert.Null(state.Attribute(w15 + "paraIdParent"));
        });
        Assert.Contains(lossySink.Diagnostics, item => item.Message.Contains("parent-name", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("mixed-resolution")]
    [InlineData("legacy-leading")]
    public async Task ResolvedRangeFallbackReportsTheParentAttributeAtItsSource(string boundary)
    {
        using var source = ResolvedRangeThread(boundary);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("parent-name", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    private static MemoryStream ResolvedRangeThread(string boundary) => ResolvedRangeThread(boundary, false, false);

    private static MemoryStream ResolvedRangeThread(string boundary, bool cell, bool rootFirst)
    {
        const string justified = """<style:style style:name="J" style:family="paragraph"><style:paragraph-properties fo:text-align="justify"/></style:style>""";
        var body = CoextensiveReply(rootFirst ? "root-first" : "ordinary")
            .Replace("<text:p><office:annotation", """<text:p text:style-name="J"><office:annotation""", StringComparison.Ordinal)
            .Replace(""" office:name="root">""", """
                 office:name="root" xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" loext:resolved="true">
                """, StringComparison.Ordinal);
        if (boundary != "mixed-resolution") { body = body.Replace("loext:resolved='false'", "loext:resolved='true'", StringComparison.Ordinal); }
        if (cell)
        {
            if (!rootFirst)
            {
                const string rootEnd = """<office:annotation-end office:name="root"/>""";
                const string replyEnd = """<office:annotation-end office:name="reply"/>""";
                body = body.Replace(rootEnd + replyEnd, replyEnd + rootEnd, StringComparison.Ordinal);
            }
            body = """<text:p text:style-name="J">Justified lead.</text:p>""" + CellCommentThread(body, "");
        }
        var input = TextDocumentConversionTests.Package(body, justified, "");
        var policy = DocumentSettingsTests.Item("JustifyLinesWithShrinking", "boolean", "true");
        if (boundary == "legacy-leading") { policy += DocumentSettingsTests.Item("AddExternalLeading", "boolean", "false"); }
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", policy));
        return input;
    }

    [Theory]
    [InlineData("legacy-leading")]
    [InlineData("later-positive-zone")]
    [InlineData("later-drawing")]
    public async Task ResolvedCellPointPairRequiresAnEarlyMode15Certificate(string boundary)
    {
        using var source = ResolvedPointThread(boundary, true);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("resolved annotation", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    private static MemoryStream ResolvedPointThread(string boundary) => ResolvedPointThread(boundary, false);

    private static MemoryStream ResolvedPointThread(string boundary, bool cell)
    {
        const string extension = "xmlns:loext='urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0'";
        const string state = "loext:resolved='true'";
        const string justified = """<style:style style:name="J" style:family="paragraph"><style:paragraph-properties fo:text-align="justify"/></style:style>""";
        var root = Annotation("root", "<dc:creator>Root</dc:creator>", "<text:p>Root first.</text:p><text:p>Root last.</text:p>")
            .Replace("<office:annotation", $"<office:annotation {extension} {state}", StringComparison.Ordinal);
        var resolved = boundary == "mixed-resolution" ? "" : " " + state;
        var reply = Annotation(null, "<dc:creator>Reply</dc:creator>", "<text:p>Reply body.</text:p>")
            .Replace("<office:annotation", $"<office:annotation {extension}{resolved} loext:parent-name='root'", StringComparison.Ordinal);
        var second = reply.Replace("<dc:creator>Reply", "<dc:creator>Second", StringComparison.Ordinal);
        var third = reply.Replace("<dc:creator>Reply", "<dc:creator>Third", StringComparison.Ordinal);
        var extra = boundary switch
        {
            "two-resolved-replies" => second,
            "mixed-second-reply" => second.Replace(state, "", StringComparison.Ordinal),
            "three-resolved-replies" => second + third,
            "four-resolved-replies" => second + third + reply.Replace("<dc:creator>Reply", "<dc:creator>Fourth", StringComparison.Ordinal),
            _ => ""
        };
        var neighbor = Annotation("independent", "<dc:creator>Independent</dc:creator>", "<text:p>Independent note.</text:p>");
        var firstTag = cell || boundary == "later-justification" ? "<text:p>" : """<text:p text:style-name="J">""";
        var suffix = boundary switch
        {
            "later-justification" => """<text:p text:style-name="J">Later justification.</text:p>""",
            "later-positive-zone" => """<text:p text:style-name="Zone">Later paragraph with a zone.</text:p>""",
            "later-drawing" => """<text:p><draw:rect draw:style-name="G" text:anchor-type="as-char" svg:width="12pt" svg:height="6pt"/></text:p>""",
            _ => ""
        };
        var body = firstTag + "before" + root + reply + extra + " follows " + neighbor + "</text:p>";
        if (cell) { body = """<text:p text:style-name="J">Justified lead.</text:p>""" + CellCommentThread(body, ""); }
        body += suffix;
        var automatic = justified + (boundary switch
        {
            "later-positive-zone" => """
                <style:style style:name="Zone" style:family="paragraph">
                    <style:text-properties fo:hyphenate="true" xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" loext:hyphenation-zone="720"/>
                </style:style>
                """,
            "later-drawing" => """
                <style:style style:name="G" style:family="graphic"><style:graphic-properties style:vertical-rel="baseline" style:vertical-pos="bottom" draw:fill="solid" draw:fill-color="#22CC55" draw:stroke="none"/></style:style>
                """,
            _ => ""
        });
        var input = TextDocumentConversionTests.Package(body, automatic, "");
        if (boundary != "default-mode")
        {
            var policy = DocumentSettingsTests.Item("JustifyLinesWithShrinking", "boolean", "true");
            if (boundary == "legacy-leading")
            { policy += DocumentSettingsTests.Item("AddExternalLeading", "boolean", "false"); }
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", policy));
        }
        return input;
    }

    private static string PointReply(string boundary)
    {
        var root = Annotation("root", "<dc:creator>Root</dc:creator>", "<text:p>Root first.</text:p><text:p>Root last.</text:p>");
        var parent = boundary == "wrong-parent" ? "independent" : "root";
        var reply = Annotation(boundary == "named-reply" ? "reply" : null, "<dc:creator>Reply</dc:creator>", "<text:p>Reply body.</text:p>")
            .Replace("<office:annotation", $"<office:annotation xmlns:loext='urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0' loext:parent-name='{parent}'",
                StringComparison.Ordinal);
        var neighbor = Annotation("independent", "<dc:creator>Independent</dc:creator>", "<text:p>Independent note.</text:p>");
        var middle = boundary == "separated" ? " " : "";
        var end = boundary == "ranged-root" ? """<office:annotation-end office:name="root"/>""" : "";
        var extra = boundary switch
        {
            "second-reply" => reply.Replace("<dc:creator>Reply", "<dc:creator>Second", StringComparison.Ordinal),
            "ambiguous-root" => root,
            _ => ""
        };
        var second = reply.Replace("<dc:creator>Reply", "<dc:creator>Second", StringComparison.Ordinal)
            .Replace("Reply body.", "Second body.", StringComparison.Ordinal);
        var third = reply.Replace("<dc:creator>Reply", "<dc:creator>Third", StringComparison.Ordinal)
            .Replace("Reply body.", "Third body.", StringComparison.Ordinal);
        var consecutive = boundary switch
        {
            "siblings" => second,
            "third-same-point" => second + third,
            "fourth-same-point" => second + third + reply.Replace("<dc:creator>Reply", "<dc:creator>Fourth", StringComparison.Ordinal),
            _ => ""
        };
        return "<text:p>before" + root + middle + reply + consecutive + "follows" + end + extra + neighbor + "</text:p>";
    }

    private static string CoextensiveReply(string boundary)
    {
        var root = Annotation("root", "<dc:creator>Root</dc:creator>",
            "<text:p>Root first.</text:p><text:p>Root last.</text:p>");
        if (boundary == "styled-body") { root = root.Replace("Root last.", "<text:span>Root last.</text:span>", StringComparison.Ordinal); }
        var parent = boundary == "wrong-parent" ? "independent" : "root";
        var reply = Annotation("reply", "<dc:creator>Reply</dc:creator>", "<text:p>Reply body.</text:p>")
            .Replace("<office:annotation", $"<office:annotation xmlns:loext='urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0' loext:parent-name='{parent}' loext:resolved='false'",
                StringComparison.Ordinal);
        const string rootEnd = """<office:annotation-end office:name="root"/>""";
        const string replyEnd = """<office:annotation-end office:name="reply"/>""";
        var neighbor = Annotation("independent", "<dc:creator>Independent</dc:creator>", "<text:p>Independent note.</text:p>");
        var shared = reply + (boundary == "nonadjacent-start" ? "Prefix " : "") + root + "North range text" + rootEnd
            + (boundary == "nonadjacent-end" ? " suffix" : "") + replyEnd;
        if (boundary == "root-first") { shared = root + reply + "North range text" + rootEnd + replyEnd; }
        if (boundary == "reply-inside-root") { shared = root + "Left " + reply + "target" + replyEnd + " right" + rootEnd; }
        if (boundary == "point") { shared = root + "North range text" + rootEnd + reply; }
        if (boundary == "nested")
        {
            shared += reply.Replace("office:name=\"reply\"", "office:name=\"grandchild\"", StringComparison.Ordinal)
                .Replace("loext:parent-name='root'", "loext:parent-name='reply'", StringComparison.Ordinal);
        }
        if (boundary == "separate-story")
        {
            shared = reply + "North range text" + replyEnd + "<text:note text:note-class='footnote'><text:note-citation>1</text:note-citation>"
                + "<text:note-body><text:p>" + root + "note" + rootEnd + "</text:p></text:note-body></text:note>";
        }
        return "<text:p>" + shared + " " + neighbor + "follows.</text:p>";
    }

    private static string ResolvedAnnotation(string? name, string resolved, string body)
        => Annotation(name, "", body).Replace("<office:annotation",
            $"<office:annotation xmlns:loext='urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0' loext:resolved='{resolved}'",
            StringComparison.Ordinal);

    [Fact]
    public async Task RangesCrossParagraphsWithoutMovingTheirTextOrAuthors()
    {
        using var input = Source("<text:p>a" + Annotation("range", "<dc:creator>Author</dc:creator>", "<text:p>range body</text:p>")
            + "bc</text:p><text:p>de<office:annotation-end office:name=\"range\"/>f</text:p>");
        var output = await Convert(input);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors); var comment = Assert.Single(found.Annotations);
            Assert.Equal(new DocumentPosition(0, 1), comment.Start); Assert.Equal(new DocumentPosition(1, 2), comment.End);
            Assert.Equal("Author", comment.Author); Assert.Equal(new[] { "range body" }, comment.Paragraphs);
        });
    }

    [Fact]
    public async Task APointCommentInsideAPlainDeletionKeepsItsOwnHistoryAndBody()
    {
        const string change = "<text:change text:change-id=\"d\"/>";
        const string date = "2026-12-02T09:30:00";
        var historical = Annotation("historical", "<dc:creator>Reviewer</dc:creator><dc:date>" + date + "</dc:date>", "<text:p>historical body</text:p>");
        var outside = Annotation("outside", "", "<text:p>outside body</text:p>") + "kept<office:annotation-end office:name=\"outside\"/>";
        var definitions = DocumentDeletionTests.Deletion("<text:p>one " + historical + "two</text:p>");
        using var input = Source("<text:tracked-changes>" + definitions + "</text:tracked-changes><text:p>before |" + change + outside + "</text:p>");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(input, UnsupportedContentHandling.Strict, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var deletion = Assert.Single(document.Descendants(W + "del"));
            var reference = Assert.Single(deletion.Descendants(W + "commentReference"));
            Assert.Same(deletion, reference.Parent?.Parent);
            Assert.Empty(deletion.Descendants(W + "commentRangeStart"));
            Assert.Empty(deletion.Descendants(W + "commentRangeEnd"));
            Assert.Equal("one ", string.Concat(deletion.Descendants(W + "delText").TakeWhile(text => XNode.CompareDocumentOrder(text, reference) < 0).Select(text => text.Value)));
            Assert.Equal("one two", string.Concat(deletion.Descendants(W + "delText").Select(text => text.Value)));
            var id = (string?)reference.Attribute(W + "id");
            var liveReference = Assert.Single(document.Descendants(W + "commentReference"), item => !item.Ancestors(W + "del").Any());
            Assert.NotEqual(id, (string?)liveReference.Attribute(W + "id"));
            var rangeStart = Assert.Single(document.Descendants(W + "commentRangeStart"));
            var rangeEnd = Assert.Single(document.Descendants(W + "commentRangeEnd"));
            Assert.Equal((string?)liveReference.Attribute(W + "id"), (string?)rangeStart.Attribute(W + "id"));
            Assert.Equal((string?)liveReference.Attribute(W + "id"), (string?)rangeEnd.Attribute(W + "id"));
            Assert.Equal("kept", string.Concat(document.Descendants(W + "t").Where(text =>
                XNode.CompareDocumentOrder(rangeStart, text) < 0 && XNode.CompareDocumentOrder(text, rangeEnd) < 0).Select(text => text.Value)));
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml");
            Assert.Equal(2, comments.Descendants(W + "comment").Count());
            var body = Assert.Single(comments.Descendants(W + "comment"), comment => (string?)comment.Attribute(W + "id") == id);
            Assert.Equal("Reviewer", (string?)body.Attribute(W + "author"));
            Assert.Equal(date, (string?)body.Attribute(W + "date"));
            Assert.Equal("historical body", TextDocumentConversionTests.Text(body));
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(new[] { "before |kept" }, history.AcceptedParagraphs);
            Assert.Equal(new[] { "before |one twokept" }, history.RejectedParagraphs);
        });
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("one", "two<office:annotation-end office:name=\"historical\"/>", "onetwo")]
    [InlineData("one", "<office:annotation-end office:name=\"historical\"/>two", "onetwo")]
    [InlineData("one", "two<text:span> extra</text:span>", "onetwo extra")]
    [InlineData("one", "", "one")]
    [InlineData("", "two", "two")]
    public async Task UnsupportedHistoricalCommentAnchorsKeepDeletedText(string before, string after, string deleted)
    {
        var annotation = Annotation("historical", "", "<text:p>omitted body</text:p>");
        var definitions = DocumentDeletionTests.Deletion("<text:p>" + before + annotation + after + "</text:p>");
        var body = "<text:tracked-changes>" + definitions + "</text:tracked-changes><text:p>before<text:change text:change-id=\"d\"/>after</text:p>";
        using var strict = Source(body);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(strict))).Failure);
        using var lossy = Source(body);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Null(zip.GetEntry("word/comments.xml"));
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(new[] { "beforeafter" }, history.AcceptedParagraphs);
            Assert.Equal(new[] { "before" + deleted + "after" }, history.RejectedParagraphs);
        });
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Code == ConversionDiagnosticCode.UnsupportedContent
            && diagnostic.Message.Contains("annotation", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ANonemptyRangeCommentKeepsBothEndpointsInsideOneDeletion()
    {
        var historical = Annotation("historical", "<dc:creator>Reviewer</dc:creator>", "<text:p>historical body</text:p>");
        var definitions = DocumentDeletionTests.Deletion("<text:p>old " + historical + "selected"
            + "<office:annotation-end office:name=\"historical\"/> text</text:p>");
        using var input = Source("<text:tracked-changes>" + definitions + "</text:tracked-changes>"
            + "<text:p>before<text:change text:change-id=\"d\"/>after</text:p>");
        await DocumentOutputAssertions.Inspect(await Convert(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var deletion = Assert.Single(document.Descendants(W + "del"));
            var start = Assert.Single(deletion.Elements(W + "commentRangeStart"));
            var end = Assert.Single(deletion.Elements(W + "commentRangeEnd"));
            var reference = Assert.Single(deletion.Descendants(W + "commentReference"));
            Assert.Same(deletion, reference.Parent?.Parent);
            Assert.True(XNode.CompareDocumentOrder(end, reference) < 0);
            var id = (string?)start.Attribute(W + "id");
            Assert.Equal(id, (string?)end.Attribute(W + "id"));
            Assert.Equal(id, (string?)reference.Attribute(W + "id"));
            Assert.Equal("selected", string.Concat(deletion.Descendants(W + "delText").Where(text =>
                XNode.CompareDocumentOrder(start, text) < 0 && XNode.CompareDocumentOrder(text, end) < 0).Select(text => text.Value)));
            var comment = Assert.Single(TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment"));
            Assert.Equal(id, (string?)comment.Attribute(W + "id"));
            Assert.Equal("historical body", TextDocumentConversionTests.Text(comment));
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(new[] { "beforeafter" }, history.AcceptedParagraphs);
            Assert.Equal(new[] { "beforeold selected textafter" }, history.RejectedParagraphs);
        });
    }

    [Fact]
    public async Task AWriterBookmarkHelperDoesNotPullALiveCommentStartIntoADeletion()
    {
        const string name = "__Annotation__119_4132085771";
        var definitions = DocumentDeletionTests.Deletion("<text:p>old <text:bookmark text:name=\"" + name + "____ Copy 1\"/>selected</text:p>");
        var outside = Annotation(name, "", "<text:p>outside body</text:p>") + "kept<office:annotation-end office:name=\"" + name + "\"/>";
        using var input = Source("<text:tracked-changes>" + definitions + "</text:tracked-changes>"
            + "<text:p>before<text:change text:change-id=\"d\"/>" + outside + "</text:p>");
        await DocumentOutputAssertions.Inspect(await Convert(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var deletion = Assert.Single(document.Descendants(W + "del"));
            Assert.Single(deletion.Elements(W + "bookmarkStart"));
            var start = Assert.Single(document.Descendants(W + "commentRangeStart"));
            Assert.Same(deletion.Parent, start.Parent);
            Assert.True(XNode.CompareDocumentOrder(deletion, start) < 0);
            Assert.Equal("kept", string.Concat(document.Descendants(W + "t").Where(text =>
                XNode.CompareDocumentOrder(start, text) < 0).Select(text => text.Value)));
        });
    }

    [Theory]
    [InlineData("matched")]
    [InlineData("unmatched-name")]
    [InlineData("referenced")]
    [InlineData("independent-bookmark")]
    [InlineData("reused-deletion")]
    public async Task AWriterCrossingRangeRequiresOneMatchingUnreferencedHelper(string variant)
    {
        const string name = "__Annotation__119_4132085771";
        const string mark = "<text:change text:change-id=\"d\"/>";
        const string tail = " | Survivor";
        const string oldSelection = "Annotated words DeletedRight";
        var helper = (variant == "unmatched-name" ? "__Annotation__1_1" : name) + "____ Copy 1";
        var independent = variant == "independent-bookmark" ? "<text:bookmark text:name=\"Independent\"/>" : "";
        var definition = DocumentDeletionTests.Deletion("<text:p>DeletedLeft " + independent +
            "<text:bookmark text:name=\"" + helper + "\"/>" + oldSelection + "</text:p>");
        var outside = Annotation("outside", "", "<text:p>outside body</text:p>") + "Outside note<office:annotation-end office:name=\"outside\"/>";
        var crossing = Annotation(name, "<dc:creator>Reviewer</dc:creator><dc:date>2026-12-02T09:30:00</dc:date>", "<text:p>history body</text:p>");
        var body = "<text:tracked-changes>" + definition + "</text:tracked-changes><text:p>" + outside + ". Left | " + mark
            + crossing + "<text:s/>| Survivor<office:annotation-end office:name=\"" + name + "\"/>.<text:bookmark text:name=\"LiveBookmark\"/></text:p>";
        if (variant == "referenced")
        { body += "<text:p><text:bookmark-ref text:ref-name=\"" + helper + "\" text:reference-format=\"text\">cached</text:bookmark-ref></text:p>"; }
        if (variant == "reused-deletion") { body += "<text:p>again" + mark + "after</text:p>"; }
        using var input = Source(body);
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var matched = variant == "matched";
        await DocumentOutputAssertions.Inspect(await Convert(input, matched ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Equal(2, comments.Length);
            var comment = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == "history body");
            Assert.Equal("Reviewer", (string?)comment.Attribute(W + "author"));
            Assert.Equal("2026-12-02T09:30:00", (string?)comment.Attribute(W + "date"));
            var id = (string?)comment.Attribute(W + "id");
            XElement Anchor(string tag) => Assert.Single(document.Descendants(W + tag), a => (string?)a.Attribute(W + "id") == id);
            var start = Anchor("commentRangeStart");
            var end = Anchor("commentRangeEnd");
            Assert.Equal(matched, start.Ancestors(W + "del").Any());
            Assert.Empty(end.Ancestors(W + "del"));
            Assert.Empty(Anchor("commentReference").Ancestors(W + "del"));
            Assert.Equal(matched ? oldSelection + tail : tail, string.Concat(document.Descendants().Where(text =>
                (text.Name == W + "t" || text.Name == W + "delText") && XNode.CompareDocumentOrder(start, text) < 0
                && XNode.CompareDocumentOrder(text, end) < 0).Select(text => text.Value)));
            Assert.Contains(document.Descendants(W + "bookmarkStart"), b => (string?)b.Attribute(W + "name") == "LiveBookmark");
            if (matched)
            {
                Assert.Single(document.Descendants(W + "del"));
                Assert.DoesNotContain(document.Descendants(W + "bookmarkStart"), b => b.Ancestors(W + "del").Any());
                var revisions = DocumentRevisionHistory.Read(path);
                Assert.Empty(revisions.Errors);
                Assert.Equal(new[] { "Outside note. Left |  | Survivor." }, revisions.AcceptedParagraphs);
                Assert.Equal(new[] { "Outside note. Left | DeletedLeft Annotated words DeletedRight | Survivor." }, revisions.RejectedParagraphs);
            }
        });
        if (matched) { Assert.Empty(sink.Diagnostics); }
    }

    [Theory]
    [InlineData("matched")]
    [InlineData("swapped")]
    [InlineData("unmatched-name")]
    [InlineData("referenced-second-helper")]
    public async Task TwoWriterCrossingRangesBindBothUnreferencedHelpersByName(string variant)
    {
        const string outerName = "__Annotation__119_4132085771";
        const string innerName = "__Annotation__211_2007055014";
        const string helperSuffix = "____ Copy 1";
        var swapped = variant == "swapped";
        var matched = variant is "matched" or "swapped";
        var firstHelper = (swapped ? innerName : outerName) + helperSuffix;
        var secondHelper = (swapped ? outerName : variant == "unmatched-name" ? "__Annotation__1_1" : innerName) + helperSuffix;
        var definition = DocumentDeletionTests.Deletion("<text:p>DeletedLeft " + Helper(firstHelper) + "Annotated words "
            + Helper(secondHelper) + "DeletedRight</text:p>");
        var outside = Annotation("outside", "", "<text:p>outside body</text:p>") + "Outside note" + End("outside");
        var outer = Annotation(outerName, "<dc:creator>Outer Reviewer</dc:creator><dc:date>2026-12-02T09:30:00</dc:date>", "<text:p>outer body</text:p>");
        var inner = Annotation(innerName, "<dc:creator>Inner Reviewer</dc:creator><dc:date>2026-12-02T10:30:00</dc:date>", "<text:p>inner body</text:p>");
        var body = "<text:tracked-changes>" + definition + "</text:tracked-changes><text:p>" + outside
            + ". Left | <text:change text:change-id='d'/>" + outer + inner + "<text:s/>| Surv" + End(innerName) + "ivor"
            + End(outerName) + ".</text:p>";
        if (variant == "referenced-second-helper")
        {
            body += "<text:p><text:bookmark-ref text:ref-name='" + secondHelper + "' text:reference-format='text'>cached</text:bookmark-ref></text:p>";
        }
        using var input = Source(body);
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(input, matched ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Equal(3, comments.Length);
            var deletion = Assert.Single(document.Descendants(W + "del"));
            Assert.Equal("DeletedLeft Annotated words DeletedRight", string.Concat(deletion.Descendants(W + "delText").Select(text => text.Value)));
            Assert.Equal(matched ? 0 : 2, deletion.Elements(W + "bookmarkStart").Count());
            var firstHistory = "Annotated words DeletedRight";
            var secondHistory = "DeletedRight";
            CheckRange("outer body", matched, (matched ? swapped ? secondHistory : firstHistory : "") + " | Survivor", "Outer Reviewer", "2026-12-02T09:30:00");
            CheckRange("inner body", matched, (matched ? swapped ? firstHistory : secondHistory : "") + " | Surv", "Inner Reviewer", "2026-12-02T10:30:00");
            CheckRange("outside body", false, "Outside note", "", null);

            void CheckRange(string bodyText, bool startsInDeletion, string selection, string author, string? date)
            {
                var comment = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == bodyText);
                Assert.Equal(author, (string?)comment.Attribute(W + "author"));
                Assert.Equal(date, (string?)comment.Attribute(W + "date"));
                var id = (string?)comment.Attribute(W + "id");
                XElement Anchor(string tag) => Assert.Single(document.Descendants(W + tag), a => (string?)a.Attribute(W + "id") == id);
                var start = Anchor("commentRangeStart");
                var end = Anchor("commentRangeEnd");
                Assert.Equal(startsInDeletion, start.Ancestors(W + "del").Any());
                Assert.Empty(end.Ancestors(W + "del"));
                Assert.Empty(Anchor("commentReference").Ancestors(W + "del"));
                Assert.Equal(selection, string.Concat(document.Descendants().Where(text =>
                    (text.Name == W + "t" || text.Name == W + "delText") && XNode.CompareDocumentOrder(start, text) < 0
                    && XNode.CompareDocumentOrder(text, end) < 0).Select(text => text.Value)));
            }
        });
        if (matched) { Assert.Empty(sink.Diagnostics); }

        static string Helper(string name) => "<text:bookmark text:name='" + name + "'/>";
        static string End(string name) => "<office:annotation-end office:name='" + name + "'/>";
    }

    [Theory]
    [InlineData("independent")]
    [InlineData("interleaved")]
    [InlineData("referenced-second-helper")]
    [InlineData("mismatched-second-helper")]
    public async Task SeparateWriterDeletionsKeepOnlyIndependentlyBoundCrossingStarts(string variant)
    {
        const string firstName = "__Annotation__5_1524582931";
        const string secondName = "__Annotation__8_1524582931";
        var firstHelper = firstName + "____ Copy 1";
        var secondHelper = (variant == "mismatched-second-helper" ? "__Annotation__1_1" : secondName) + "____ Copy 1";
        var firstHistory = DocumentDeletionTests.Deletion("<text:p>RemovedA <text:bookmark text:name='" + firstHelper + "'/>FirstSpan EndA</text:p>");
        var secondHistory = DocumentDeletionTests.Deletion("<text:p>RemovedB <text:bookmark text:name='" + secondHelper + "'/>SecondSpan EndB</text:p>")
            .Replace("\"d\"", "\"other\"", StringComparison.Ordinal);
        const string firstEnd = "<office:annotation-end office:name='" + firstName + "'/>";
        var first = Annotation(firstName, "<dc:creator>First Reviewer</dc:creator>", "<text:p>first crossing</text:p>");
        var second = Annotation(secondName, "<dc:creator>Second Reviewer</dc:creator>", "<text:p>second crossing</text:p>");
        var interleaved = variant == "interleaved";
        var body = "<text:tracked-changes>" + firstHistory + secondHistory + "</text:tracked-changes><text:p>Alpha | "
            + "<text:change text:change-id='d'/>" + first + "<text:s/>| SurviveA" + (interleaved ? "" : firstEnd)
            + ". Middle. Beta | <text:change text:change-id='other'/>" + second + "<text:s/>| SurviveB"
            + (interleaved ? firstEnd : "") + "<office:annotation-end office:name='" + secondName + "'/>.</text:p>";
        if (variant == "referenced-second-helper")
        { body += "<text:p><text:bookmark-ref text:ref-name='" + secondHelper + "' text:reference-format='text'>cached</text:bookmark-ref></text:p>"; }
        using var input = Source(body);
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var supported = variant == "independent";
        await DocumentOutputAssertions.Inspect(await Convert(input, supported ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Equal(2, comments.Length);
            CheckRange("first crossing", "First Reviewer", "RemovedA FirstSpan EndA", "FirstSpan EndA | SurviveA");
            CheckRange("second crossing", "Second Reviewer", "RemovedB SecondSpan EndB", "SecondSpan EndB | SurviveB");
            if (supported)
            {
                Assert.Equal(2, document.Descendants(W + "del").Count());
                Assert.Empty(document.Descendants(W + "bookmarkStart"));
            }

            void CheckRange(string bodyText, string author, string historicalText, string fullSelection)
            {
                var comment = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == bodyText);
                Assert.Equal(author, (string?)comment.Attribute(W + "author"));
                var id = (string?)comment.Attribute(W + "id");
                XElement Marker(string name) => Assert.Single(document.Descendants(W + name), e => (string?)e.Attribute(W + "id") == id);
                var start = Marker("commentRangeStart");
                var end = Marker("commentRangeEnd");
                Assert.Empty(end.Ancestors(W + "del"));
                Assert.Empty(Marker("commentReference").Ancestors(W + "del"));
                if (!supported)
                {
                    Assert.Empty(start.Ancestors(W + "del"));
                    return;
                }
                var history = Assert.Single(start.Ancestors(W + "del"));
                Assert.Equal(historicalText, string.Concat(history.Descendants(W + "delText").Select(e => e.Value)));
                Assert.Equal(fullSelection, string.Concat(document.Descendants().Where(
                    e => (e.Name == W + "t" || e.Name == W + "delText") && XNode.CompareDocumentOrder(start, e) < 0
                        && XNode.CompareDocumentOrder(e, end) < 0).Select(e => e.Value)));
            }
        });
        if (supported) { Assert.Empty(sink.Diagnostics); }
    }

    [Theory]
    [InlineData("direct")]
    [InlineData("nested-span")]
    [InlineData("nested-helper")]
    [InlineData("tab-in-span")]
    [InlineData("referenced")]
    public async Task AWriterCrossingHelperBetweenStyledTextLeavesKeepsTheRestoredFormatting(string variant)
    {
        const string name = "__Annotation__17_9531";
        const string helper = name + "____ Copy 1";
        const string bookmark = "<text:bookmark text:name='" + helper + "'/>";
        const string selected = "Historical words";
        var token = variant == "nested-helper" ? "" : bookmark;
        var left = "<text:span text:style-name='LeftStyle'>Removed" + (variant == "nested-helper" ? bookmark : "") + "</text:span>";
        var right = "<text:span text:style-name='RightStyle'>"
            + (variant == "nested-span" ? "<text:span text:style-name='RightStyle'>" + selected + "</text:span>" : selected)
            + (variant == "tab-in-span" ? "<text:tab/>" : "") + "</text:span>";
        var history = DocumentDeletionTests.Deletion("<text:p>" + left + " " + token + right + "</text:p>");
        var annotation = Annotation(name, "<dc:creator>Reviewer</dc:creator>", "<text:p>crossing body</text:p>");
        var body = "<text:tracked-changes>" + history + "</text:tracked-changes><text:p>Current | "
            + "<text:change text:change-id='d'/>" + annotation + "<text:s/>| Survivor<office:annotation-end office:name='" + name + "'/>.</text:p>";
        if (variant == "referenced")
        { body += "<text:p><text:bookmark-ref text:ref-name='" + helper + "' text:reference-format='text'>cached</text:bookmark-ref></text:p>"; }
        const string styled = "<style:style style:name='LeftStyle' style:family='text'><style:text-properties fo:color='#1254a1' fo:font-size='12pt'/></style:style>"
            + "<style:style style:name='RightStyle' style:family='text'><style:text-properties fo:color='#a21936' fo:font-size='14pt' fo:font-weight='bold'/></style:style>";
        using var input = TextDocumentConversionTests.Package(body, styled, "");
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var supported = variant == "direct";
        await DocumentOutputAssertions.Inspect(await Convert(input, supported ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var start = Assert.Single(document.Descendants(W + "commentRangeStart"));
            Assert.Equal(supported, start.Ancestors(W + "del").Any());
            if (!supported) { return; }
            var deletion = Assert.Single(document.Descendants(W + "del"));
            Assert.Empty(deletion.Descendants(W + "bookmarkStart"));
            CheckRun("Removed", "1254A1", "24", false);
            CheckRun(selected, "A21936", "28", true);

            void CheckRun(string text, string color, string size, bool bold)
            {
                var value = Assert.Single(deletion.Descendants(W + "delText"), n => n.Value == text);
                var properties = value.Parent?.Element(W + "rPr");
                Assert.Equal(color, (string?)properties?.Element(W + "color")?.Attribute(W + "val"));
                Assert.Equal(size, (string?)properties?.Element(W + "sz")?.Attribute(W + "val"));
                var weight = properties?.Element(W + "b");
                Assert.Equal(bold, weight is not null && (string?)weight.Attribute(W + "val") is not ("0" or "false"));
            }
        });
        if (supported) { Assert.Empty(sink.Diagnostics); }
    }

    [Theory]
    [InlineData("wrapped")]
    [InlineData("unwrapped")]
    [InlineData("single-direct-start")]
    [InlineData("text-in-start")]
    [InlineData("plain-history")]
    public async Task WriterWrappedLiveStartsAndStyledSurvivorsKeepSeparateCrossingRanges(string variant)
    {
        const string firstName = "__Annotation__17_9531";
        const string secondName = "__Annotation__18_9531";
        const string styles = "<style:style style:name='History' style:family='text'><style:text-properties fo:color='#1254a1'/></style:style>"
            + "<style:style style:name='Survivor' style:family='text'><style:text-properties fo:color='#a21936' fo:font-size='15pt'/></style:style>";
        var single = variant == "single-direct-start";
        var supported = variant is "wrapped" or "unwrapped" or "single-direct-start";
        var firstHistory = History(firstName, "A");
        var secondHistory = History(secondName, "B").Replace("\"d\"", "\"other\"", StringComparison.Ordinal);
        var body = "<text:tracked-changes>" + (single ? "" : firstHistory) + secondHistory + "</text:tracked-changes><text:p>Before | "
            + (single ? "" : "<text:change text:change-id='d'/>" + Live(firstName, "A", "")
                + (variant == "unwrapped" ? ". Middle | " : Span("Survivor", ". Middle | ")))
            + "<text:change text:change-id='other'/>" + Live(secondName, "B", variant == "text-in-start" ? "Extra" : "") + ".</text:p>";
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(input,
            supported ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Equal(single ? 1 : 2, comments.Length);
            if (!single) { CheckRange("A"); }
            CheckRange("B");

            void CheckRange(string letter)
            {
                var comment = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == "Review " + letter);
                Assert.Equal("Reviewer " + letter, (string?)comment.Attribute(W + "author"));
                var id = (string?)comment.Attribute(W + "id");
                var start = Assert.Single(document.Descendants(W + "commentRangeStart"), e => (string?)e.Attribute(W + "id") == id);
                var end = Assert.Single(document.Descendants(W + "commentRangeEnd"), e => (string?)e.Attribute(W + "id") == id);
                Assert.Equal(supported, start.Ancestors(W + "del").Any());
                Assert.Empty(end.Ancestors(W + "del"));
                var survivor = Assert.Single(document.Descendants(W + "t"), n => n.Value.EndsWith("Survive" + letter, StringComparison.Ordinal));
                if (variant != "unwrapped")
                {
                    Assert.Equal(" | Survive" + letter, survivor.Value);
                    var run = survivor.Parent?.Element(W + "rPr");
                    Assert.Equal("A21936", (string?)run?.Element(W + "color")?.Attribute(W + "val"));
                    Assert.Equal("30", (string?)run?.Element(W + "sz")?.Attribute(W + "val"));
                }
                if (!supported) { return; }
                var history = Assert.Single(start.Ancestors(W + "del"));
                Assert.Equal("Removed" + letter + " Scope" + letter, string.Concat(history.Descendants(W + "delText").Select(n => n.Value)));
                Assert.True(XNode.CompareDocumentOrder(start, survivor) < 0 && XNode.CompareDocumentOrder(survivor, end) < 0);
            }
        });
        if (supported) { Assert.Empty(sink.Diagnostics); }
        else if (variant == "text-in-start") { Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("Bookmark identities in deleted content", StringComparison.Ordinal)); }

        string History(string name, string letter)
        {
            var left = "Removed" + letter + " ";
            var right = "Scope" + letter;
            return DocumentDeletionTests.Deletion("<text:p>" + (variant == "plain-history" ? left : Span("History", left))
                + "<text:bookmark text:name='" + name + "____ Copy 1'/>" + (variant == "plain-history" ? right : Span("History", right)) + "</text:p>");
        }

        string Live(string name, string letter, string extraText)
        {
            var start = Annotation(name, "<dc:creator>Reviewer " + letter + "</dc:creator>", "<text:p>Review " + letter + "</text:p>");
            var tail = "<text:s/>| Survive" + letter;
            var taggedStart = variant == "unwrapped" || single ? start : Span("Survivor", extraText + start);
            return taggedStart + (variant == "unwrapped" ? tail : Span("Survivor", tail))
                + "<office:annotation-end office:name='" + name + "'/>";
        }

        static string Span(string style, string content) => "<text:span text:style-name='" + style + "'>" + content + "</text:span>";
    }

    [Theory]
    [InlineData("matched")]
    [InlineData("referenced-helper")]
    [InlineData("later-point-end")]
    [InlineData("two-points")]
    [InlineData("later-second-point-end")]
    [InlineData("same-point-name")]
    [InlineData("adjacent-points")]
    public async Task AWriterCrossingRangeKeepsDistinctInteriorPoints(string variant)
    {
        const string crossingName = "__Annotation__621_2029090819";
        const string pointName = "__Annotation__642_2029090819";
        const string helper = crossingName + "____ Copy 1";
        var secondName = variant == "same-point-name" ? pointName : "__Annotation__649_2029090819";
        var twoPoints = variant is "two-points" or "later-second-point-end" or "same-point-name" or "adjacent-points";
        var crossing = Annotation(crossingName, "<dc:creator>Range Reviewer</dc:creator><dc:date>2026-12-02T09:30:00</dc:date>", "<text:p>crossing body</text:p>");
        var point = Annotation(pointName, "<dc:creator>Point Reviewer</dc:creator><dc:date>2026-12-02T10:30:00</dc:date>", "<text:p>point body</text:p>");
        var second = twoPoints ? Annotation(secondName, "<dc:creator>Second Reviewer</dc:creator><dc:date>2026-12-02T11:30:00</dc:date>", "<text:p>second point</text:p>") : "";
        var tail = variant == "adjacent-points" ? second + "DeletedRight" : "Deleted" + second + "Right";
        var definition = DocumentDeletionTests.Deletion("<text:p>DeletedLeft <text:bookmark text:name='" + helper + "'/>Annotated words " + point
            + tail + "</text:p>");
        var laterEnd = variant switch { "later-point-end" => pointName, "later-second-point-end" => secondName, _ => null };
        var body = "<text:tracked-changes>" + definition + "</text:tracked-changes><text:p>Left | <text:change text:change-id='d'/>"
            + crossing + "<text:s/>| Survivor<office:annotation-end office:name='" + crossingName + "'/>"
            + (laterEnd is null ? "" : "<office:annotation-end office:name='" + laterEnd + "'/>") + ".</text:p>";
        if (variant == "referenced-helper")
        {
            body += "<text:p><text:bookmark-ref text:ref-name='" + helper + "' text:reference-format='text'>cached</text:bookmark-ref></text:p>";
        }

        using var input = Source(body);
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var matched = variant is "matched" or "two-points";
        await DocumentOutputAssertions.Inspect(await Convert(input, matched ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Equal(matched ? (twoPoints ? 3 : 2) : 1, comments.Length);
            var rangeBody = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == "crossing body");
            var rangeId = (string?)rangeBody.Attribute(W + "id");
            XElement Marker(string name, string? id)
                => Assert.Single(document.Descendants(W + name), e => (string?)e.Attribute(W + "id") == id);
            var start = Marker("commentRangeStart", rangeId);
            var end = Marker("commentRangeEnd", rangeId);
            Assert.Equal(matched, start.Ancestors(W + "del").Any());
            Assert.Empty(end.Ancestors(W + "del"));
            Assert.Empty(Marker("commentReference", rangeId).Ancestors(W + "del"));
            Assert.Equal(matched ? "Annotated words DeletedRight | Survivor" : " | Survivor", string.Concat(document.Descendants()
                .Where(e => (e.Name == W + "t" || e.Name == W + "delText") && XNode.CompareDocumentOrder(start, e) < 0
                    && XNode.CompareDocumentOrder(e, end) < 0).Select(e => e.Value)));
            if (!matched) { return; }
            var deletion = Assert.Single(document.Descendants(W + "del"));
            CheckPoint("point body", "Point Reviewer", "2026-12-02T10:30:00", "DeletedLeft Annotated words ");
            if (twoPoints)
            { CheckPoint("second point", "Second Reviewer", "2026-12-02T11:30:00", "DeletedLeft Annotated words Deleted"); }

            void CheckPoint(string content, string author, string date, string historicalPrefix)
            {
                var pointBody = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == content);
                Assert.Equal(author, (string?)pointBody.Attribute(W + "author"));
                Assert.Equal(date, (string?)pointBody.Attribute(W + "date"));
                var pointId = (string?)pointBody.Attribute(W + "id");
                Assert.DoesNotContain(document.Descendants(W + "commentRangeStart"), e => (string?)e.Attribute(W + "id") == pointId);
                Assert.DoesNotContain(document.Descendants(W + "commentRangeEnd"), e => (string?)e.Attribute(W + "id") == pointId);
                var reference = Marker("commentReference", pointId);
                Assert.Same(deletion, Assert.Single(reference.Ancestors(W + "del")));
                Assert.Equal(historicalPrefix, string.Concat(deletion.Descendants(W + "delText")
                    .Where(e => XNode.CompareDocumentOrder(e, reference) < 0).Select(e => e.Value)));
            }
        });
        if (matched) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("annotation in deleted content", StringComparison.Ordinal)); }
    }

    [Theory]
    [InlineData("wrapped")]
    [InlineData("direct")]
    [InlineData("boundary")]
    [InlineData("range")]
    [InlineData("second-point")]
    public async Task StyledHistoricalPointKeepsOneNativeDeletionWithExplicitLossPermission(string variant)
    {
        const string reviewWarning = "Writer can split a styled deletion containing a point comment into separate review actions. "
            + "Accepting one action in Writer can leave the comment and some text pending. "
            + "Lossy conversion retains the point and the styled text in one native deletion.";
        const string omission = "This annotation in deleted content has no qualified native comment anchor and is omitted.";
        const string name = "__Annotation__642_2029090819";
        var first = Annotation(name, "<dc:creator>Point Reviewer</dc:creator><dc:date>2026-12-02T10:30:00</dc:date>", "<text:p>historical point</text:p>");
        var left = Span("Blue", "DeletedLeft ");
        var right = Span("Red", "DeletedRight");
        var fragment = variant switch
        {
            "wrapped" => left + Span("Blue", first) + right,
            "direct" => left + first + right,
            "boundary" => first + left + right,
            "range" => left + first + right + "<office:annotation-end office:name='" + name + "'/>",
            _ => left + first + Span("Red", "Deleted") + Annotation("__Annotation__649_2029090819", "", "<text:p>second point</text:p>")
                + Span("Red", "Right")
        };
        var body = "<text:tracked-changes>" + DocumentDeletionTests.Deletion("<text:p>" + fragment + "</text:p>")
            + "</text:tracked-changes><text:p>Before <text:change text:change-id='d'/><text:s/>after <office:annotation>"
            + "<text:p>outside point</text:p></office:annotation>.</text:p>";
        const string styles = """
            <style:style style:name="Blue" style:family="text"><style:text-properties fo:color="#284AB0" fo:font-weight="bold"/></style:style>
            <style:style style:name="Red" style:family="text"><style:text-properties fo:color="#8B254A" fo:font-weight="bold"/></style:style>
            """;
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var supported = variant is "wrapped" or "direct";
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict,
            new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal(supported ? reviewWarning : omission, strict.Diagnostic.Message);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Equal(supported ? 2 : 1, comments.Length);
            var publicPoint = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == "outside point");
            Assert.Empty(Reference(publicPoint).Ancestors(W + "del"));
            Assert.Equal("DeletedLeft DeletedRight", string.Concat(document.Descendants(W + "delText").Select(e => e.Value)));
            if (!supported) { return; }
            var inside = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == "historical point");
            Assert.Equal("Point Reviewer", (string?)inside.Attribute(W + "author"));
            var reference = Reference(inside);
            var deletion = Assert.Single(document.Descendants(W + "del"));
            Assert.Same(deletion, Assert.Single(reference.Ancestors(W + "del")));
            Assert.Empty(document.Descendants(W + "commentRangeStart"));
            Assert.Empty(document.Descendants(W + "commentRangeEnd"));
            Assert.Equal("DeletedLeft ", string.Concat(deletion.Descendants(W + "delText")
                .Where(e => XNode.CompareDocumentOrder(e, reference) < 0).Select(e => e.Value)));
            var colors = deletion.Descendants(W + "r").Where(run => run.Element(W + "delText") is not null)
                .Select(run => (string?)run.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
            Assert.Equal(["284AB0", "8B254A"], colors);

            XElement Reference(XElement comment) => Assert.Single(document.Descendants(W + "commentReference"),
                x => (string?)x.Attribute(W + "id") == (string?)comment.Attribute(W + "id"));
        });
        if (supported) { Assert.Equal(reviewWarning, Assert.Single(sink.Diagnostics).Message); }
        else { Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message == omission); }

        static string Span(string style, string content) => $"<text:span text:style-name='{style}'>{content}</text:span>";
    }

    [Theory]
    [InlineData("wrapped")]
    [InlineData("direct")]
    [InlineData("referenced-helper")]
    [InlineData("without-helper")]
    [InlineData("deletion-edge")]
    [InlineData("independent-insertion")]
    [InlineData("recording-on")]
    public async Task StyledHistoricalRangeKeepsItsSelectedTextAndUsesOnlyAStaleWriterHelper(string variant)
    {
        const string rangeName = "__Annotation__25_3335181310";
        const string helper = "__Annotation__16_449662880____ Copy 1";
        const string styles = """
            <style:style style:name="Blue" style:family="text"><style:text-properties fo:color="#284AB0" fo:font-weight="bold"/></style:style>
            <style:style style:name="Red" style:family="text"><style:text-properties fo:color="#8B254A" fo:font-weight="normal"/></style:style>
            """;
        var start = Annotation(rangeName, "<dc:creator>Range Reviewer</dc:creator><dc:date>2026-12-02T09:30:00</dc:date>", "<text:p>range body</text:p>");
        if (variant == "wrapped") { start = Span("Blue", start); }
        var end = "<office:annotation-end office:name='" + rangeName + "'/>";
        var history = Span("Blue", "DeletedLeft ") + (variant == "without-helper" ? "" : "<text:bookmark text:name='" + helper + "'/>")
            + start + Span("Blue", variant == "wrapped" ? "Annotated words" : "Annotated ");
        if (variant != "wrapped") { history += Span("Red", "words"); }
        var suffix = Span("Blue", " DeletedRight");
        history += variant == "deletion-edge" ? suffix + end : end + suffix;
        var independent = variant == "independent-insertion";
        var recording = variant == "recording-on";
        var changes = DocumentDeletionTests.Deletion("<text:p>" + history + "</text:p>");
        var trailingText = "after.";
        if (independent)
        {
            changes += DocumentInsertionTests.Definition("i", "Another Reviewer", "2026-12-02T13:30:00");
            trailingText += DocumentInsertionTests.Start("i") + " independent" + DocumentInsertionTests.End("i");
        }
        var body = (recording ? "<text:tracked-changes>" : "<text:tracked-changes text:track-changes='false'>")
            + changes + "</text:tracked-changes><text:p>Before "
            + "<text:change text:change-id='d'/><text:s/>" + trailingText + "</text:p>";
        if (variant == "referenced-helper")
        { body += "<text:p><text:bookmark-ref text:ref-name='" + helper + "' text:reference-format='text'>cached</text:bookmark-ref></text:p>"; }
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        const string splitWarning = "With change recording enabled, removing a pending styled range comment can recreate it as a point "
            + "on Writer save and reopen. Writer can then split the converted deletion into separate review actions. "
            + "Lossy conversion retains the full comment range and styled deletion.";
        var supported = independent || recording || variant is "wrapped" or "direct";
        if (recording)
        {
            var strict = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict,
                new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
            Assert.Equal(splitWarning, strict.Diagnostic.Message);
            input.Position = 0;
        }
        var output = await Convert(input, supported && !recording ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            Assert.Equal("DeletedLeft Annotated words DeletedRight", string.Concat(document.Descendants(W + "delText").Select(e => e.Value)));
            if (!supported)
            {
                Assert.Null(zip.GetEntry("word/comments.xml"));
                return;
            }

            var deletion = Assert.Single(document.Descendants(W + "del"));
            if (independent)
            {
                var insertion = Assert.Single(document.Descendants(W + "ins"));
                Assert.Empty(insertion.Ancestors(W + "del"));
                Assert.Equal(" independent", TextDocumentConversionTests.Text(insertion));
            }
            var comment = Assert.Single(TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment"));
            Assert.Equal("Range Reviewer", (string?)comment.Attribute(W + "author"));
            var first = Marker("commentRangeStart");
            var last = Marker("commentRangeEnd");
            Marker("commentReference");
            Assert.Empty(deletion.Descendants(W + "bookmarkStart"));
            var span = deletion.Descendants(W + "delText")
                .Where(e => XNode.CompareDocumentOrder(first, e) < 0 && XNode.CompareDocumentOrder(e, last) < 0).ToArray();
            Assert.Equal("Annotated words", string.Concat(span.Select(e => e.Value)));
            Assert.Equal(variant == "wrapped" ? ["284AB0"] : new[] { "284AB0", "8B254A" }, span.Select(
                e => (string?)e.Parent?.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val")));

            XElement Marker(string name) => Assert.Single(deletion.Descendants(W + name),
                e => (string?)e.Attribute(W + "id") == (string?)comment.Attribute(W + "id"));
        });
        if (recording) { Assert.Equal(splitWarning, Assert.Single(sink.Diagnostics).Message); }
        else if (supported) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("annotation in deleted content", StringComparison.Ordinal)); }

        static string Span(string style, string content) => $"<text:span text:style-name='{style}'>{content}</text:span>";
    }

    [Theory]
    [InlineData("two-points")]
    [InlineData("later-second-point-end")]
    [InlineData("same-point-name")]
    [InlineData("adjacent-points")]
    public async Task TwoPlainWriterPointsKeepTheirIndependentDeletedPositions(string variant)
    {
        const string firstName = "__Annotation__642_2029090819";
        var secondName = variant == "same-point-name" ? firstName : "__Annotation__649_2029090819";
        var outside = Annotation("outside", "", "<text:p>outside body</text:p>") + "Outside note<office:annotation-end office:name='outside'/>";
        var first = Annotation(firstName, "<dc:creator>First Reviewer</dc:creator><dc:date>2026-12-02T10:30:00</dc:date>", "<text:p>first point</text:p>");
        var second = Annotation(secondName, "<dc:creator>Second Reviewer</dc:creator><dc:date>2026-12-02T11:30:00</dc:date>", "<text:p>second point</text:p>");
        var between = variant == "adjacent-points" ? "" : "Annotated words ";
        var remainder = variant == "adjacent-points" ? "Annotated words DeletedRight" : "DeletedRight";
        var history = DocumentDeletionTests.Deletion("<text:p>DeletedLeft " + first + between + second + remainder + "</text:p>");
        var body = "<text:tracked-changes>" + history + "</text:tracked-changes><text:p>" + outside
            + ". Left | <text:change text:change-id='d'/><text:s/>| Survivor"
            + (variant == "later-second-point-end" ? "<office:annotation-end office:name='" + secondName + "'/>" : "") + ".</text:p>";
        using var input = Source(body);
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var supported = variant == "two-points";
        var output = await Convert(input, supported ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Equal(supported ? 3 : 1, comments.Length);
            var outsideId = (string?)Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == "outside body").Attribute(W + "id");
            Assert.Empty(Marker("commentReference", outsideId).Ancestors(W + "del"));
            Assert.Equal("DeletedLeft Annotated words DeletedRight", string.Concat(document.Descendants(W + "delText").Select(e => e.Value)));
            if (!supported) { return; }
            var deletion = Assert.Single(document.Descendants(W + "del"));
            CheckPoint("first point", "First Reviewer", "2026-12-02T10:30:00", "DeletedLeft ");
            CheckPoint("second point", "Second Reviewer", "2026-12-02T11:30:00", "DeletedLeft Annotated words ");

            XElement Marker(string name, string? id)
                => Assert.Single(document.Descendants(W + name), e => (string?)e.Attribute(W + "id") == id);

            void CheckPoint(string content, string author, string date, string historicalPrefix)
            {
                var point = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == content);
                Assert.Equal(author, (string?)point.Attribute(W + "author"));
                Assert.Equal(date, (string?)point.Attribute(W + "date"));
                var id = (string?)point.Attribute(W + "id");
                Assert.DoesNotContain(document.Descendants(W + "commentRangeStart"), e => (string?)e.Attribute(W + "id") == id);
                Assert.DoesNotContain(document.Descendants(W + "commentRangeEnd"), e => (string?)e.Attribute(W + "id") == id);
                var reference = Marker("commentReference", id);
                Assert.Same(deletion, Assert.Single(reference.Ancestors(W + "del")));
                Assert.Equal(historicalPrefix, string.Concat(deletion.Descendants(W + "delText")
                    .Where(e => XNode.CompareDocumentOrder(e, reference) < 0).Select(e => e.Value)));
            }
        });
        if (supported) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Equal(2, sink.Diagnostics.Count(diagnostic => diagnostic.Message.Contains("annotation in deleted content", StringComparison.Ordinal))); }
    }

    [Theory]
    [InlineData("before")]
    [InlineData("after")]
    [InlineData("referenced")]
    [InlineData("meaningful")]
    [InlineData("helper-at-point")]
    public async Task HistoricalWriterRangeAndPointKeepTheirOwnAnchors(string variant)
    {
        const string rangeName = "__Annotation__25_3335181310";
        const string pointName = "__Annotation__24_3335181310";
        const string oldName = "__Annotation__16_449662880";
        const string helper = oldName + "____ Copy 1";
        var token = "<text:bookmark text:name='" + helper + "'/>";
        var range = Annotation(rangeName, "<dc:creator>Range Reviewer</dc:creator><dc:date>2026-12-02T09:30:00</dc:date>", "<text:p>range body</text:p>")
            + "Annotated words<office:annotation-end office:name='" + rangeName + "'/>";
        var point = Annotation(pointName, "<dc:creator>Point Reviewer</dc:creator><dc:date>2026-12-02T11:30:00</dc:date>", "<text:p>point body</text:p>");
        var before = variant is "before" or "referenced";
        var fragment = before ? "Deleted" + point + "Left " + token + range + " DeletedRight"
            : "DeletedLeft " + (variant == "helper-at-point" ? "" : token) + range + " Deleted"
                + (variant == "helper-at-point" ? token : "") + point + "Right";
        var definition = DocumentDeletionTests.Deletion("<text:p>" + fragment + "</text:p>");
        var body = "<text:tracked-changes>" + definition + "</text:tracked-changes>"
            + "<text:p>Left | <text:change text:change-id='d'/><text:s/>| Survivor.</text:p>";
        if (variant == "referenced")
        { body += "<text:p><text:bookmark-ref text:ref-name='" + helper + "' text:reference-format='text'>cached</text:bookmark-ref></text:p>"; }
        if (variant == "meaningful")
        { body += "<text:p>live " + Annotation(oldName, "", "<text:p>independent live comment</text:p>") + "text</text:p>"; }
        using var input = Source(body);
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var supported = variant is "before" or "after";
        await DocumentOutputAssertions.Inspect(await Convert(input, supported ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            Assert.Equal("DeletedLeft Annotated words DeletedRight", string.Concat(document.Descendants(W + "delText").Select(e => e.Value)));
            if (!supported)
            {
                if (variant == "meaningful")
                {
                    var surviving = TextDocumentConversionTests.Read(zip, "word/comments.xml");
                    Assert.Equal("independent live comment", TextDocumentConversionTests.Text(Assert.Single(surviving.Descendants(W + "comment"))));
                }
                else { Assert.Null(zip.GetEntry("word/comments.xml")); }
                return;
            }

            var deletion = Assert.Single(document.Descendants(W + "del"));
            Assert.Empty(deletion.Descendants(W + "bookmarkStart"));
            var comments = TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "comment").ToArray();
            Assert.Equal(2, comments.Length);
            var rangeBody = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == "range body");
            var pointBody = Assert.Single(comments, c => TextDocumentConversionTests.Text(c) == "point body");
            Assert.Equal("Range Reviewer", (string?)rangeBody.Attribute(W + "author"));
            Assert.Equal("2026-12-02T11:30:00", (string?)pointBody.Attribute(W + "date"));
            var rangeId = (string?)rangeBody.Attribute(W + "id");
            var pointId = (string?)pointBody.Attribute(W + "id");
            var start = Marker("commentRangeStart", rangeId);
            var end = Marker("commentRangeEnd", rangeId);
            Assert.Single(deletion.Descendants(W + "commentRangeStart"));
            Assert.Single(deletion.Descendants(W + "commentRangeEnd"));
            Assert.Same(deletion, Assert.Single(Marker("commentReference", rangeId).Ancestors(W + "del")));
            Assert.Equal("Annotated words", string.Concat(deletion.Descendants(W + "delText")
                .Where(e => XNode.CompareDocumentOrder(start, e) < 0 && XNode.CompareDocumentOrder(e, end) < 0).Select(e => e.Value)));
            var pointRef = Marker("commentReference", pointId);
            Assert.Same(deletion, Assert.Single(pointRef.Ancestors(W + "del")));
            Assert.Equal(before ? "Deleted" : "DeletedLeft Annotated words Deleted", string.Concat(deletion.Descendants(W + "delText")
                .Where(e => XNode.CompareDocumentOrder(e, pointRef) < 0).Select(e => e.Value)));

            XElement Marker(string name, string? id)
                => Assert.Single(document.Descendants(W + name), e => (string?)e.Attribute(W + "id") == id);
        });
        if (supported) { Assert.Empty(sink.Diagnostics); }
        else { Assert.Equal(2, sink.Diagnostics.Count(diagnostic => diagnostic.Message.Contains("annotation in deleted content", StringComparison.Ordinal))); }
    }

    [Fact]
    public async Task AStaleWriterHelperLeavesTheHistoricalCommentRangeAndIndependentBookmark()
    {
        var body = WriterHistory(WriterStaleHelper, "") +
            "<text:p>before<text:change text:change-id=\"d\"/>after"
            + "<text:a xlink:href=\"#%41\">linked</text:a><text:bookmark text:name=\"A\"/></text:p>";
        using var input = Source(body);
        MetadataTestPackages.WithMetadata(input, WriterGenerator);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(input, UnsupportedContentHandling.Strict, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var deletion = Assert.Single(document.Descendants(W + "del"));
            var start = Assert.Single(deletion.Elements(W + "commentRangeStart"));
            var end = Assert.Single(deletion.Elements(W + "commentRangeEnd"));
            Assert.Single(deletion.Descendants(W + "commentReference"));
            Assert.Equal("selected", string.Concat(deletion.Descendants(W + "delText").Where(text =>
                XNode.CompareDocumentOrder(start, text) < 0 && XNode.CompareDocumentOrder(text, end) < 0).Select(text => text.Value)));
            var bookmark = Assert.Single(document.Descendants(W + "bookmarkStart"));
            Assert.Equal("A", (string?)bookmark.Attribute(W + "name"));
            Assert.Empty(bookmark.Ancestors(W + "del"));
            Assert.Equal("A", (string?)Assert.Single(document.Descendants(W + "hyperlink")).Attribute(W + "anchor"));
        });
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("non-writer")]
    [InlineData("active")]
    [InlineData("distinct-bookmark")]
    [InlineData("later-reference")]
    [InlineData("earlier-header")]
    public async Task StaleWriterHelperRecognitionKeepsOtherBookmarkBoundaries(string variant)
    {
        const string change = "<text:p text:style-name=\"A\">before<text:change text:change-id=\"d\"/>after</text:p>";
        var helper = variant == "active" ? "__Annotation__21_1293742384____ Copy 1" : WriterStaleHelper;
        var bookmark = variant == "distinct-bookmark" ? "<text:bookmark text:name=\"Independent\"/>" : "";
        var body = WriterHistory(helper, bookmark) + change;
        if (variant == "later-reference")
        { body += "<text:p><text:bookmark-ref text:ref-name=\"" + helper + "\" text:reference-format=\"text\">cached</text:bookmark-ref></text:p>"; }
        var href = helper.Replace("_", "%5F", StringComparison.Ordinal).Replace(" ", "%20", StringComparison.Ordinal);
        var header = variant == "earlier-header" ? "<style:header><text:p><text:a xlink:href=\"#" + href + "\">linked</text:a></text:p></style:header>" : "";
        using var input = TextDocumentConversionTests.Package(body, TextDocumentHeaderFooterTests.BodyStyles,
            TextDocumentHeaderFooterTests.Styles(header, "", ""));
        if (variant != "non-writer") { MetadataTestPackages.WithMetadata(input, WriterGenerator); }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Null(zip.GetEntry("word/comments.xml"));
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Contains("beforeold selected textafter", history.RejectedParagraphs);
        });
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("annotation in deleted content", StringComparison.Ordinal));
        if (variant is "later-reference" or "earlier-header")
        { Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("no preserved", StringComparison.Ordinal)); }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AnonymousEmptyCommentsRemainEditablePointComments(bool selfClosing)
    {
        using var input = Source("<text:p>" + (selfClosing ? "<office:annotation/>" : Annotation(null, "", "")) + "text</text:p>");
        var output = await Convert(input);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors); var comment = Assert.Single(found.Annotations);
            Assert.Equal("", comment.Author); Assert.Null(comment.Initials); Assert.Null(comment.Date);
            Assert.Equal(new[] { "" }, comment.Paragraphs); Assert.Equal(new DocumentPosition(0, 0), comment.Start); Assert.Null(comment.End);
        });
    }

    [Theory]
    [InlineData("2026-11-16T12:00:00Z", "2026-11-16T12:00:00Z")]
    [InlineData("2026-11-16T12:00:00", "2026-11-16T12:00:00")]
    [InlineData("2026-11-16T24:00:00Z", "2026-11-17T00:00:00Z")]
    [InlineData("2024-02-28T24:00:00.000+02:30", "2024-02-29T00:00:00.000+02:30")]
    [InlineData("2024-02-29T24:00:00Z", "2024-03-01T00:00:00Z")]
    [InlineData("2026-12-31T24:00:00", "2027-01-01T00:00:00")]
    [InlineData("0001-01-01T24:00:00-14:00", "0001-01-02T00:00:00-14:00")]
    public async Task ValidAuthoredDateTimesAreRetainedWithoutAClockOrTimezoneGuess(string date, string native)
    {
        using var input = Source("<text:p>" + Annotation(null, "<dc:date>" + date + "</dc:date>", "<text:p>date</text:p>") + "x</text:p>");
        var output = await Convert(input);
        await DocumentOutputAssertions.Inspect(output, path => Assert.Equal(native, Assert.Single(DocumentAnnotations.Read(path).Annotations).Date));
    }

    [Fact]
    public async Task OverlappingRangesAreOrderedByTheirStartsRatherThanReferenceOrBodyOrder()
    {
        using var input = Source("<text:p>XT" + Annotation("a", "<dc:creator>A</dc:creator>", "<text:p>first</text:p>")
            + "12" + Annotation("b", "<dc:creator>B</dc:creator>", "<text:p>second</text:p>")
            + "34<office:annotation-end office:name=\"a\"/>56<office:annotation-end office:name=\"b\"/>Z</text:p>");
        var output = await Convert(input);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors); Assert.Equal(2, found.Annotations.Count);
            Assert.Equal("A", found.Annotations[0].Author); Assert.Equal(new DocumentPosition(0, 2), found.Annotations[0].Start); Assert.Equal(new DocumentPosition(0, 6), found.Annotations[0].End);
            Assert.Equal("B", found.Annotations[1].Author); Assert.Equal(new DocumentPosition(0, 4), found.Annotations[1].Start); Assert.Equal(new DocumentPosition(0, 8), found.Annotations[1].End);
        });
    }

    [Theory]
    [InlineData("shared")]
    [InlineData("")]
    public async Task DuplicateNamesOnPointCommentsRemainDistinctWhenNoRangeUsesTheName(string name)
    {
        using var input = Source("<text:p>" + Annotation(name, "", "<text:p>first</text:p>") + "a"
            + Annotation(name, "", "<text:p>second</text:p>") + "b</text:p>");
        var output = await Convert(input);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors);
            Assert.Equal(new[] { "first", "second" }, found.Annotations.Select(c => Assert.Single(c.Paragraphs)));
            Assert.Equal(new[] { 0, 1 }, found.Annotations.Select(c => c.Start.Offset)); Assert.All(found.Annotations, c => Assert.Null(c.End));
        });
    }

    [Fact]
    public async Task AnEndWithoutAPrecedingMatchingAnnotationIsIgnoredWithoutCreatingARange()
    {
        using var input = Source("<text:p><office:annotation-end office:name=\"later\"/>abc"
            + Annotation("later", "", "<text:p>point</text:p>") + "d<office:annotation-end office:name=\"absent\"/></text:p>");
        var output = await Convert(input);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors); var comment = Assert.Single(found.Annotations);
            Assert.Equal(new DocumentPosition(0, 3), comment.Start); Assert.Null(comment.End);
        });
    }

    [Fact]
    public async Task RepeatedRowsAndCellsHaveFreshRangesAndBodiesWithSharedSourceMetadata()
    {
        var paragraph = "<text:p>a" + Annotation("range", "<dc:creator>Author</dc:creator>", "<text:p>repeated</text:p>") + "bc<office:annotation-end office:name=\"range\"/>d</text:p>";
        using var input = Source("<table:table table:name=\"Repeat\"><table:table-column table:number-columns-repeated=\"2\"/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-columns-repeated=\"2\">" + paragraph + "</table:table-cell></table:table-row></table:table>");
        var output = await Convert(input);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors); Assert.Equal(4, found.Annotations.Count);
            for (var i = 0; i < found.Annotations.Count; i++)
            {
                Assert.Equal(new DocumentPosition(i, 1), found.Annotations[i].Start); Assert.Equal(new DocumentPosition(i, 3), found.Annotations[i].End);
                Assert.Equal("Author", found.Annotations[i].Author); Assert.Equal(new[] { "repeated" }, found.Annotations[i].Paragraphs);
            }
        });
    }

    [Fact]
    public async Task RawSpaceBeforeAPointCommentHasTheSameFateAsSpaceBeforeABookmark()
    {
        using var input = Source("<text:p>text " + Annotation(null, "", "<text:p>trailing</text:p>") + "</text:p><text:p>x "
            + Annotation(null, "", "<text:p>middle</text:p>") + "y</text:p>");
        var output = await Convert(input);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors);
            Assert.Equal(new DocumentPosition(0, 4), found.Annotations[0].Start); Assert.Equal(new DocumentPosition(1, 2), found.Annotations[1].Start);
        });
    }

    [Theory]
    [InlineData("duplicate-range")]
    [InlineData("duplicate-end")]
    [InlineData("missing-end-name")]
    [InlineData("cross-story")]
    [InlineData("duplicate-author")]
    [InlineData("nested-metadata")]
    [InlineData("bad-date")]
    [InlineData("bad-display")]
    public async Task InvalidKnownAnnotationStructureAndMetadataFailUnderBothPolicies(string change)
    {
        var body = Annotation("x", "", "<text:p>body</text:p>");
        var content = change switch
        {
            "duplicate-range" => "<text:p>" + body + body + "text<office:annotation-end office:name=\"x\"/></text:p>",
            "duplicate-end" => "<text:p>" + body + "text<office:annotation-end office:name=\"x\"/><office:annotation-end office:name=\"x\"/></text:p>",
            "missing-end-name" => "<text:p><office:annotation-end/></text:p>",
            "cross-story" => "<text:p>" + body + "<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p><office:annotation-end office:name=\"x\"/></text:p></text:note-body></text:note></text:p>",
            "duplicate-author" => "<text:p>" + Annotation(null, "<dc:creator>A</dc:creator><dc:creator>B</dc:creator>", "") + "</text:p>",
            "nested-metadata" => "<text:p>" + Annotation(null, "<dc:creator><text:span>bad</text:span></dc:creator>", "") + "</text:p>",
            "bad-date" => "<text:p>" + Annotation(null, "<dc:date>2026-02-30T12:00:00Z</dc:date>", "") + "</text:p>",
            _ => "<text:p>" + body.Replace("<office:annotation ", "<office:annotation office:display=\"maybe\" ", StringComparison.Ordinal) + "</text:p>"
        };
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(content);
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("content.xml", error.Diagnostic.Part);
        }
    }

    [Fact]
    public async Task CommentPicturesLinksBookmarksAndFieldsUseTheirOwnStoryRelationships()
    {
        var body = "<text:p><text:bookmark text:name=\"inside\"/>note <text:a xlink:href=\"#inside\">back</text:a> <text:a xlink:href=\"https://example.invalid/comment\">external</text:a>"
            + TextDocumentImageTests.Frame("svg:width=\"30pt\" svg:height=\"18pt\"") + "<text:page-number>7</text:page-number></text:p>";
        using var input = TextDocumentImageTests.ImagePackage("<text:p>main" + Annotation(null, "", body) + " tail</text:p>", TextDocumentImageTests.InlineStyle, "", TextDocumentImageTests.Png, "image/png");
        await DocumentOutputAssertions.Inspect(await Convert(input), path =>
        {
            var navigation = DocumentNavigation.Read(path, "word/comments.xml"); Assert.Empty(navigation.Errors);
            Assert.Equal("inside", Assert.Single(navigation.Bookmarks).Name); Assert.Equal(2, navigation.Links.Count);
            Assert.Contains(navigation.Links, link => link.Anchor == "inside"); Assert.Contains(navigation.Links, link => link.Target == "https://example.invalid/comment");
            var pictures = DocumentPictures.Read(path, "word/comments.xml"); Assert.Empty(pictures.Errors);
            var picture = Assert.Single(pictures.Placements); Assert.Equal(381000, picture.Width); Assert.Equal(228600, picture.Height);
            Assert.Equal(ConvertToHash(TextDocumentImageTests.Png), picture.Sha256);
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal("main tail", TextDocumentConversionTests.Text(TextDocumentConversionTests.Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
            Assert.Contains(TextDocumentConversionTests.Read(zip, "word/comments.xml").Descendants(W + "instrText"), instruction => instruction.Value.Trim().StartsWith("PAGE ", StringComparison.Ordinal));
        });
        static string ConvertToHash(byte[] bytes) => System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    [Fact]
    public async Task RangeAttachmentPreservesUnicodeTabsExplicitSpacesAndTableBoundaries()
    {
        using var input = Source("<text:p>🧮<text:tab/><text:s text:c=\"2\"/>" + Annotation("table", "", "<text:p>across table</text:p>")
            + "x</text:p><table:table><table:table-column/><table:table-row><table:table-cell><text:p>世界<office:annotation-end office:name=\"table\"/>z</text:p></table:table-cell></table:table-row></table:table>");
        await DocumentOutputAssertions.Inspect(await Convert(input), path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors); var comment = Assert.Single(found.Annotations);
            Assert.Equal(new DocumentPosition(0, 5), comment.Start); Assert.Equal(new DocumentPosition(1, 2), comment.End);
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RangesCrossingRepeatBoundariesRequireExplicitLossAndKeepConformantComments(bool repeatedEnd)
    {
        var annotation = Annotation("x", "", "<text:p>body</text:p>");
        const string end = "<office:annotation-end office:name=\"x\"/>";
        var table = "<table:table><table:table-column/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell><text:p>a"
            + (repeatedEnd ? end : annotation) + "b</text:p></table:table-cell></table:table-row></table:table>";
        var content = repeatedEnd ? "<text:p>x" + annotation + "y</text:p>" + table : table + "<text:p>z" + end + "</text:p>";
        using var strict = Source(content);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(strict))).Failure);
        using var lossy = Source(content); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors); Assert.Equal(repeatedEnd ? 1 : 2, found.Annotations.Count);
            Assert.NotNull(found.Annotations[0].End);
            if (!repeatedEnd) { Assert.Null(found.Annotations[1].End); }
        });
        Assert.Single(sink.Diagnostics);
    }

    [Theory]
    [InlineData("<meta:date-string>Monday afternoon</meta:date-string>", "")]
    [InlineData("", "office:display=\"true\"")]
    [InlineData("", "svg:x=\"2cm\"")]
    public async Task UnmappedDisplayHintsRequireLossPermissionWithoutChangingTypedMetadataOrBody(string metadata, string attributes)
    {
        var annotation = Annotation(null, "<dc:creator>A</dc:creator><dc:date>2026-11-16T12:00:00Z</dc:date>" + metadata, "<text:p>keep body</text:p>");
        var content = "<text:p>" + annotation.Replace("<office:annotation ", "<office:annotation " + attributes + " ", StringComparison.Ordinal) + "text</text:p>";
        using var strict = Source(content);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(strict))).Failure);
        using var lossy = Source(content); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors); var comment = Assert.Single(found.Annotations);
            Assert.Equal("A", comment.Author); Assert.Equal("2026-11-16T12:00:00Z", comment.Date); Assert.Equal(new[] { "keep body" }, comment.Paragraphs);
        });
        Assert.Single(sink.Diagnostics);
    }

    [Fact]
    public async Task NestedCommentsAndNotesRequireLossPermissionButKeepTheOuterCommentText()
    {
        var inner = Annotation(null, "", "<text:p>nested comment</text:p>");
        var note = TextDocumentNoteTests.Note("footnote", "1", "<text:p>nested note</text:p>", "");
        var content = "<text:p>main" + Annotation(null, "", "<text:p>before" + inner + "middle" + note + "after</text:p>") + "</text:p>";
        using var strict = Source(content);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(strict))).Failure);
        using var lossy = Source(content); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            var found = DocumentAnnotations.Read(path); Assert.Empty(found.Errors); Assert.Equal(new[] { "beforemiddleafter" }, Assert.Single(found.Annotations).Paragraphs);
        });
        Assert.Equal(2, sink.Diagnostics.Count);
    }

    [Theory]
    [InlineData("10000-11-16T12:00:00Z")] [InlineData("-0001-11-16T12:00:00Z")]
    [InlineData("9999-12-31T24:00:00Z")]
    public async Task ValidDatesOutsideTheNativeCalendarDomainFailWithoutClamping(string date)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("<text:p>" + Annotation(null, "<dc:date>" + date + "</dc:date>", "<text:p>body</text:p>") + "</text:p>");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        }
    }

    [Fact]
    public async Task LargeCommentBodiesStreamWithoutRetainingTheirText()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 1, 100000 })
        {
            var body = string.Concat(Enumerable.Repeat("a世界🧮", count));
            using var input = Source("<text:p>main" + Annotation(null, "", "<text:p>" + body + "</text:p>") + "</text:p>");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            Assert.Equal(body, TextDocumentConversionTests.Text(TextDocumentConversionTests.Read(zip, "word/comments.xml").Root ?? throw new InvalidDataException()));
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AttributionAtTheWordLimitsIsExactAndLongerValuesFailWithoutTruncation(bool initials)
    {
        var name = initials ? "meta:creator-initials" : "dc:creator";
        var value = new string('a', (initials ? 9 : 255) - 2) + "🧮";
        using var valid = Source("<text:p>" + Annotation(null, "<" + name + ">" + value + "</" + name + ">", "<text:p>body</text:p>") + "</text:p>");
        await DocumentOutputAssertions.Inspect(await Convert(valid), path =>
        {
            var comment = Assert.Single(DocumentAnnotations.Read(path).Annotations); Assert.Equal(value, initials ? comment.Initials : comment.Author);
        });
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var invalid = Source("<text:p>" + Annotation(null, "<" + name + ">" + value + "x</" + name + ">", "<text:p>body</text:p>") + "</text:p>");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(invalid, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        }
    }

    [Fact]
    public async Task CommentListsInferParagraphStylesWithoutAdvancingMainStoryCounters()
    {
        const string list = "<text:list><text:list-item><text:p>before</text:p></text:list-item><text:list-item><text:p text:style-name=\"P\">after</text:p></text:list-item></text:list>";
        const string styles = "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\" style:list-style-name=\"L\"/><text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\" style:num-suffix=\".\"/></text:list-style></office:styles>";
        using var input = TextDocumentConversionTests.Package(list + "<text:p>call" + Annotation(null, "", list) + "</text:p>" + list, "", styles);
        await DocumentOutputAssertions.Inspect(await Convert(input), path =>
        {
            Assert.Equal(new[] { "1.", "2." }, DocumentNumbering.Labels(path, "word/comments.xml").Where(label => label is not null));
            Assert.Equal(new[] { "1.", "2.", "1.", "2." }, DocumentNumbering.Labels(path).Where(label => label is not null));
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CommentsInNotesOrHeadersNeedLossPermissionAndKeepSurroundingStoryText(bool header)
    {
        var paragraph = "<text:p>before" + Annotation(null, "", "<text:p>omitted comment</text:p>") + "after</text:p>";
        using var input = header
            ? TextDocumentConversionTests.Package("<text:p text:style-name=\"A\">main</text:p>", TextDocumentHeaderFooterTests.BodyStyles, TextDocumentHeaderFooterTests.Styles("<style:header>" + paragraph + "</style:header>", "", ""))
            : Source("<text:p>main" + TextDocumentNoteTests.Note("footnote", "1", paragraph, "") + "</text:p>");
        var bytes = input.ToArray();
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(input))).Failure);
        using var lossy = new MemoryStream(bytes, false); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path); Assert.Null(zip.GetEntry("word/comments.xml"));
            Assert.Contains("beforeafter", TextDocumentConversionTests.Read(zip, header ? "word/header1.xml" : "word/footnotes.xml").Descendants(W + "p").Select(TextDocumentConversionTests.Text));
        });
        Assert.Single(sink.Diagnostics);
    }

    private static MemoryStream Source(string content)
        => TextDocumentConversionTests.Package(content, "", "");
    private static string WriterHistory(string helper, string bookmark)
        => "<text:tracked-changes>" + DocumentDeletionTests.Deletion("<text:p>old " + bookmark +
            "<text:bookmark text:name=\"" + helper + "\"/>" + Annotation("__Annotation__21_1293742384", "", "<text:p>historical body</text:p>") +
            "selected<office:annotation-end office:name=\"__Annotation__21_1293742384\"/> text</text:p>") + "</text:tracked-changes>";
    private static string Annotation(string? name, string metadata, string body)
        => "<office:annotation " + MetadataNamespaces + (name is null ? "" : " office:name=\"" + name + "\"") + ">" + metadata + body + "</office:annotation>";
    private static Task<byte[]> Convert(MemoryStream input)
        => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());

    private static async Task<byte[]> Convert(MemoryStream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try
        {
            await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            return output.ToArray();
        }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }
}

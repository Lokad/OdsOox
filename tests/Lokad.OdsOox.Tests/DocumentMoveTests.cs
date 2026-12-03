using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentMoveTests
{
    private const string Moved = "Measure the real position.";
    private const string Date = "2026-11-16T12:34:56+02:30";
    private const string Change = """<text:change text:change-id="from"/>""";

    [Fact]
    public Task WriterWholeParagraphMoveRetainsBothLinkedRevisionsAndTheIndependentInsertion()
        => AssertQualifiedMove(false);

    [Fact]
    public Task WriterUpwardMoveEndsBeforeTheSurvivingParagraphsIndependentInsertion()
        => AssertQualifiedMove(true);

    private static async Task AssertQualifiedMove(bool upward)
    {
        using var source = Input("matching", upward);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var body = Assert.IsType<XElement>(Read(zip, "word/document.xml").Root?.Element(W + "body"));
            var paragraphs = body.Elements(W + "p").ToArray();
            Assert.Equal(["Opening", Moved, "Stays here", Moved, "Tail edited"], paragraphs.Select(Text));
            Assert.Empty(body.Descendants(W + "delText"));
            var ranges = new List<string>();
            foreach (var (side, paragraph) in new[] { (upward ? "To" : "From", paragraphs[1]), (upward ? "From" : "To", paragraphs[3]) })
            {
                var move = W + ("move" + side);
                var run = Assert.Single(paragraph.Elements(move));
                Assert.Equal(Moved, Assert.Single(run.Descendants(W + "t")).Value);
                var mark = Assert.IsType<XElement>(paragraph.Element(W + "pPr")?.Element(W + "rPr")?.Element(move));
                var start = Assert.Single(body.Elements(W + ("move" + side + "RangeStart")));
                var end = Assert.Single(body.Elements(W + ("move" + side + "RangeEnd")));
                Assert.Same(paragraph, start.NextNode);
                Assert.Same(paragraph, end.PreviousNode);
                Assert.Equal((string?)start.Attribute(W + "id"), (string?)end.Attribute(W + "id"));
                if (upward && side == "From") { Assert.Same(paragraphs[4], end.NextNode); }
                ranges.Add(Assert.IsType<XAttribute>(start.Attribute(W + "name")).Value);
                Assert.All(new[] { start, mark, run }, revision =>
                {
                    Assert.Equal("Avery", (string?)revision.Attribute(W + "author"));
                    Assert.Equal(Date, (string?)revision.Attribute(W + "date"));
                });
            }
            Assert.Equal(ranges[0], ranges[1]);
            var insertion = Assert.Single(body.Descendants(W + "ins"));
            Assert.Same(paragraphs[4], insertion.Parent);
            Assert.Equal(" edited", Text(insertion));
            Assert.Equal("Jo", (string?)insertion.Attribute(W + "author"));
            var startIds = body.Descendants()
                .Where(e => e.Name == W + "ins" || e.Name.LocalName.StartsWith("move", StringComparison.Ordinal)
                    && !e.Name.LocalName.EndsWith("RangeEnd", StringComparison.Ordinal))
                .Select(e => Assert.IsType<XAttribute>(e.Attribute(W + "id")).Value).ToArray();
            Assert.Equal(7, startIds.Distinct().Count());
        });
    }

    [Theory]
    [InlineData("different-id")]
    [InlineData("different-text")]
    [InlineData("different-author")]
    [InlineData("repeat-source")]
    [InlineData("overlapping-insertion")]
    [InlineData("unverified-producer")]
    public Task UnqualifiedMovesKeepPriorStrictRefusalAndIndependentLossyHistories(string mutation)
        => AssertUnqualifiedMove(mutation, false);

    [Fact]
    public Task AnUpwardMoveWithAnInsertionCrossingTheSurvivingParagraphFallsBack()
        => AssertUnqualifiedMove("crossing-tail", true);

    private static async Task AssertUnqualifiedMove(string mutation, bool upward)
    {
        using var source = Input(mutation, upward);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("authored comment on this change", Assert.Single(sink.Diagnostics).Message);
        sink.Diagnostics.Clear();
        source.Position = 0;
        var output = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(2, sink.Diagnostics.Count(d => d.Message.Contains("authored comment on this change", StringComparison.Ordinal)));
        using var zip = new ZipArchive(new MemoryStream(output));
        var part = Read(zip, "word/document.xml");
        Assert.DoesNotContain(part.Descendants(), node => node.Name.LocalName.StartsWith("move", StringComparison.Ordinal));
        Assert.Equal(mutation != "overlapping-insertion", part.Descendants(W + "delText").Any());
        Assert.Contains(part.Descendants(W + "ins"), item => Text(item) == " edited" && (string?)item.Attribute(W + "author") == "Jo");
    }

    [Fact]
    public async Task CandidateLookaheadRefundsRefusalAndCancellation()
    {
        using var source = Input("matching", false);
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), Convert, 32 * 1024 * 1024);
    }

    private static MemoryStream Input(string mutation, bool upward)
    {
        var from = Definition("from", "Avery", "2")
            .Replace("text:insertion", "text:deletion", StringComparison.Ordinal)
            .Replace("</text:deletion>", $"<text:p>{Moved}</text:p><text:p/></text:deletion>", StringComparison.Ordinal);
        var to = Definition("to", mutation == "different-author" ? "Other" : "Avery", mutation == "different-id" ? "3" : "2");
        var text = mutation == "different-text" ? "Measure a different position." : Moved;
        var overlapping = mutation == "overlapping-insertion";
        var start = overlapping ? DocumentInsertionTests.Start("overlap") : "";
        var end = overlapping ? DocumentInsertionTests.End("overlap") : "";
        var edit = DocumentInsertionTests.Start("edit") + " edited";
        var editEnd = DocumentInsertionTests.End("edit");
        var destination = $"<text:p>{DocumentInsertionTests.Start("to")}{text}</text:p>";
        var destinationEnd = DocumentInsertionTests.End("to");
        var body = $"<text:p>{start}Opening</text:p>";
        body += upward
            ? $"{destination}<text:p>{destinationEnd}Stays here</text:p><text:p>{Change}Tail{edit}"
                + (mutation == "crossing-tail" ? $"</text:p><text:p>{editEnd}Following</text:p>" : $"{editEnd}</text:p>")
            : $"<text:p>{Change}Stays here</text:p>{destination}<text:p>{destinationEnd}{end}Tail{edit}{editEnd}</text:p>";
        if (mutation == "repeat-source") { body += $"<text:p>{Change}Second use</text:p>"; }
        var definitions = from + to + DocumentInsertionTests.Definition("edit", "Jo", Date)
            + (overlapping ? DocumentInsertionTests.Definition("overlap", "Jo", Date) : "");
        var source = Package(DocumentInsertionTests.Content(body, definitions, null), "", "");
        return MetadataTestPackages.WithMetadata(source, mutation == "unverified-producer"
            ? "<meta:generator>Other producer</meta:generator>" : "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");

        static string Definition(string name, string author, string id)
            => DocumentInsertionTests.Definition(name, author, Date)
                .Replace("<dc:date>", $"""<loext:move-id xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0">{id}</loext:move-id><dc:date>""",
                    StringComparison.Ordinal);
    }
}

using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.DocumentInsertionTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentDeletionTests
{
    [Theory]
    [InlineData("A {d}<text:s/>C", "B", "A  C", "A B C")]
    [InlineData("A{d} C", "<text:s/>B", "A C", "A B C")]
    [InlineData("A {d}C", "B ", "A C", "A B C")]
    [InlineData("{d}C", "B ", "C", "B C")]
    [InlineData("A{d}", "<text:s/>B", "A", "A B")]
    [InlineData("A {d}", "B", "A", "A B")]
    [InlineData("A{d}C", " B ", "AC", "A B C")]
    [InlineData("A{d}C", " ", "AC", "A C")]
    public async Task ParagraphFragmentsPreserveDeletedBoundarySpacesIndependentlyOfCurrentWhitespace(string active, string deleted, string current, string prior)
    {
        using var input = Source("<text:p>" + active.Replace("{d}", "<text:change text:change-id=\"d\"/>", StringComparison.Ordinal) + "</text:p>", Deletion("<text:p>" + deleted + "</text:p>"), null);
        await Inspect(input, history => { Assert.Equal(new[] { current }, history.AcceptedParagraphs); Assert.Equal(new[] { prior }, history.RejectedParagraphs); });
    }

    [Fact]
    public async Task DeletedCharactersRemainInactiveAndRestoreTheirAuthoredAttribution()
    {
        using var input = Source("<text:p>before<text:change text:change-id=\"d\"/>after</text:p>", Deletion("<text:p><text:s/>removed<text:s/></text:p>"), null);
        await Inspect(input, history =>
        {
            Assert.Equal(new[] { "beforeafter" }, history.AcceptedParagraphs); Assert.Equal(new[] { "before removed after" }, history.RejectedParagraphs);
            var deleted = Assert.Single(history.Atoms, a => a.Changes.Count != 0);
            Assert.Equal(new RevisionAnnotation("del", "Zoë 🧮", "2026-11-16T12:34:56+02:30"), Assert.Single(deleted.Changes));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarlierInsertionAndLaterDeletionRemainOneNestedReviewStack(bool replacement)
    {
        const string change = "<text:change text:change-id='d'/>";
        const string date = "2026-11-16T12:00:00Z";
        var definitions = StackedDeletion("<text:p>Middle </text:p>") + Definition("a", "Alice", date) + Definition("b", "Alice", date);
        var middle = replacement ? Start("r") + "Fresh " + End("r") : "";
        if (replacement) { definitions += Definition("r", "Bob", "2026-11-16T12:25:00Z"); }
        var body = "<text:p>Before " + Start("a") + "Added " + End("a") + middle + change
            + Start("b") + "Last " + End("b") + "After.</text:p>";
        using var input = Source(body, definitions, null);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal([replacement ? "Before Added Fresh Last After." : "Before Added Last After."], history.AcceptedParagraphs);
            Assert.Equal(["Before After."], history.RejectedParagraphs);
            var deleted = Assert.Single(history.Atoms, atom => atom.Changes.Count == 2);
            Assert.Equal("Middle ", deleted.Text);
            Assert.Equal(new[]
            {
                new RevisionAnnotation("del", "Zoë 🧮", "2026-11-16T12:34:56+02:30"),
                new RevisionAnnotation("ins", "Alice", date),
            }, deleted.Changes);
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var child = Assert.Single(document.Descendants(W + "del"));
            Assert.Equal(W + "ins", child.Parent?.Name);
            Assert.NotEqual(child.Attribute(W + "id")?.Value, child.Parent?.Attribute(W + "id")?.Value);
        });
    }

    [Theory]
    [InlineData("footnote", "1")]
    [InlineData("endnote", "i")]
    public async Task EarlierInsertionInAnOrdinaryNoteSurvivesItsLaterDeletion(string kind, string citation)
    {
        const string date = "2026-11-16T12:00:00Z";
        var definitions = StackedDeletion("<text:p>Middle </text:p>") + Definition("a", "Alice", date)
            + Definition("b", "Alice", date) + Definition("i", "Independent Reviewer", date);
        var noteBody = "<text:p>Before " + Start("a") + "Added " + End("a") + "<text:change text:change-id='d'/>"
            + Start("b") + "Last " + End("b") + "After.</text:p>";
        var note = TextDocumentNoteTests.Note(kind, citation, noteBody, "");
        using var input = Source("<text:p>Call" + note + Start("i") + "Independent" + End("i") + " tail.</text:p>", definitions, null);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var part = kind == "footnote" ? "word/footnotes.xml" : "word/endnotes.xml";
            var history = DocumentRevisionHistory.Read(path, part);
            Assert.Empty(history.Errors);
            Assert.Equal(["", "", "Before Added Last After."], history.AcceptedParagraphs);
            Assert.Equal(["", "", "Before After."], history.RejectedParagraphs);
            var deleted = Assert.Single(history.Atoms, atom => atom.Changes.Count == 2);
            Assert.Equal("Middle ", deleted.Text);
            Assert.Equal(new[]
            {
                new RevisionAnnotation("del", "Zoë 🧮", "2026-11-16T12:34:56+02:30"),
                new RevisionAnnotation("ins", "Alice", date),
            }, deleted.Changes);
            Assert.Empty(Assert.Single(history.Atoms, atom => atom.Kind == kind + "Ref").Changes);

            using var zip = ZipFile.OpenRead(path);
            var body = Read(zip, "word/document.xml");
            var independent = Assert.Single(body.Descendants(W + "ins"));
            Assert.Equal("Independent Reviewer", independent.Attribute(W + "author")?.Value);
            Assert.Equal("Independent", Assert.Single(independent.Descendants(W + "t")).Value);
            Assert.Empty(body.Descendants(W + "del"));
            var child = Assert.Single(Read(zip, part).Descendants(W + "del"));
            Assert.Equal(W + "ins", child.Parent?.Name);
            Assert.NotEqual(independent.Attribute(W + "id")?.Value, child.Parent?.Attribute(W + "id")?.Value);
        });
    }

    [Theory]
    [InlineData("document", "")]
    [InlineData("footnote", "1")]
    [InlineData("endnote", "i")]
    public async Task EarlierInsertionInADeletionKeepsTheEntireBookmarkRange(string story, string citation)
    {
        const string historical = "<text:p>Cut <text:bookmark-start text:name='Saved Name'/>marked phrase"
            + "<text:bookmark-end text:name='Saved Name'/> ends. </text:p>";
        const string date = "2026-11-16T12:00:00Z";
        var definitions = StackedDeletion(historical) + Definition("a", "Alice", date) + Definition("b", "Alice", date);
        var paragraph = "<text:p>Before " + Start("a") + "Added " + End("a") + "<text:change text:change-id='d'/>"
            + Start("b") + "Last " + End("b") + "After.</text:p>";
        var inBody = story == "document";
        var body = inBody ? paragraph : "<text:p>Call" + TextDocumentNoteTests.Note(story, citation, paragraph, "") + " tail.</text:p>";
        using var input = Source(body, definitions, null);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var active = Read(zip, inBody ? "word/document.xml" : "word/" + story + "s.xml");
            var deletion = Assert.Single(active.Descendants(W + "del"));
            Assert.Equal("Zoë 🧮", deletion.Attribute(W + "author")?.Value);
            Assert.Equal(W + "ins", deletion.Parent?.Name);
            Assert.Equal("Alice", deletion.Parent?.Attribute(W + "author")?.Value);

            var start = Assert.Single(deletion.Elements(W + "bookmarkStart"));
            var end = Assert.Single(deletion.Elements(W + "bookmarkEnd"));
            Assert.Equal("OdsOox1", (string?)start.Attribute(W + "name"));
            Assert.Equal((string?)start.Attribute(W + "id"), (string?)end.Attribute(W + "id"));
            Assert.Equal("Cut ", string.Concat(start.ElementsBeforeSelf().Select(item => item.Value)));
            Assert.Equal("marked phrase", string.Concat(start.ElementsAfterSelf().TakeWhile(item => item != end).Select(item => item.Value)));
            Assert.Equal(" ends. ", string.Concat(end.ElementsAfterSelf().Select(item => item.Value)));
        });
    }

    [Theory]
    [InlineData("document", "")]
    [InlineData("footnote", "1")]
    [InlineData("endnote", "i")]
    public Task EarlierInsertionInADeletionKeepsBothLinkDestinations(string story, string citation) =>
        AssertEarlierInsertionKeepsBothLinks(story, citation, "Cut ", "", null);

    [Theory]
    [InlineData("document", "")]
    [InlineData("footnote", "1")]
    [InlineData("endnote", "i")]
    public Task EarlierInsertionInADeletionKeepsNamedTextBesideBothLinks(string story, string citation) =>
        AssertEarlierInsertionKeepsBothLinks(story, citation,
            "<text:span text:style-name='Historical'>Cut</text:span> ",
            "<style:style style:name='Historical' style:family='text'>"
            + "<style:text-properties fo:color='#9e184d' fo:font-style='italic'/></style:style>", "9E184D");

    private static async Task AssertEarlierInsertionKeepsBothLinks(string story, string citation, string prefix,
        string styles, string? color)
    {
        const string address = "https://example.test/stacked-review";
        const string target = """
            <text:p><text:bookmark-start text:name="live target"/>Target remains<text:bookmark-end text:name="live target"/></text:p>
            """;
        var historical = $"""
            <text:p>{prefix}<text:a xlink:type="simple" xlink:href="{address}">web reference</text:a> with
            <text:a xlink:href="#live%20target">local reference</text:a> ends. </text:p>
            """;
        const string date = "2026-11-16T12:00:00Z";
        var definitions = StackedDeletion(historical) + Definition("a", "Alice", date) + Definition("b", "Alice", date);
        var paragraph = "<text:p>Before " + Start("a") + "Added " + End("a") + "<text:change text:change-id='d'/>"
            + Start("b") + "Last " + End("b") + "After.</text:p>";
        var inBody = story == "document";
        var body = inBody ? paragraph : "<text:p>Call" + TextDocumentNoteTests.Note(story, citation, paragraph, "") + " tail.</text:p>";
        using var input = Package(Content(body + target, definitions, null), styles, "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var part = inBody ? "document.xml" : story + "s.xml";
            var active = inBody ? document : Read(zip, "word/" + part);
            var deletion = Assert.Single(active.Descendants(W + "del"));
            Assert.Equal("Zoë 🧮", deletion.Attribute(W + "author")?.Value);
            Assert.Equal(W + "ins", deletion.Parent?.Name);
            Assert.Equal("Alice", deletion.Parent?.Attribute(W + "author")?.Value);
            Assert.Empty(deletion.Descendants(W + "hyperlink"));

            var bookmark = Assert.Single(document.Descendants(W + "bookmarkStart"));
            var anchor = (string?)bookmark.Attribute(W + "name");
            Assert.NotNull(anchor);
            Assert.Equal([$" HYPERLINK \"{address}\" ", $" HYPERLINK \\l \"{anchor}\" "],
                deletion.Descendants(W + "delInstrText").Select(field => field.Value));
            Assert.Equal(["begin", "separate", "end", "begin", "separate", "end"],
                deletion.Descendants(W + "fldChar").Select(field => (string?)field.Attribute(W + "fldCharType")));
            Assert.Equal("Cut web reference with local reference ends. ",
                string.Concat(deletion.Descendants(W + "delText").Select(run => run.Value)));
            if (color is not null)
            {
                var styled = Assert.Single(deletion.Elements(W + "r"), run => (string?)run.Element(W + "delText") == "Cut");
                var runStyle = (string?)styled.Element(W + "rPr")?.Element(W + "rStyle")?.Attribute(W + "val");
                Assert.NotNull(runStyle);
                var definition = Assert.Single(Read(zip, "word/styles.xml").Descendants(W + "style"),
                    style => (string?)style.Attribute(W + "styleId") == runStyle);
                Assert.Equal(color, (string?)definition.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
                Assert.NotNull(definition.Element(W + "rPr")?.Element(W + "i"));
            }
            if (zip.GetEntry($"word/_rels/{part}.rels") is not null)
            {
                Assert.DoesNotContain(Read(zip, $"word/_rels/{part}.rels").Descendants(),
                    relation => (string?)relation.Attribute("Target") == address);
            }
        });
    }

    [Theory]
    [InlineData("document", "", "match")]
    [InlineData("footnote", "1", "match")]
    [InlineData("endnote", "i", "match")]
    [InlineData("footnote", "1", "styled")]
    [InlineData("endnote", "i", "styled-interior")]
    [InlineData("footnote", "1", "nested-style")]
    [InlineData("document", "", "sibling-styles")]
    [InlineData("document", "", "mixed-styles")]
    [InlineData("document", "", "link-tab")]
    [InlineData("footnote", "1", "link-break")]
    [InlineData("endnote", "i", "link-tab")]
    [InlineData("document", "", "link-two-tabs")]
    [InlineData("document", "", "entire-link-tab")]
    [InlineData("document", "", "different-target")]
    [InlineData("document", "", "live-text")]
    public async Task WholeDeletedLinkRetainsTheEarlierInsertionWithLossPermission(string story, string citation, string profile)
    {
        const string address = "https://example.test/stacked-review";
        const string bookmark = "live-target";
        const string date = "2026-11-16T12:00:00Z";
        var local = story == "endnote";
        var activeHref = local ? "#" + bookmark : address;
        var historicalHref = profile == "different-target" ? address + "/different" : activeHref;
        const string styles = """
            <style:style style:name="Historical" style:family="text">
              <style:text-properties fo:color="#284ab0" fo:font-style="italic"/>
            </style:style>
            """;
        const string span = "<text:span text:style-name='Historical'>";
        const string alternateStyle = """
            <style:style style:name="Alternate" style:family="text">
              <style:text-properties fo:color="#9e184d" fo:font-weight="bold"/>
            </style:style>
            """;
        var siblingStyles = profile == "sibling-styles";
        var mixedStyles = profile == "mixed-styles";
        var linkedControl = profile is "link-tab" or "link-break";
        var controlMarkup = profile switch
        {
            "link-tab" or "entire-link-tab" => "<text:tab/>",
            "link-break" => "<text:line-break/>",
            "link-two-tabs" => "<text:tab/><text:tab/>",
            _ => null,
        };
        var reviewedText = profile switch
        {
            "styled" or "styled-interior" => span + "review target</text:span>",
            "nested-style" => span + span + "review target</text:span></text:span>",
            "sibling-styles" => span + "review </text:span><text:span text:style-name='Alternate'>target</text:span>",
            "mixed-styles" => span + "review</text:span> plain <text:span text:style-name='Alternate'>target</text:span>"
                + "<text:s text:c='2'/>" + span + "last</text:span>",
            _ => controlMarkup is null ? "review target"
                : span + "review</text:span>" + controlMarkup + "<text:span text:style-name='Alternate'>target</text:span>",
        };
        var historical = $"<text:p><text:a xlink:href='{historicalHref}'>{reviewedText}</text:a></text:p>";
        var definitions = StackedDeletion(historical) + Definition("a", "Alice", date) + Definition("b", "Alice", date);
        var interior = profile == "styled-interior" || linkedControl || profile == "link-two-tabs";
        var wrapper = $"<text:a xlink:href='{activeHref}'>"
            + (interior ? span + "live lead</text:span>" : "")
            + End("a") + "<text:change text:change-id='d'/>" + Start("b")
            + (interior ? span + "<text:s/>live tail</text:span>" : profile == "live-text" ? "live" : "")
            + "</text:a>";
        var paragraph = "<text:p>Before " + Start("a") + "Added " + wrapper + "Later" + End("b") + " After.</text:p>";
        var body = story == "document" ? paragraph : "<text:p>Call" + TextDocumentNoteTests.Note(story, citation, paragraph, "") + "</text:p>";
        if (local) { body += $"<text:p><text:bookmark text:name='{bookmark}'/>Target.</text:p>"; }
        MemoryStream Input()
        {
            var input = Package(Content(body, definitions, null), siblingStyles || mixedStyles || controlMarkup is not null ? styles + alternateStyle : styles, "");
            MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
            return input;
        }

        var qualified = linkedControl || profile is "match" or "styled" or "styled-interior" or "sibling-styles" or "mixed-styles";
        var diagnosis = mixedStyles || linkedControl ? "Writer can drop part of the restored destination or flatten historical styles"
            : siblingStyles ? "Writer can drop part of the restored destination"
            : qualified && interior ? "Word reviews the earlier insertion in separate fragments"
            : qualified ? "Writer can extend a linked deletion" : "Earlier insertion history";
        using var strict = Input();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(strict, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(diagnosis, error.Diagnostic.Message, StringComparison.Ordinal);

        using var lossy = Input();
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(lossy, UnsupportedContentHandling.AllowLossy, diagnostics), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var active = Read(zip, story == "document" ? "word/document.xml" : "word/" + story + "s.xml");
            var deletions = active.Descendants(W + "del").ToArray();
            Assert.NotEmpty(deletions);
            var deletedText = deletions.SelectMany(deletion => deletion.Descendants(W + "delText")).ToArray();
            if (mixedStyles) { Assert.Equal("review plain target  last", string.Concat(deletedText.Select(text => text.Value))); }
            else if (controlMarkup is not null)
            {
                Assert.Equal(new[] { "review", "target" }, deletedText.Select(text => text.Value));
                var controlName = W + (profile == "link-break" ? "br" : "tab");
                var count = profile == "link-two-tabs" ? 2 : 1;
                var content = deletions.SelectMany(deletion => deletion.Descendants())
                    .Where(node => node.Name == W + "delText" || node.Name == controlName).ToArray();
                Assert.Equal(count, content.Count(node => node.Name == controlName));
                Assert.Equal("review" + new string('|', count) + "target",
                    string.Concat(content.Select(node => node.Name == W + "delText" ? node.Value : "|")));
            }
            else { Assert.Equal(siblingStyles ? ["review ", "target"] : ["review target"], deletedText.Select(text => text.Value)); }
            if (profile == "styled" || interior || siblingStyles || mixedStyles || controlMarkup is not null)
            {
                var properties = deletedText[0].Parent?.Element(W + "rPr");
                Assert.Equal("284AB0", properties?.Element(W + "color")?.Attribute(W + "val")?.Value);
                Assert.Equal("1", properties?.Element(W + "i")?.Attribute(W + "val")?.Value);
            }
            if (siblingStyles || mixedStyles || controlMarkup is not null)
            {
                var target = Assert.Single(deletedText, text => text.Value == "target");
                var properties = target.Parent?.Element(W + "rPr");
                Assert.Equal("9E184D", properties?.Element(W + "color")?.Attribute(W + "val")?.Value);
                Assert.Equal("1", properties?.Element(W + "b")?.Attribute(W + "val")?.Value);
            }
            if (qualified)
            {
                var deletion = Assert.Single(deletions);
                Assert.Equal(W + "ins", deletion.Parent?.Name);
                Assert.Equal("Alice", deletion.Parent?.Attribute(W + "author")?.Value);
                var hyperlinks = active.Descendants(W + "hyperlink").ToArray();
                Assert.Equal(interior ? ["live lead", " live tail"] : [], hyperlinks.Select(link => link.Value));
                Assert.DoesNotContain(deletion.Ancestors(), element => element.Name == W + "hyperlink");
                var field = Assert.Single(deletion.Descendants(W + "delInstrText"));
                Assert.Equal(local ? " HYPERLINK \\l \"OdsOox1\" " : $" HYPERLINK \"{address}\" ", field.Value);
            }
            else
            {
                Assert.All(deletions, deletion => Assert.DoesNotContain(deletion.Ancestors(), element => element.Name == W + "ins"));
                Assert.Empty(active.Descendants(W + "delInstrText"));
                if (profile == "live-text") { Assert.Contains(active.Descendants(W + "hyperlink"), link => link.Value == "live"); }
            }
        });
        Assert.Contains(diagnostics.Diagnostics, diagnostic => diagnostic.Message.Contains(diagnosis, StringComparison.Ordinal));
    }

    [Fact]
    public async Task EarlierInsertionWithARelativeLinkRetainsTheExistingDiagnostic()
    {
        const string historical = """
            <text:p>Cut <text:a xlink:href="../guide.odt">external document</text:a> ends. </text:p>
            """;
        const string date = "2026-11-16T12:00:00Z";
        var definitions = StackedDeletion(historical) + Definition("a", "Alice", date) + Definition("b", "Alice", date);
        var paragraph = "<text:p>Before " + Start("a") + "Added " + End("a") + "<text:change text:change-id='d'/>"
            + Start("b") + "Last " + End("b") + "After.</text:p>";
        using var input = Source(paragraph, definitions, null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var link = Assert.Single(document.Descendants(W + "hyperlink"));
            var deletion = Assert.Single(link.Elements(W + "del"));
            Assert.Equal("external document", Assert.Single(deletion.Descendants(W + "delText")).Value);
            Assert.DoesNotContain(W + "ins", deletion.Ancestors().Select(change => change.Name));
        });
        Assert.Contains("Earlier insertion history", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("footnote", "1")]
    [InlineData("endnote", "i")]
    public Task EarlierInsertionInAStyledNoteDeletionKeepsItsRunAndBothAuthors(string kind, string citation)
        => AssertStyledDeletionAsync(kind, citation, false);

    [Theory]
    [InlineData("footnote", "1")]
    [InlineData("endnote", "i")]
    public Task EarlierInsertionInATwoSpanNoteDeletionKeepsDistinctPaintAndBothAuthors(string kind, string citation)
        => AssertStyledDeletionAsync(kind, citation, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EarlierInsertionInAStyledBodyDeletionKeepsBothAuthorsAndRunFormatting(bool split)
        => AssertStyledDeletionAsync("document", "", split);

    private static async Task AssertStyledDeletionAsync(string kind, string citation, bool split)
    {
        const string styles = """
            <style:style style:name="Historical" style:family="text">
              <style:text-properties fo:color="#284ab0" fo:font-weight="bold"/>
            </style:style>
            <style:style style:name="Other" style:family="text">
              <style:text-properties fo:color="#8b254a" fo:font-weight="normal"/>
            </style:style>
            """;
        var historical = "<text:p><text:span text:style-name='Historical'>"
            + (split ? "Mid</text:span><text:span text:style-name='Other'>dle " : "Middle ")
            + "</text:span></text:p>";
        const string date = "2026-11-16T12:00:00Z";
        var definitions = StackedDeletion(historical) + Definition("a", "Alice", date)
            + Definition("b", "Alice", date) + Definition("i", "Main Reviewer", date);
        var paragraph = "<text:p>Before " + Start("a") + "Added " + End("a") + "<text:change text:change-id='d'/>"
            + Start("b") + "Last " + End("b") + "After.</text:p>";
        var inBody = kind == "document";
        var independentText = Start("i") + "Independent" + End("i") + " tail.</text:p>";
        var current = paragraph + "<text:p>" + independentText;
        if (!inBody)
        {
            var note = TextDocumentNoteTests.Note(kind, citation, paragraph, "");
            var other = TextDocumentNoteTests.Note(kind == "footnote" ? "endnote" : "footnote", kind == "footnote" ? "i" : "1",
                "<text:p>Peer note</text:p>", "");
            current = "<text:p>Call" + note + " and peer" + other + independentText;
        }
        using var input = Package(Content(current, definitions, null), styles, "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var main = Read(zip, "word/document.xml");
            var active = inBody ? main : Read(zip, "word/" + kind + "s.xml");
            var child = Assert.Single(active.Descendants(W + "del"));
            Assert.Equal("Zoë 🧮", child.Attribute(W + "author")?.Value);
            Assert.Equal(W + "ins", child.Parent?.Name);
            Assert.Equal("Alice", child.Parent?.Attribute(W + "author")?.Value);
            var runs = child.Elements(W + "r").ToArray();
            Assert.Equal(split ? new[] { "Mid", "dle " } : ["Middle "],
                runs.Select(run => run.Element(W + "delText")?.Value));
            Assert.Equal(split ? new[] { "284AB0", "8B254A" } : ["284AB0"],
                runs.Select(run => run.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val")?.Value));
            Assert.Equal("1", runs[0].Element(W + "rPr")?.Element(W + "b")?.Attribute(W + "val")?.Value);
            if (!inBody)
            {
                Assert.Empty(main.Descendants(W + "del"));
                Assert.Empty(Read(zip, kind == "footnote" ? "word/endnotes.xml" : "word/footnotes.xml").Descendants(W + "del"));
            }
            var independent = Assert.Single(main.Descendants(W + "ins"), insertion => insertion.Attribute(W + "author")?.Value == "Main Reviewer");
            Assert.Equal("Independent", Assert.Single(independent.Descendants(W + "t")).Value);
            Assert.NotEqual(independent.Attribute(W + "id")?.Value, child.Parent?.Attribute(W + "id")?.Value);
        });
    }

    [Theory]
    [InlineData("document", "mixed")]
    [InlineData("endnote", "mixed")]
    [InlineData("footnote", "three-spans")]
    [InlineData("footnote", "gap")]
    [InlineData("footnote", "edges")]
    [InlineData("footnote", "named-interior-spaces")]
    [InlineData("endnote", "named-interior-spaces")]
    [InlineData("footnote", "named-interior-break")]
    [InlineData("endnote", "named-interior-break")]
    public async Task EarlierInsertionInADeletionKeepsTheFullSequenceOfTextRuns(string story, string profile)
    {
        const string styles = """
            <style:style style:name="Blue" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
            <style:style style:name="Green" style:family="text"><style:text-properties fo:color="#246145"/></style:style>
            """;
        const string blue = "<text:span text:style-name='Blue'>old</text:span>";
        const string green = "<text:span text:style-name='Green'>tail</text:span>";
        const string final = "<text:span text:style-name='Blue'> end</text:span>";
        var (historical, text, colors) = profile switch
        {
            "mixed" => (blue + " between " + green + final + " ", "old between tail end ", new[] { "284AB0", "246145", "284AB0" }),
            "three-spans" => (blue + "<text:span text:style-name='Green'> tail</text:span>" + final,
                "old tail end", new[] { "284AB0", "246145", "284AB0" }),
            "gap" => (blue + " " + green, "old tail", new[] { "284AB0", "246145" }),
            "edges" => (" " + blue + " ", " old ", new[] { "284AB0" }),
            "named-interior-spaces" => ("<text:span text:style-name='Blue'>old <text:s text:c='2'/>tail </text:span>",
                "old   tail ", new[] { "284AB0" }),
            "named-interior-break" => ("<text:span text:style-name='Blue'>old<text:line-break/>tail </text:span>",
                "old\ntail ", new[] { "284AB0", "284AB0" }),
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };
        const string paragraph = "<text:p>before<text:change text:change-id='d'/>after</text:p>";
        var body = story == "document" ? paragraph : "<text:p>Call"
            + TextDocumentNoteTests.Note(story, story == "footnote" ? "1" : "i", paragraph, "") + "</text:p>";
        var part = story == "document" ? "word/document.xml" : "word/" + story + "s.xml";
        using var source = Package(Content(body, StackedDeletion("<text:p>" + historical + "</text:p>"), null), styles, "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var deletion = Assert.Single(Read(zip, part).Descendants(W + "del"));
            Assert.Equal("Zoë 🧮", deletion.Attribute(W + "author")?.Value);
            Assert.Equal(W + "ins", deletion.Parent?.Name);
            Assert.Equal("Alice", deletion.Parent?.Attribute(W + "author")?.Value);
            var payload = deletion.Descendants().Where(node => node.Name == W + "delText" || node.Name == W + "br").ToArray();
            Assert.Equal(text, string.Concat(payload.Select(node => node.Name == W + "br" ? "\n" : node.Value)));
            var colorsAtText = profile == "named-interior-break"
                ? payload.Where(node => node.Name == W + "delText")
                    .SelectMany(node => node.Ancestors(W + "r").First().Descendants(W + "color"))
                : deletion.Descendants(W + "color");
            Assert.Equal(colors, colorsAtText.Select(color => color.Attribute(W + "val")?.Value)
                .Where(color => color is "284AB0" or "246145"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarlierInsertionInAnOrdinaryTableCellSurvivesItsLaterDeletion(bool styled)
    {
        const string point = "<text:change text:change-id='d'/>";
        const string styles = """
            <style:style style:name="Historical" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
            """;
        var historical = styled ? "<text:span text:style-name='Historical'>old</text:span>" : "old";
        var body = "<table:table table:name='History'><table:table-column table:number-columns-repeated='2'/>"
            + "<table:table-row><table:table-cell><text:p>before" + point + "after</text:p></table:table-cell>"
            + "<table:table-cell><text:p>untouched</text:p></table:table-cell></table:table-row></table:table>";
        using var source = Package(Content(body, StackedDeletion("<text:p>" + historical + "</text:p>"), null), styles, "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var cells = document.Descendants(W + "tc").ToArray();
            Assert.Equal(2, cells.Length);
            var deletion = Assert.Single(cells[0].Descendants(W + "del"));
            Assert.Equal("Zoë 🧮", deletion.Attribute(W + "author")?.Value);
            Assert.Equal(W + "ins", deletion.Parent?.Name);
            Assert.Equal("Alice", deletion.Parent?.Attribute(W + "author")?.Value);
            Assert.Equal("old", Assert.Single(deletion.Descendants(W + "delText")).Value);
            Assert.Equal(styled, deletion.Descendants(W + "color").Any(color => color.Attribute(W + "val")?.Value == "284AB0"));
            Assert.Equal("untouched", Assert.Single(cells[1].Descendants(W + "t")).Value);
        });
    }

    private const string EarlierInsertionCellBody = """
        <table:table table:name="History"><table:table-column table:number-columns-repeated="2"/>
          <table:table-row><table:table-cell><text:p>before<text:change text:change-id="d"/>after</text:p></table:table-cell>
            <table:table-cell><text:p>untouched</text:p></table:table-cell></table:table-row></table:table>
        """;

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(65, false)]
    [InlineData(3, true)]
    public async Task EarlierInsertionInATableCellKeepsAdjacentStyledRuns(int spanCount, bool tab)
    {
        const string styles = """
            <style:style style:name="Old" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
            <style:style style:name="Other" style:family="text"><style:text-properties fo:color="#246145"/></style:style>
            <style:style style:name="Third" style:family="text"><style:text-properties fo:color="#7e375a"/></style:style>
            """;
        string[] names = ["Old", "Other", "Third"];
        string[] colors = ["284AB0", "246145", "7E375A"];
        var runs = Enumerable.Range(0, spanCount)
            .Select(index => (Text: $"Part {index} ", Name: names[index % names.Length], Color: colors[index % colors.Length]))
            .ToArray();
        var historical = string.Concat(runs.Select((run, index) =>
            $"<text:span text:style-name='{run.Name}'>{(tab && index == 1 ? "<text:tab/>" : "")}{run.Text}</text:span>"));
        var content = Content(EarlierInsertionCellBody, StackedDeletion("<text:p>" + historical + "</text:p>"), null);
        const string warning = "Earlier insertion history";
        if (tab)
        {
            using var strict = Package(content, styles, "");
            var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() =>
                DocumentInsertionBoundaryTests.Convert(strict, UnsupportedContentHandling.Strict, strictSink));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Contains(warning, Assert.Single(strictSink.Diagnostics).Message, StringComparison.Ordinal);
        }
        using var source = Package(content, styles, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var handling = tab ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict;
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source, handling, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var cells = Read(zip, "word/document.xml").Descendants(W + "tc").ToArray();
            Assert.Equal(2, cells.Length);
            var deletions = cells[0].Descendants(W + "del").ToArray();
            Assert.All(deletions, deletion => Assert.Equal("Zoë 🧮", deletion.Attribute(W + "author")?.Value));
            if (tab)
            {
                Assert.NotEmpty(deletions);
                Assert.All(deletions, deletion => Assert.Empty(deletion.Ancestors(W + "ins")));
                Assert.Single(deletions.Descendants(W + "tab"));
                Assert.Contains(warning, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            }
            else
            {
                var deletion = Assert.Single(deletions);
                Assert.Equal("Alice", Assert.Single(deletion.Ancestors(W + "ins")).Attribute(W + "author")?.Value);
                Assert.Equal(runs.Select(run => run.Color), deletion.Descendants(W + "color").Select(color => color.Attribute(W + "val")?.Value));
                Assert.Empty(sink.Diagnostics);
            }
            Assert.Equal(runs.Select(run => run.Text), deletions.Descendants(W + "delText").Select(node => node.Value));
            Assert.Equal("untouched", Assert.Single(cells[1].Descendants(W + "t")).Value);
        });
    }

    [Theory]
    [InlineData("first<text:tab/>middle", "first\tmiddle")]
    [InlineData("first<text:tab/>middle<text:tab/>last", "first\tmiddle\tlast")]
    [InlineData("first<text:tab/>middle</text:span><text:span text:style-name='Other'> last", "first\tmiddle last")]
    public Task EarlierInsertionInATableCellKeepsInteriorStyledTabs(string history, string reviewedText)
        => AssertEarlierCellInsertionWithControls(history, reviewedText, keepNamedPaint: false, mixed: false);

    [Theory]
    [InlineData("first<text:line-break/>middle", "first\nmiddle")]
    [InlineData("first<text:line-break/>middle<text:line-break/>last", "first\nmiddle\nlast")]
    [InlineData("first<text:line-break/>middle<text:tab/>last", "first\nmiddle\tlast")]
    public Task EarlierInsertionInATableCellKeepsInteriorStyledBreaks(string history, string reviewedText)
        => AssertEarlierCellInsertionWithControls(history, reviewedText, keepNamedPaint: true, mixed: false);

    [Theory]
    [InlineData("first middle", "first middle", true)]
    [InlineData("first<text:line-break/>middle", "first\nmiddle", true)]
    [InlineData("first <text:s text:c='2'/>middle", "first   middle", false)]
    public Task EarlierCellInsertionKeepsMixedTextAndExplicitInteriorSpaces(string history, string reviewedText, bool mixed)
        => AssertEarlierCellInsertionWithControls(history, reviewedText, keepNamedPaint: true, mixed);

    private static async Task AssertEarlierCellInsertionWithControls(string history, string reviewedText, bool keepNamedPaint, bool mixed)
    {
        const string styles = """
            <style:style style:name="Old" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
            <style:style style:name="Other" style:family="text"><style:text-properties fo:color="#246145"/></style:style>
            """;
        var leading = mixed ? "leading " : "";
        var trailing = mixed ? " trailing" : "";
        var historical = $"<text:p>{leading}<text:span text:style-name='Old'>{history}</text:span>{trailing}</text:p>";
        using var source = Package(Content(EarlierInsertionCellBody, StackedDeletion(historical), null), keepNamedPaint ? "" : styles, keepNamedPaint ? "<office:styles>" + styles + "</office:styles>" : "");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var cells = Read(zip, "word/document.xml").Descendants(W + "tc").ToArray();
            Assert.Equal(2, cells.Length);
            var deletion = Assert.Single(cells[0].Descendants(W + "del"));
            Assert.Equal("Zoë 🧮", deletion.Attribute(W + "author")?.Value);
            Assert.Equal("Alice", Assert.Single(deletion.Ancestors(W + "ins")).Attribute(W + "author")?.Value);
            var payload = deletion.Descendants()
                .Where(node => node.Name == W + "delText" || node.Name == W + "tab" || node.Name == W + "br").ToArray();
            var namedStyles = keepNamedPaint ? Read(zip, "word/styles.xml").Descendants(W + "style") : Enumerable.Empty<XElement>();
            Assert.Equal(leading + reviewedText + trailing, string.Concat(payload.Select(node => node.Name.LocalName switch
            {
                "tab" => "\t",
                "br" => "\n",
                _ => node.Value
            })));
            if (mixed)
            {
                Assert.Null(payload[0].Parent?.Element(W + "rPr")?.Element(W + "rStyle"));
                Assert.Null(payload[^1].Parent?.Element(W + "rPr")?.Element(W + "rStyle"));
            }
            if (keepNamedPaint)
            {
                var named = Assert.Single(payload, node => node.Name == W + "delText" && node.Value.StartsWith("first", StringComparison.Ordinal));
                var properties = Assert.IsType<XElement>(named.Parent?.Element(W + "rPr"));
                var styleId = properties.Element(W + "rStyle")?.Attribute(W + "val")?.Value;
                Assert.Equal("284AB0", Assert.Single(namedStyles, style => style.Attribute(W + "styleId")?.Value == styleId)
                    .Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val")?.Value);
                Assert.Null(properties.Element(W + "color"));
            }
            Assert.All(payload.Where(node => node.Name != W + "delText"), control =>
            {
                var properties = Assert.IsType<XElement>(control.Parent?.Element(W + "rPr"));
                Assert.Equal(keepNamedPaint ? null : "284AB0", properties.Element(W + "color")?.Attribute(W + "val")?.Value);
                if (keepNamedPaint)
                {
                    var id = properties.Element(W + "rStyle")?.Attribute(W + "val")?.Value;
                    var style = Assert.Single(namedStyles, element => element.Attribute(W + "styleId")?.Value == id);
                    Assert.Equal("284AB0", style.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val")?.Value);
                }
            });
            Assert.Equal("untouched", Assert.Single(cells[1].Descendants(W + "t")).Value);
        });
    }

    [Fact]
    public async Task EarlierCellInsertionWithBreakKeepsNamedAndEqualDirectPaintIndependent()
    {
        const string automatic = """
            <style:style style:name="Direct" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
            """;
        const string named = """
            <office:styles>
              <style:style style:name="Old" style:family="text">
                <style:text-properties xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"
                  fo:color="#284ab0" loext:opacity="100%"/>
              </style:style>
            </office:styles>
            """;
        const string deleted = """
            <text:p><text:span text:style-name="Old">first<text:line-break/>middle</text:span><text:span text:style-name="Direct"> last</text:span></text:p>
            """;
        using var source = Package(Content(EarlierInsertionCellBody, StackedDeletion(deleted), null), automatic, named);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var history = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "del"));
            Assert.Equal("Alice", Assert.Single(history.Ancestors(W + "ins")).Attribute(W + "author")?.Value);
            var control = Assert.Single(history.Descendants(W + "br"));
            var inherited = Assert.IsType<XElement>(control.Parent?.Element(W + "rPr"));
            var styleId = inherited.Element(W + "rStyle")?.Attribute(W + "val")?.Value;
            Assert.NotNull(styleId);
            Assert.Null(inherited.Element(W + "color"));
            Assert.DoesNotContain(inherited.Elements(), element => element.Name.LocalName == "textFill");
            var owner = Assert.Single(Read(zip, "word/styles.xml").Descendants(W + "style"), element =>
                element.Attribute(W + "styleId")?.Value == styleId);
            Assert.Equal("284AB0", owner.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val")?.Value);
            Assert.DoesNotContain(owner.Descendants(), element => element.Name.LocalName == "textFill");
            var direct = Assert.Single(history.Descendants(W + "delText"), element => element.Value == " last");
            Assert.Equal("284AB0", direct.Parent?.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val")?.Value);
        });
    }

    [Fact]
    public async Task EarlierCellInsertionKeepsPlainInteriorControlsBetweenNamedFragments()
    {
        const string deleted = """
            <text:p><text:span text:style-name="First">first </text:span>left<text:tab/>middle<text:line-break/>right <text:span text:style-name="Last">last</text:span></text:p>
            """;
        const string styles = """
            <office:styles>
              <style:style style:name="First" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
              <style:style style:name="Last" style:family="text"><style:text-properties fo:color="#246145"/></style:style>
            </office:styles>
            """;
        using var source = Package(Content(EarlierInsertionCellBody, StackedDeletion(deleted), null), "", styles);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var cells = Read(zip, "word/document.xml").Descendants(W + "tc").ToArray();
            Assert.Equal(2, cells.Length);
            var deletion = Assert.Single(cells[0].Descendants(W + "del"));
            Assert.Equal("Zoë 🧮", deletion.Attribute(W + "author")?.Value);
            Assert.Equal("Alice", Assert.Single(deletion.Ancestors(W + "ins")).Attribute(W + "author")?.Value);
            var payload = deletion.Descendants()
                .Where(node => node.Name == W + "delText" || node.Name == W + "tab" || node.Name == W + "br").ToArray();
            Assert.Equal(new[] { "first ", "left", "tab", "middle", "br", "right ", "last" },
                payload.Select(node => node.Name == W + "delText" ? node.Value : node.Name.LocalName));
            var stylesPart = Read(zip, "word/styles.xml");
            AssertNamedColor(payload[0], "284AB0");
            AssertNamedColor(payload[^1], "246145");
            Assert.All(payload[1..^1], node => Assert.Null(node.Parent?.Element(W + "rPr")?.Element(W + "rStyle")));
            Assert.Equal("untouched", Assert.Single(cells[1].Descendants(W + "t")).Value);

            void AssertNamedColor(XElement text, string expected)
            {
                var run = Assert.IsType<XElement>(text.Parent?.Element(W + "rPr"));
                var styleId = Assert.IsType<XElement>(run.Element(W + "rStyle")).Attribute(W + "val")?.Value;
                var style = Assert.Single(stylesPart.Descendants(W + "style"), s => s.Attribute(W + "styleId")?.Value == styleId);
                Assert.Equal(expected, style.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val")?.Value);
                Assert.Null(run.Element(W + "color"));
            }
        });
    }

    [Fact]
    public async Task EarlierCellInsertionKeepsExplicitSpacesInsidePlainDeletedText()
    {
        const string deleted = """
            <text:p><text:span text:style-name="Old">first </text:span>left <text:s text:c="2"/>right</text:p>
            """;
        const string named = """
            <office:styles>
              <style:style style:name="Old" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
            </office:styles>
            """;
        using var source = Package(Content(EarlierInsertionCellBody, StackedDeletion(deleted), null), "", named);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var deletion = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "del"));
            Assert.Equal("Alice", Assert.Single(deletion.Ancestors(W + "ins")).Attribute(W + "author")?.Value);
            var payload = deletion.Descendants(W + "delText").ToArray();
            Assert.Equal("first left   right", string.Concat(payload.Select(part => part.Value)));
            Assert.NotNull(payload[0].Parent?.Element(W + "rPr")?.Element(W + "rStyle"));
            Assert.All(payload[1..], part => Assert.Null(part.Parent?.Element(W + "rPr")?.Element(W + "rStyle")));
            Assert.All(payload.Where(part => part.Value.StartsWith(' ') || part.Value.EndsWith(' ')),
                part => Assert.Equal("preserve", part.Attribute(XNamespace.Xml + "space")?.Value));
        });
    }

    [Theory]
    [InlineData(true, "first left\n   right")]
    [InlineData(false, "first left   \nright")]
    public async Task EarlierCellInsertionKeepsExplicitSpacesBesideManualBreak(bool indent, string restored)
    {
        const string spaces = " <text:s text:c='2'/>";
        const string lineBreak = "<text:line-break/>";
        var controls = indent ? lineBreak + spaces : spaces + lineBreak;
        var deleted = $"<text:p><text:span text:style-name='Old'>first </text:span>left{controls}right</text:p>";
        const string styles = """
            <office:styles>
              <style:style style:name="Old" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
            </office:styles>
            """;
        using var source = Package(Content(EarlierInsertionCellBody, StackedDeletion(deleted), null), "", styles);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var deletion = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "del"));
            Assert.Equal("Alice", Assert.Single(deletion.Ancestors(W + "ins")).Attribute(W + "author")?.Value);
            var payload = deletion.Descendants().Where(node => node.Name == W + "delText" || node.Name == W + "br").ToArray();
            Assert.Equal(restored, string.Concat(payload.Select(part => part.Name == W + "br" ? "\n" : part.Value)));
            Assert.NotNull(payload[0].Parent?.Element(W + "rPr")?.Element(W + "rStyle"));
            Assert.All(payload[1..], part => Assert.Null(part.Parent?.Element(W + "rPr")?.Element(W + "rStyle")));
            Assert.All(payload.Where(part => part.Value.StartsWith(' ') || part.Value.EndsWith(' ')),
                part => Assert.Equal("preserve", part.Attribute(XNamespace.Xml + "space")?.Value));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EarlierCellInsertionKeepsAdjacentPlainTabAndBreak(bool tabFirst)
    {
        var pair = tabFirst ? "<text:tab/><text:line-break/>" : "<text:line-break/><text:tab/>";
        var deleted = $"<text:p><text:span text:style-name='Old'>first </text:span>left{pair}right</text:p>";
        const string styles = """
            <office:styles>
              <style:style style:name="Old" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
            </office:styles>
            """;
        using var source = Package(Content(EarlierInsertionCellBody, StackedDeletion(deleted), null), "", styles);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var deletion = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "del"));
            Assert.Equal("Alice", Assert.Single(deletion.Ancestors(W + "ins")).Attribute(W + "author")?.Value);
            var payload = deletion.Descendants()
                .Where(node => node.Name == W + "delText" || node.Name == W + "tab" || node.Name == W + "br").ToArray();
            Assert.Equal(new[] { "first ", "left", tabFirst ? "tab" : "br", tabFirst ? "br" : "tab", "right" },
                payload.Select(node => node.Name == W + "delText" ? node.Value : node.Name.LocalName));
            Assert.NotNull(payload[0].Parent?.Element(W + "rPr")?.Element(W + "rStyle"));
            Assert.All(payload[1..], part => Assert.Null(part.Parent?.Element(W + "rPr")?.Element(W + "rStyle")));
        });
    }

    [Theory]
    [InlineData("<text:tab/>first<text:span text:style-name='Old'>last</text:span>")]
    [InlineData("<text:span text:style-name='Old'>first</text:span>middle<text:line-break/>")]
    [InlineData("<text:span text:style-name='Old'>first</text:span>left<text:tab/><text:line-break/><text:tab/>right")]
    [InlineData("<text:span text:style-name='Old'>first</text:span>left<text:tab/><text:tab/>right")]
    [InlineData("<text:span text:style-name='Old'>first</text:span>left<text:s/><text:tab/>right")]
    [InlineData("<text:span text:style-name='Old'>first<text:tab/></text:span>")]
    [InlineData("<text:span text:style-name='Old'>first<text:tab/><text:tab/>last</text:span>")]
    [InlineData("<text:span text:style-name='Old'>first</text:span><text:tab/><text:span text:style-name='Old'>last</text:span>")]
    [InlineData("<text:span text:style-name='Old'><text:line-break/>last</text:span>")]
    [InlineData("<text:span text:style-name='Old'>first<text:line-break/></text:span>")]
    [InlineData("<text:span text:style-name='Old'>first<text:line-break/><text:tab/>last</text:span>")]
    [InlineData("<text:span text:style-name='Old'>first<text:line-break/><text:line-break/>last</text:span>")]
    [InlineData("<text:span text:style-name='Old'>first</text:span><text:line-break/><text:span text:style-name='Old'>last</text:span>")]
    [InlineData("<text:span text:style-name='Old'><text:s/>last</text:span>")]
    [InlineData("first<text:s/><text:span text:style-name='Old'>last</text:span>")]
    public async Task EarlierInsertionInATableCellRefusesOtherInlineControls(string history)
    {
        const string styles = """
            <style:style style:name="Old" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
            """;
        var content = Content(EarlierInsertionCellBody, StackedDeletion("<text:p>" + history + "</text:p>"), null);
        using var source = Package(content, styles, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("Earlier insertion history", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nonplain")]
    [InlineData("styled-wrapped-main")]
    [InlineData("styled-section")]
    [InlineData("merged-cell")]
    [InlineData("wrapped-note")]
    [InlineData("styled-wrapped-note")]
    [InlineData("nested-styled-spans-note")]
    [InlineData("whitespace-styled-span-note")]
    [InlineData("styled-spaces-main")]
    [InlineData("styled-trailing-space-note")]
    [InlineData("styled-break-main")]
    [InlineData("styled-trailing-break-note")]
    [InlineData("styled-multiple-breaks-note")]
    [InlineData("styled-break-and-space-note")]
    [InlineData("styled-tab-note")]
    [InlineData("reused")]
    public async Task UnqualifiedEarlierInsertionKeepsTheLaterDeletionWithLossPermission(string boundary)
    {
        const string point = "<text:change text:change-id='d'/>";
        var paragraph = "<text:p>before" + point + "after</text:p>";
        var note = boundary is "wrapped-note" or "styled-wrapped-note" or "nested-styled-spans-note"
            or "whitespace-styled-span-note" or "styled-trailing-space-note"
            or "styled-trailing-break-note" or "styled-multiple-breaks-note" or "styled-break-and-space-note" or "styled-tab-note";
        var body = boundary switch
        {
            "merged-cell" => "<table:table><table:table-column table:number-columns-repeated='2'/>"
                + "<table:table-row><table:table-cell table:number-columns-spanned='2'>" + paragraph
                + "</table:table-cell><table:covered-table-cell/></table:table-row></table:table>",
            "wrapped-note" or "styled-wrapped-note" => "<text:p>call" + TextDocumentNoteTests.Note("footnote", "1",
                "<text:p>before<text:span>" + point + "</text:span>after</text:p>", "") + "</text:p>",
            "styled-wrapped-main" => "<text:p>before<text:span>" + point + "</text:span>after</text:p>",
            "styled-section" => "<text:section text:name='Section'>" + paragraph + "</text:section>",
            "reused" => paragraph + paragraph,
            _ when note => "<text:p>call" + TextDocumentNoteTests.Note("footnote", "1", paragraph, "") + "</text:p>",
            _ => paragraph,
        };
        var historical = boundary switch
        {
            "nonplain" => "<text:span>old</text:span>",
            "styled-wrapped-main" or "styled-section" or "styled-wrapped-note" => "<text:span text:style-name='Historical'>old</text:span>",
            "nested-styled-spans-note" => "<text:span text:style-name='Historical'>"
                + "<text:span text:style-name='Other'>old</text:span></text:span>",
            "whitespace-styled-span-note" => "<text:span text:style-name='Historical'>old</text:span>"
                + "<text:span text:style-name='Other'> </text:span>",
            "styled-spaces-main" => "<text:span text:style-name='Historical'>old <text:s text:c='2'/>tail </text:span>",
            "styled-trailing-space-note" => "<text:span text:style-name='Historical'>old<text:s text:c='2'/></text:span>",
            "styled-break-main" => "<text:span text:style-name='Historical'>old<text:line-break/>tail</text:span>",
            "styled-trailing-break-note" => "<text:span text:style-name='Historical'>old<text:line-break/></text:span>",
            "styled-multiple-breaks-note" => "<text:span text:style-name='Historical'>old<text:line-break/>tail<text:line-break/>last</text:span>",
            "styled-break-and-space-note" => "<text:span text:style-name='Historical'>old<text:s/>next<text:line-break/>tail</text:span>",
            "styled-tab-note" => "<text:span text:style-name='Historical'>old<text:tab/>tail</text:span>",
            _ => "old",
        };
        const string styles = """
            <style:style style:name="Historical" style:family="text"><style:text-properties fo:color="#284ab0"/></style:style>
            <style:style style:name="Other" style:family="text"><style:text-properties fo:color="#246145"/></style:style>
            """;
        var definitions = StackedDeletion("<text:p>" + historical + "</text:p>");
        using var strict = Package(Content(body, definitions, null), styles, "");
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(strict, UnsupportedContentHandling.Strict, strictSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("Earlier insertion history", Assert.Single(strictSink.Diagnostics).Message, StringComparison.Ordinal);

        using var lossy = Package(Content(body, definitions, null), styles, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            var history = note ? DocumentRevisionHistory.Read(path, "word/footnotes.xml") : DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            if (boundary is "whitespace-styled-span-note" or "styled-spaces-main" or "styled-trailing-space-note")
            {
                var removed = history.Atoms.Where(atom => atom.Changes.Count != 0).ToArray();
                var expected = boundary switch
                {
                    "styled-spaces-main" => "old   tail ",
                    "styled-trailing-space-note" => "old  ",
                    _ => "old ",
                };
                Assert.Equal(expected, string.Concat(removed.Select(atom => atom.Text)));
                Assert.All(removed, atom => Assert.Equal("del", Assert.Single(atom.Changes).Kind));
                return;
            }
            var inlineControl = boundary switch
            {
                "styled-break-main" => "old\ntail",
                "styled-trailing-break-note" => "old\n",
                "styled-multiple-breaks-note" => "old\ntail\nlast",
                "styled-break-and-space-note" => "old next\ntail",
                "styled-tab-note" => "old\ttail",
                _ => null,
            };
            if (inlineControl is not null)
            {
                using var zip = ZipFile.OpenRead(path);
                var part = Read(zip, note ? "word/footnotes.xml" : "word/document.xml");
                var deletions = part.Descendants(W + "del").ToArray();
                Assert.NotEmpty(deletions);
                Assert.All(deletions, deletion => Assert.Empty(deletion.Ancestors(W + "ins")));
                var payload = deletions.SelectMany(deletion => deletion.Descendants()).Select(node =>
                    node.Name == W + "br" ? "\n" : node.Name == W + "tab" ? "\t" : node.Name == W + "delText" ? node.Value : "");
                Assert.Equal(inlineControl, string.Concat(payload));
                return;
            }
            Assert.All(history.Atoms.Where(atom => atom.Text == "old"), atom => Assert.Equal("del", Assert.Single(atom.Changes).Kind));
            Assert.Equal(boundary == "reused" ? 2 : 1, history.Atoms.Count(atom => atom.Text == "old"));
        });
    }

    [Theory]
    [InlineData("document", "", "two")]
    [InlineData("footnote", "1", "two")]
    [InlineData("endnote", "i", "two")]
    [InlineData("document", "", "one")]
    [InlineData("document", "", "outside")]
    [InlineData("document", "", "point")]
    public async Task EarlierInsertionKeepsNamedTextInsideOneHistoricalBookmark(string story, string citation, string profile)
    {
        const string styles = """
            <style:style style:name="Red" style:family="text"><style:text-properties fo:color="#ac182b" fo:font-weight="bold"/></style:style>
            <style:style style:name="Blue" style:family="text"><style:text-properties fo:color="#1b4290" fo:font-style="italic"/></style:style>
            """;
        const string firstRun = "<text:span text:style-name='Red'>marked</text:span>";
        const string secondRun = "<text:span text:style-name='Blue'>phrase</text:span>";
        const string start = "<text:bookmark-start text:name='Saved Name'/>";
        const string end = "<text:bookmark-end text:name='Saved Name'/>";
        var marked = profile switch
        {
            "two" => start + firstRun + " " + secondRun + end,
            "one" => start + firstRun + " phrase" + end,
            "outside" => start + firstRun + end + " " + secondRun,
            "point" => "<text:bookmark text:name='Saved Name'/>" + firstRun + " " + secondRun,
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };
        var paragraph = "<text:p>Before <text:change text:change-id='d'/>"
            + "<text:bookmark-start text:name='Peer'/>After.<text:bookmark-end text:name='Peer'/></text:p>";
        var inBody = story == "document";
        var body = inBody ? paragraph : "<text:p>Call" + TextDocumentNoteTests.Note(story, citation, paragraph, "") + " tail.</text:p>";
        var content = Content(body, StackedDeletion("<text:p>Cut " + marked + " ends. </text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var supported = profile is "one" or "two";
        using var strict = Package(content, styles, "");
        if (!supported)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() =>
                DocumentInsertionBoundaryTests.Convert(strict, UnsupportedContentHandling.Strict, sink));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Contains("Earlier insertion history", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        }
        using var input = Package(content, styles, "");
        var policy = supported ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy;
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var active = Read(zip, inBody ? "word/document.xml" : "word/" + story + "s.xml");
            var deletions = active.Descendants(W + "del").ToArray();
            Assert.Equal("Cut marked phrase ends. ", string.Concat(deletions.SelectMany(d => d.Descendants(W + "delText")).Select(n => n.Value)));
            var livePeer = Assert.Single(active.Descendants(W + "bookmarkStart"), marker => !marker.Ancestors(W + "del").Any());
            var liveEnd = Assert.Single(active.Descendants(W + "bookmarkEnd"), marker => marker.Attribute(W + "id")?.Value == livePeer.Attribute(W + "id")?.Value);
            Assert.Equal("After.", string.Concat(livePeer.ElementsAfterSelf().TakeWhile(node => node != liveEnd).Select(node => node.Value)));
            if (!supported)
            {
                Assert.All(deletions, deletion => Assert.NotEqual(W + "ins", deletion.Parent?.Name));
                return;
            }

            var deletion = Assert.Single(deletions);
            Assert.Equal("Zoë 🧮", deletion.Attribute(W + "author")?.Value);
            Assert.Equal(W + "ins", deletion.Parent?.Name);
            Assert.Equal("Alice", deletion.Parent?.Attribute(W + "author")?.Value);
            var first = Assert.Single(deletion.Elements(W + "bookmarkStart"));
            var last = Assert.Single(deletion.Elements(W + "bookmarkEnd"));
            Assert.Equal(first.Attribute(W + "id")?.Value, last.Attribute(W + "id")?.Value);
            Assert.NotEqual(livePeer.Attribute(W + "id")?.Value, first.Attribute(W + "id")?.Value);
            var runs = first.ElementsAfterSelf().TakeWhile(node => node != last).ToArray();
            Assert.Equal("marked phrase", string.Concat(runs.Select(node => node.Value)));
            var red = Assert.Single(runs, node => node.Value == "marked").Element(W + "rPr");
            Assert.Equal("AC182B", red?.Element(W + "color")?.Attribute(W + "val")?.Value);
            Assert.Equal("1", red?.Element(W + "b")?.Attribute(W + "val")?.Value);
            if (profile == "two")
            {
                var blue = Assert.Single(runs, node => node.Value == "phrase").Element(W + "rPr");
                Assert.Equal("1B4290", blue?.Element(W + "color")?.Attribute(W + "val")?.Value);
                Assert.Equal("1", blue?.Element(W + "i")?.Attribute(W + "val")?.Value);
            }
            if (!inBody) { Assert.Empty(Read(zip, "word/document.xml").Descendants(W + "del")); }
        });
    }

    private static string StackedDeletion(string body) => Deletion(body).Replace("</text:changed-region>",
        """
        <text:insertion><office:change-info xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:creator>Alice</dc:creator><dc:date>2026-11-16T12:00:00Z</dc:date></office:change-info></text:insertion></text:changed-region>
        """, StringComparison.Ordinal);

    [Theory]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public async Task ADeletedNoteKeepsItsOwnBodyBetweenTwoLiveNotes(string kind)
    {
        string Note(string text) => TextDocumentNoteTests.Note(kind, "1", $"<text:p>{text}</text:p>", "");
        var body = $"<text:p>First{Note("Alpha")}</text:p><text:p>Before <text:change text:change-id='d'/>After</text:p>"
            + $"<text:p>Last{Note("Gamma")}</text:p>";
        using var input = Source(body, Deletion($"<text:p>Removed {Note("Beta")}<text:s/>together </text:p>"), null);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.Strict, strictSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("numbering later notes", Assert.Single(strictSink.Diagnostics).Message, StringComparison.Ordinal);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var noteReference = W + (kind + "Reference");
            var references = document.Descendants(noteReference).ToArray();
            Assert.Equal(new[] { "1", "2", "3" }, references.Select(reference => (string?)reference.Attribute(W + "id")));
            var revision = Assert.Single(document.Descendants(W + "del"));
            Assert.Same(references[1], Assert.Single(revision.Descendants(noteReference)));
            Assert.Equal("Removed  together ", string.Concat(revision.Descendants(W + "delText").Select(run => run.Value)));
            var notes = Read(zip, $"word/{kind}s.xml");
            Assert.Equal("Alpha", Text("1"));
            Assert.Equal("Beta", Text("2"));
            Assert.Equal("Gamma", Text("3"));

            string Text(string id) => string.Concat(Assert.Single(notes.Descendants(W + kind),
                note => (string?)note.Attribute(W + "id") == id).Descendants(W + "t").Select(run => run.Value));
        });
        Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("footnote", false)]
    [InlineData("endnote", false)]
    [InlineData("footnote", true)]
    public async Task DeletedNoteGettersUseTheFollowingDeclaration(string kind, bool formulaDisplay)
    {
        const string declaration = """
            <text:user-field-decls>
              <text:user-field-decl text:name="ReviewLabel" office:value-type="string" office:string-value="Amber"/>
            </text:user-field-decls>
            """;
        const string live = "<text:p>Live <text:user-field-get text:name='ReviewLabel'>Amber</text:user-field-get>"
            + "<text:change text:change-id='d'/> after.</text:p>";
        var display = formulaDisplay ? " text:display='formula'" : "";
        var note = TextDocumentNoteTests.Note(kind, "1",
            $"<text:p>Historical <text:user-field-get text:name='ReviewLabel'{display}>Amber</text:user-field-get></text:p>", "");
        using var source = Source(declaration + live, Deletion($"<text:p>Released {note} here.</text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            const string getter = @"DOCVARIABLE ""ReviewLabel"" \* MERGEFORMAT";
            Assert.Equal(getter, Assert.Single(document.Descendants(W + "instrText")).Value.Trim());
            var deletion = Assert.Single(document.Descendants(W + "del"));
            var reference = Assert.Single(deletion.Descendants(W + (kind + "Reference")));
            var noteId = (string?)reference.Attribute(W + "id");
            var historical = Assert.Single(Read(zip, $"word/{kind}s.xml").Descendants(W + kind),
                item => (string?)item.Attribute(W + "id") == noteId);
            Assert.Equal("Historical Amber", string.Concat(historical.Descendants(W + "t").Select(run => run.Value)));
            var noteFields = historical.Descendants(W + "instrText");
            if (formulaDisplay) { Assert.Empty(noteFields); }
            else { Assert.Equal(getter, Assert.Single(noteFields).Value.Trim()); }
            var value = Assert.Single(Read(zip, "word/settings.xml").Descendants(W + "docVar"));
            Assert.Equal("ReviewLabel", (string?)value.Attribute(W + "name"));
            Assert.Equal("Amber", (string?)value.Attribute(W + "val"));
        });
        Assert.Contains(sink.Diagnostics, item => item.Message.Contains("numbering later notes", StringComparison.Ordinal));
        Assert.Equal(formulaDisplay, sink.Diagnostics.Any(item => item.Message.Contains("formula-display", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ADeletedNoteGetterStillRequiresItsDeclaration()
    {
        var note = TextDocumentNoteTests.Note("endnote", "i",
            "<text:p><text:user-field-get text:name='Missing'>Historical</text:user-field-get></text:p>", "");
        using var source = Source("<text:p>Live <text:change text:change-id='d'/></text:p>",
            Deletion($"<text:p>Released {note}</text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Contains("preceding declaration", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public async Task AStyledDeletionKeepsTheAutomaticNoteInTheSameRevision(string kind)
    {
        var note = TextDocumentNoteTests.Note(kind, "1", "<text:p>Historical body</text:p>", "");
        var deleted = $"""
            <text:p>Start <text:span text:style-name="Red">before</text:span>{note}<text:span text:style-name="Green">after</text:span> end</text:p>
            """;
        using var input = Package(Content("<text:p>Live <text:change text:change-id='d'/>text</text:p>", Deletion(deleted), null),
            "", HistoricalBookmarkStyles);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var revision = Assert.Single(document.Descendants(W + "del"));
            var reference = Assert.Single(document.Descendants(W + (kind + "Reference")));
            Assert.Collection(revision.Elements(W + "r"),
                run => Assert.Equal("Start ", run.Value),
                run => VerifyInk(run, "before", "B62A33"),
                run => Assert.Same(reference, Assert.Single(run.Elements(W + (kind + "Reference")))),
                run => VerifyInk(run, "after", "1C6837"),
                run => Assert.Equal(" end", run.Value));

            var id = (string?)reference.Attribute(W + "id");
            var historical = Assert.Single(Read(zip, $"word/{kind}s.xml").Descendants(W + kind),
                n => (string?)n.Attribute(W + "id") == id);
            Assert.Equal("Historical body", Assert.Single(historical.Descendants(W + "t")).Value);

            static void VerifyInk(XElement run, string text, string ink)
            {
                Assert.Equal(text, Assert.Single(run.Elements(W + "delText")).Value);
                Assert.Equal(ink, (string?)run.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
            }
        });
        Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("footnote", "footnote", "footnote", true)]
    [InlineData("endnote", "endnote", "endnote", true)]
    [InlineData("footnote", "endnote", "footnote", true)]
    [InlineData("footnote", "endnote", "endnote", false)]
    public async Task MultipleAutomaticNotesKeepTheirOrderAndBodiesInOneDeletion(string first, string second, string third, bool writer)
    {
        string[] kinds = [first, second, third];
        var runs = kinds.Select((kind, index) => TextDocumentNoteTests.Note(kind, "1", $"<text:p>Historical body {index + 1}</text:p>",
            writer ? "text:id='ftn0'" : $"text:id='history{index + 1}'"));
        var deleted = "<text:p>Start " + string.Join(" between ", runs) + " end</text:p>";
        using var input = Source("<text:p>Live <text:change text:change-id='d'/>text</text:p>", Deletion(deleted), null);
        if (writer) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var revision = Assert.Single(document.Descendants(W + "del"));
            var references = revision.Descendants().Where(node => node.Name == W + "footnoteReference" || node.Name == W + "endnoteReference").ToArray();
            Assert.Equal(kinds.Select(kind => W + (kind + "Reference")), references.Select(node => node.Name));
            Assert.Equal("Start  between  between  end", string.Concat(revision.Descendants(W + "delText").Select(run => run.Value)));
            for (var index = 0; index < references.Length; index++)
            {
                var id = (string?)references[index].Attribute(W + "id");
                var kind = kinds[index];
                var history = Assert.Single(Read(zip, $"word/{kind}s.xml").Descendants(W + kind),
                    note => (string?)note.Attribute(W + "id") == id);
                Assert.Equal($"Historical body {index + 1}", Assert.Single(history.Descendants(W + "t")).Value);
            }
        });
        Assert.Contains("pending deleted notes when numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "ftn0", false)]
    [InlineData(true, "arbitrary", false)]
    [InlineData(true, "ftn0", true)]
    public async Task DuplicateNoteIdsOutsideWriterHistoryPlaceholdersFail(bool writer, string name, bool liveCollision)
    {
        var note = TextDocumentNoteTests.Note("footnote", "1", "<text:p>Body</text:p>", $"text:id='{name}'");
        var body = "<text:p>Live <text:change text:change-id='d'/>text" + (liveCollision ? note : "") + "</text:p>";
        var deletion = Deletion("<text:p>Start " + note + (liveCollision ? "" : note) + " end</text:p>");
        using var input = Source(body, deletion, null);
        if (writer) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input,
            UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Contains("source note identity is duplicated", error.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAmbiguousWriterHistoricalPlaceholderKeepsTheReferenceCache()
    {
        const string attributes = "text:id='ftn0'";
        const string reference = "<text:note-ref text:ref-name='ftn0' text:note-class='endnote' text:reference-format='text'>Cached citation</text:note-ref>";
        var footnote = TextDocumentNoteTests.Note("footnote", "1", "<text:p>First body</text:p>", attributes);
        var endnote = TextDocumentNoteTests.Note("endnote", "1", "<text:p>Second body</text:p>", attributes);
        using var input = Source($"<text:p>Live <text:change text:change-id='d'/>{reference}</text:p>",
            Deletion($"<text:p>Start {footnote} mid {endnote} end</text:p>"), null);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            Assert.Single(document.Descendants(W + "footnoteReference"));
            Assert.Single(document.Descendants(W + "endnoteReference"));
            Assert.Contains("Cached citation", document.Descendants(W + "t").Select(run => run.Value));
            Assert.Empty(document.Descendants(W + "instrText"));
        });
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("no preserved target", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("*", "TenLetters", false)]
    [InlineData("§", null, true)]
    public async Task HistoricalCustomMarksStayLinkedToTheirNoteBodies(string firstMark, string? secondMark, bool automatic)
    {
        var first = MarkedHistoricalNote("footnote", firstMark, "First body");
        var second = secondMark is null ? TextDocumentNoteTests.Note("endnote", "1", "<text:p>Second body</text:p>", "")
            : MarkedHistoricalNote("endnote", secondMark, "Second body");
        using var input = Source("<text:p>Live <text:change text:change-id='d'/>text</text:p>",
            Deletion($"<text:p>Start {first} middle {second} end</text:p>"), null);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input,
            UnsupportedContentHandling.Strict, strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(automatic ? "numbering later notes" : "Writer can lose custom note labels",
            Assert.Single(strict.Diagnostics).Message, StringComparison.Ordinal);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var revision = Assert.Single(document.Descendants(W + "del"));
            Check("footnote", firstMark, "First body");
            Check("endnote", secondMark, "Second body");

            void Check(string family, string? mark, string body)
            {
                var anchor = Assert.Single(revision.Descendants(W + (family + "Reference")));
                Assert.Equal(mark is null ? null : "1", (string?)anchor.Attribute(W + "customMarkFollows"));
                Assert.Equal(mark, anchor.Parent?.Element(W + "delText")?.Value);
                var id = (string?)anchor.Attribute(W + "id");
                var note = Assert.Single(Read(zip, $"word/{family}s.xml").Descendants(W + family),
                    node => (string?)node.Attribute(W + "id") == id);
                Assert.Equal((mark ?? "") + body, string.Concat(note.Descendants(W + "t").Select(node => node.Value)));
            }
        });
        Assert.Equal(automatic, sink.Diagnostics.Any(diagnostic => diagnostic.Message.Contains("numbering later notes", StringComparison.Ordinal)));
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("Writer can lose custom note labels", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalNoteListsHaveIndependentNativeNumbering(bool nested)
    {
        const string styles = """
            <office:styles>
              <text:list-style style:name="Decimal">
                <text:list-level-style-number text:level="1" style:num-format="1" style:num-suffix="."/>
              </text:list-style>
              <text:list-style style:name="Bullet">
                <text:list-level-style-bullet text:level="1" text:bullet-char="•"/>
              </text:list-style>
            </office:styles>
            """;
        const string nestedList = "<text:list text:style-name='Decimal'><text:list-item><text:p>Nested</text:p></text:list-item></text:list>";
        string Body(string name, bool nest) => $"<text:list text:style-name='{name}'>"
            + $"<text:list-item><text:p>{name} first</text:p>{(nest ? nestedList : "")}</text:list-item>"
            + $"<text:list-item><text:p>{name} second</text:p></text:list-item></text:list>";
        var numbered = TextDocumentNoteTests.Note("footnote", "1", Body("Decimal", nested), "");
        var bullets = TextDocumentNoteTests.Note("endnote", "1", Body("Bullet", false), "");
        var precedingFoot = TextDocumentNoteTests.Note("footnote", "1", "<text:p>Earlier footnote</text:p>", "");
        var followingFoot = TextDocumentNoteTests.Note("footnote", "3", "<text:p>Later footnote</text:p>", "");
        var precedingEnd = TextDocumentNoteTests.Note("endnote", "1", "<text:p>Earlier endnote</text:p>", "");
        var followingEnd = TextDocumentNoteTests.Note("endnote", "3", "<text:p>Later endnote</text:p>", "");
        var content = Content($"<text:p>Before {precedingFoot}{precedingEnd}<text:change text:change-id='d'/>{followingFoot}{followingEnd}After</text:p>",
            Deletion($"<text:p>Removed {numbered}<text:s/>{bullets}</text:p>"), null);
        using var input = Package(content, "", styles);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            if (nested)
            {
                Assert.Equal(2, document.Descendants(W + "footnoteReference").Count());
                Assert.Equal(2, document.Descendants(W + "endnoteReference").Count());
                return;
            }

            var deletion = Assert.Single(document.Descendants(W + "del"));
            var numbering = Read(zip, "word/numbering.xml");
            var decimalNumber = VerifyList("footnote", "Decimal", "decimal");
            var bulletNumber = VerifyList("endnote", "Bullet", "bullet");
            Assert.NotEqual(decimalNumber, bulletNumber);

            string? VerifyList(string family, string name, string expectedFormat)
            {
                var anchor = Assert.Single(deletion.Descendants(W + (family + "Reference")));
                var id = (string?)anchor.Attribute(W + "id");
                var notes = Read(zip, $"word/{family}s.xml").Root!.Elements(W + family)
                    .Where(n => n.Attribute(W + "type") is null).ToArray();
                var referenceIds = document.Descendants(W + (family + "Reference")).Select(n => (string?)n.Attribute(W + "id"));
                Assert.Equal(referenceIds, notes.Select(n => (string?)n.Attribute(W + "id")));
                var note = Assert.Single(notes, n => (string?)n.Attribute(W + "id") == id);
                Assert.All(notes.Where(n => n != note), n => Assert.Empty(n.Descendants(W + "numPr")));
                Assert.Equal(new[] { name + " first", name + " second" }, note.Elements(W + "p").Select(Text));
                var number = Assert.Single(note.Descendants(W + "numId").Select(n => (string?)n.Attribute(W + "val")).Distinct());
                Assert.Equal(2, note.Descendants(W + "numId").Count());
                var instance = Assert.Single(numbering.Descendants(W + "num"), n => (string?)n.Attribute(W + "numId") == number);
                var abstractId = (string?)instance.Element(W + "abstractNumId")?.Attribute(W + "val");
                var definition = Assert.Single(numbering.Descendants(W + "abstractNum"),
                    n => (string?)n.Attribute(W + "abstractNumId") == abstractId);
                var level = Assert.Single(definition.Elements(W + "lvl"), n => (string?)n.Attribute(W + "ilvl") == "0");
                Assert.Equal(expectedFormat, (string?)level.Element(W + "numFmt")?.Attribute(W + "val"));
                return number;
            }
        });
        if (nested)
        {
            Assert.Equal(2, sink.Diagnostics.Count(diagnostic =>
                diagnostic.Message.Contains("This tracked deletion cannot retain the note and its body.", StringComparison.Ordinal)));
        }
        else { Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
    }

    [Fact]
    public async Task HistoricalNoteListsKeepUnnumberedContinuationsAndRestarts()
    {
        const string styles = """
            <office:styles>
              <text:list-style style:name="Decimal">
                <text:list-level-style-number text:level="1" style:num-format="1" style:num-suffix="."/>
                <text:list-level-style-number text:level="2" style:num-format="1" style:num-suffix="."/>
              </text:list-style>
            </office:styles>
            """;
        const string body = """
            <text:list text:style-name="Decimal">
              <text:list-item>
                <text:p>First item</text:p>
                <text:p>Continuation</text:p>
                <text:list>
                  <text:list-item><text:p>First nested item</text:p></text:list-item>
                  <text:list-item text:start-value="3"><text:p>Restarted nested item</text:p></text:list-item>
                </text:list>
              </text:list-item>
              <text:list-item text:start-value="7"><text:p>Restarted outer item</text:p></text:list-item>
            </text:list>
            """;
        var note = TextDocumentNoteTests.Note("footnote", "1", body, "");
        var content = Content("<text:p>Before <text:change text:change-id='d'/> after</text:p>",
            Deletion($"<text:p>Removed {note}</text:p>"), null);
        using var input = Package(content, "", styles);
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy,
            new SpreadsheetConversionTests.DiagnosticSink()), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var deletion = Assert.Single(document.Descendants(W + "del"));
            var id = (string?)Assert.Single(deletion.Descendants(W + "footnoteReference")).Attribute(W + "id");
            var footnote = Assert.Single(Read(zip, "word/footnotes.xml").Descendants(W + "footnote"),
                n => (string?)n.Attribute(W + "id") == id);
            var paragraphs = footnote.Elements(W + "p").ToArray();
            Assert.Equal(new[] { "First item", "Continuation", "First nested item", "Restarted nested item", "Restarted outer item" },
                paragraphs.Select(Text));
            Assert.Empty(paragraphs[1].Descendants(W + "numPr"));
            var numbering = Read(zip, "word/numbering.xml");
            Assert.Equal(1, StartAt(paragraphs[0], 0, restarted: false));
            Assert.Equal(1, StartAt(paragraphs[2], 1, restarted: false));
            Assert.Equal(3, StartAt(paragraphs[3], 1, restarted: true));
            Assert.Equal(7, StartAt(paragraphs[4], 0, restarted: true));

            int? StartAt(XElement paragraph, int level, bool restarted)
            {
                var properties = Assert.Single(paragraph.Descendants(W + "numPr"));
                Assert.Equal(level, (int?)properties.Element(W + "ilvl")?.Attribute(W + "val"));
                var numId = (string?)properties.Element(W + "numId")?.Attribute(W + "val");
                var instance = Assert.Single(numbering.Descendants(W + "num"), n => (string?)n.Attribute(W + "numId") == numId);
                var levelOverride = instance.Elements(W + "lvlOverride").SingleOrDefault(n => (int?)n.Attribute(W + "ilvl") == level);
                if (levelOverride?.Element(W + "startOverride") is { } startOverride)
                {
                    var value = (int?)startOverride.Attribute(W + "val");
                    if (restarted)
                    { Assert.Equal(value, (int?)levelOverride.Element(W + "lvl")?.Element(W + "start")?.Attribute(W + "val")); }
                    return value;
                }
                Assert.False(restarted);
                var abstractId = (string?)instance.Element(W + "abstractNumId")?.Attribute(W + "val");
                var definition = Assert.Single(numbering.Descendants(W + "abstractNum"),
                    n => (string?)n.Attribute(W + "abstractNumId") == abstractId);
                return (int?)Assert.Single(definition.Elements(W + "lvl"),
                    n => (int?)n.Attribute(W + "ilvl") == level).Element(W + "start")?.Attribute(W + "val");
            }
        });
    }

    [Fact]
    public async Task HistoricalNotesKeepTablesInTheirOwnRevisionStories()
    {
        static string Note(string family, string label) => TextDocumentNoteTests.Note(family, "1", $"""
            <text:p>{label} before table</text:p>
            <table:table table:name="{label}Grid">
              <table:table-column table:number-columns-repeated="2"/>
              <table:table-row>
                <table:table-cell><text:p>{label} one</text:p></table:table-cell>
                <table:table-cell><text:p>{label} two</text:p></table:table-cell>
              </table:table-row>
              <table:table-row>
                <table:table-cell><text:p>{label} three</text:p></table:table-cell>
                <table:table-cell><text:p>{label} four</text:p></table:table-cell>
              </table:table-row>
            </table:table>
            <text:p>{label} after table</text:p>
            """, "");

        var deleted = Deletion($"<text:p>Removed {Note("footnote", "Footnote")} beside {Note("endnote", "Endnote")}</text:p>");
        using var input = Package(Content("<text:p>Before <text:change text:change-id='d'/> after</text:p>", deleted, null), "", "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), file =>
        {
            using var zip = ZipFile.OpenRead(file);
            var document = Read(zip, "word/document.xml");
            var deletion = Assert.Single(document.Descendants(W + "del"));
            Assert.Empty(document.Descendants(W + "tbl"));
            Verify("footnote", "Footnote");
            Verify("endnote", "Endnote");

            void Verify(string family, string label)
            {
                var id = (string?)Assert.Single(deletion.Descendants(W + (family + "Reference"))).Attribute(W + "id");
                var note = Assert.Single(Read(zip, $"word/{family}s.xml").Descendants(W + family),
                    n => (string?)n.Attribute(W + "id") == id);
                Assert.Equal(new[] { W + "p", W + "tbl", W + "p" }, note.Elements().Select(n => n.Name));
                Assert.Equal(label + " before table", Text(note.Elements(W + "p").First()));
                Assert.Equal(label + " after table", Text(note.Elements(W + "p").Last()));
                var grid = Assert.Single(note.Elements(W + "tbl"));
                var rows = grid.Elements(W + "tr").Select(r => r.Elements(W + "tc").Select(Text).ToArray()).ToArray();
                Assert.Collection(rows,
                    row => Assert.Equal(new[] { label + " one", label + " two" }, row),
                    row => Assert.Equal(new[] { label + " three", label + " four" }, row));
            }
        });
        Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(9)]
    [InlineData(10)]
    public async Task HistoricalNoteListsKeepInheritedNestedLevels(int depth)
    {
        const string styles = """
            <office:styles>
              <text:list-style style:name="Decimal">
                <text:list-level-style-number text:level="1" style:num-format="1" style:num-suffix="."/>
                <text:list-level-style-number text:level="2" style:num-format="1" style:num-suffix="."/>
              </text:list-style>
            </office:styles>
            """;
        const string bookmark = "<text:bookmark-start text:name='live'/>Editable binding<text:bookmark-end text:name='live'/>";
        const string reference = "<text:bookmark-ref text:reference-format='text' text:ref-name='live'>Saved caption</text:bookmark-ref>";
        var note = TextDocumentNoteTests.Note("footnote", "1", List(0), "");
        var content = Content($"<text:p>Before {bookmark} <text:change text:change-id='d'/> after</text:p>",
            Deletion($"<text:p>Removed {note}</text:p>"), null);
        using var input = Package(content, "", styles);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            if (depth == 10)
            {
                Assert.Empty(document.Descendants(W + "footnoteReference"));
                return;
            }

            var deletion = Assert.Single(document.Descendants(W + "del"));
            var anchor = Assert.Single(deletion.Descendants(W + "footnoteReference"));
            var id = (string?)anchor.Attribute(W + "id");
            var body = Assert.Single(Read(zip, "word/footnotes.xml").Descendants(W + "footnote"),
                note => (string?)note.Attribute(W + "id") == id);
            var levels = Enumerable.Range(0, depth).ToArray();
            Assert.Equal(levels.Concat(levels.Reverse()).Select(level => (int?)level),
                body.Descendants(W + "ilvl").Select(level => (int?)level.Attribute(W + "val")));
            Assert.All(body.Descendants(W + "numPr"), properties => Assert.NotNull(properties.Element(W + "numId")));
            Assert.Contains(body.Descendants(W + "instrText"), instruction => instruction.Value.Contains("REF ", StringComparison.Ordinal));
            Assert.Contains(body.Elements(W + "p"), paragraph => Text(paragraph).Contains("Saved caption", StringComparison.Ordinal));
        });
        if (depth == 10)
        {
            Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains(
                "This tracked deletion cannot retain the note and its body.", StringComparison.Ordinal));
        }
        else { Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }

        string List(int level)
        {
            var style = level == 0 ? " text:style-name='Decimal'" : "";
            var nested = level + 1 < depth ? List(level + 1) : "";
            return $"<text:list{style}><text:list-item><text:p>First at {level}{(level == 1 ? reference : "")}</text:p>{nested}</text:list-item>"
                + $"<text:list-item><text:p>Second at {level}</text:p></text:list-item></text:list>";
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalNoteInOneNamedSpanRetainsAnchorFormatting(bool nested)
    {
        const string style = """
            <office:styles>
              <style:style style:name="Anchor" style:family="text">
                <style:text-properties fo:color="#663399" fo:font-weight="bold"/>
              </style:style>
            </office:styles>
            """;
        var identity = nested ? "" : "text:id='ftn0'";
        var styled = TextDocumentNoteTests.Note("footnote", "1", "<text:p>Styled body</text:p>", identity);
        var control = TextDocumentNoteTests.Note("endnote", "1", "<text:p>Plain body</text:p>", identity);
        if (nested) { styled = $"<text:span text:style-name='Anchor'>{styled}</text:span>"; }
        var body = Content("<text:p>Before <text:change text:change-id='d'/>After</text:p>",
            Deletion($"<text:p>Removed <text:span text:style-name='Anchor'>{styled}</text:span>"
                + $"<text:span text:style-name='Anchor'><text:s text:c='2'/>suffix</text:span>{control}</text:p>"), null);
        using var input = Package(body, "", style);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            if (nested)
            {
                Assert.Empty(document.Descendants(W + "footnoteReference"));
                Assert.Empty(document.Descendants(W + "endnoteReference"));
                return;
            }

            var deletion = Assert.Single(document.Descendants(W + "del"));
            var anchor = Assert.Single(deletion.Descendants(W + "footnoteReference"));
            Assert.Single(deletion.Descendants(W + "endnoteReference"));
            Assert.Contains("  suffix", string.Concat(deletion.Descendants(W + "delText").Select(run => run.Value)),
                StringComparison.Ordinal);
            var styles = Read(zip, "word/styles.xml");
            var run = anchor.Parent?.Element(W + "rPr");
            var styleId = (string?)run?.Element(W + "rStyle")?.Attribute(W + "val");
            var anchorStyle = Assert.Single(styles.Descendants(W + "style"), s => (string?)s.Attribute(W + "styleId") == styleId);
            Assert.Equal("663399", (string?)anchorStyle.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
            Assert.NotNull(anchorStyle.Element(W + "rPr")?.Element(W + "b"));
            Assert.Equal("Styled body", Text(ReadHistoricalNoteParagraph(zip, "footnote")));
            Assert.Equal("Plain body", Text(ReadHistoricalNoteParagraph(zip, "endnote")));
        });
        if (nested)
        {
            Assert.Equal(2, sink.Diagnostics.Count(diagnostic =>
                diagnostic.Message.Contains("This tracked deletion cannot retain the note and its body.", StringComparison.Ordinal)));
        }
        else { Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
    }

    [Theory]
    [InlineData("SpecialMark")]
    [InlineData("two words")]
    [InlineData("")]
    public async Task AnUnqualifiedCustomMarkPreventsPartialPreservationOfAHistoricalNoteGroup(string mark)
    {
        var first = TextDocumentNoteTests.Note("footnote", "1", "<text:p>Automatic body</text:p>", "");
        var second = MarkedHistoricalNote("endnote", mark, "Custom body");
        using var input = Source("<text:p>Live <text:change text:change-id='d'/>text</text:p>",
            Deletion($"<text:p>Start {first} middle {second} end</text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            Assert.Empty(document.Descendants(W + "footnoteReference"));
            Assert.Empty(document.Descendants(W + "endnoteReference"));
            Assert.Equal("Start middle end", string.Concat(document.Descendants(W + "delText").Select(run => run.Value)));
        });
        Assert.Equal(2, sink.Diagnostics.Count(diagnostic =>
            diagnostic.Message.Contains("This tracked deletion cannot retain the note and its body.", StringComparison.Ordinal)));
    }

    private static string MarkedHistoricalNote(string kind, string mark, string body)
        => $"""<text:note text:note-class="{kind}"><text:note-citation text:label="{mark}">{mark}</text:note-citation><text:note-body><text:p>{body}</text:p></text:note-body></text:note>""";

    [Fact]
    public async Task AHistoricalNoteCreatesTheNotePartWithoutAnyLiveReferences()
    {
        var note = TextDocumentNoteTests.Note("footnote", "1", "<text:p>Only note body</text:p>", "");
        using var input = Source("<text:p>Before<text:change text:change-id='d'/>After</text:p>",
            Deletion($"<text:p>{note}</text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var reference = Assert.Single(document.Descendants(W + "footnoteReference"));
            Assert.Contains(reference, Assert.Single(document.Descendants(W + "del")).Descendants(W + "footnoteReference"));
            var notes = Read(zip, "word/footnotes.xml");
            var historical = Assert.Single(notes.Descendants(W + "footnote"), n => (string?)n.Attribute(W + "id") == (string?)reference.Attribute(W + "id"));
            Assert.Equal("Only note body", Assert.Single(historical.Descendants(W + "t")).Value);
            Assert.Single(document.Descendants(W + "footnotePr"));
        });
        Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("footnote", false)]
    [InlineData("endnote", true)]
    public async Task HistoricalNotePreservesEachPlainParagraph(string family, bool includeEmptyParagraphs)
    {
        var story = includeEmptyParagraphs
            ? "<text:p>First block</text:p><text:p/><text:p>Last block</text:p><text:p/>"
            : "<text:p>First block</text:p><text:p>Last block</text:p>";
        var note = TextDocumentNoteTests.Note(family, "1", story, "");
        using var input = Source("<text:p>Before <text:change text:change-id='d'/>After</text:p>",
            Deletion($"<text:p>Removed {note}<text:s/>together </text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var deletion = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "del"));
            var reference = Assert.Single(deletion.Descendants(W + (family + "Reference")));
            var id = (string?)reference.Attribute(W + "id");
            var historical = Assert.Single(Read(zip, $"word/{family}s.xml").Descendants(W + family),
                body => (string?)body.Attribute(W + "id") == id);
            var paragraphs = historical.Elements(W + "p")
                .Select(p => string.Concat(p.Descendants(W + "t").Select(run => run.Value)));
            Assert.Equal(includeEmptyParagraphs ? ["First block", "", "Last block", ""] : new[] { "First block", "Last block" },
                paragraphs);
        });
        Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public async Task HistoricalNotePreservesDirectTextStyleAndInlineSpacing(string family)
    {
        const string styles = """
            <style:style style:name="Accent" style:family="text">
              <style:text-properties fo:color="#245fc9" fo:font-weight="bold"/>
            </style:style>
            """;
        const string paragraph = """
            <text:p><text:span text:style-name="Accent">Marked</text:span><text:s text:c="3"/>space<text:tab/>Tab<text:line-break/>Break</text:p>
            """;
        var note = TextDocumentNoteTests.Note(family, "1", paragraph, "");
        var body = Content("<text:p>Before <text:change text:change-id='d'/>After</text:p>",
            Deletion($"<text:p>Removed {note}<text:s/>together </text:p>"), null);
        using var input = Package(body, "", "<office:styles>" + styles + "</office:styles>");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var noteParagraph = ReadHistoricalNoteParagraph(zip, family);
            Assert.Equal("Marked   space\tTab\nBreak", Text(noteParagraph));
            var accent = Assert.Single(noteParagraph.Descendants(W + "t"), element => element.Value == "Marked");
            var styleId = (string?)accent.Parent?.Element(W + "rPr")?.Element(W + "rStyle")?.Attribute(W + "val");
            Assert.NotNull(styleId);
            var style = Assert.Single(Read(zip, "word/styles.xml").Descendants(W + "style"),
                candidate => (string?)candidate.Attribute(W + "styleId") == styleId);
            Assert.Equal("245FC9", (string?)style.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
            Assert.NotNull(style.Element(W + "rPr")?.Element(W + "b"));
        });
        Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HistoricalNoteWhitespaceInsideNamedTextSpanKeepsRunStyle()
    {
        const string styles = """
            <office:styles>
              <style:style style:name="NoteAccent" style:family="text">
                <style:text-properties fo:color="#245fc9"/>
              </style:style>
            </office:styles>
            """;
        const string paragraph = """
            <text:p><text:span text:style-name="NoteAccent">Marked<text:s text:c="3"/>space<text:tab/>Tab<text:line-break/>Break</text:span></text:p>
            """;
        var note = TextDocumentNoteTests.Note("footnote", "1", paragraph, "");
        var body = Content("<text:p>Before <text:change text:change-id='d'/>After</text:p>",
            Deletion($"<text:p>Removed {note}<text:s/>together </text:p>"), null);
        using var input = Package(body, "", styles);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var noteParagraph = ReadHistoricalNoteParagraph(zip, "footnote");
            Assert.Equal("Marked   space\tTab\nBreak", Text(noteParagraph));
            var runs = noteParagraph.Elements(W + "r").Where(run => run.Elements().Any(element =>
                element.Name == W + "t" || element.Name == W + "tab" || element.Name == W + "br")).ToArray();
            Assert.Equal("Marked   space\tTab\nBreak", string.Concat(runs.Select(Text)));
            var accent = Assert.Single(Read(zip, "word/styles.xml").Descendants(W + "style"),
                style => (string?)style.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val") == "245FC9");
            Assert.All(runs, run => Assert.Equal((string?)accent.Attribute(W + "styleId"),
                (string?)run.Element(W + "rPr")?.Element(W + "rStyle")?.Attribute(W + "val")));
        });
        Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HistoricalNoteNestedTextStylesKeepTheOuterEmphasis()
    {
        const string styles = """
            <office:styles>
              <style:style style:name="Accent" style:family="text">
                <style:text-properties fo:color="#245fc9" fo:font-weight="bold"/>
              </style:style>
              <style:style style:name="Inner" style:family="text">
                <style:text-properties fo:color="#9e184d" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """;
        const string paragraph = """
            <text:p><text:span text:style-name="Accent">First <text:span text:style-name="Inner">nested</text:span> last</text:span></text:p>
            """;
        var note = TextDocumentNoteTests.Note("footnote", "1", paragraph, "");
        var body = Content("<text:p>Before <text:change text:change-id='d'/>After</text:p>",
            Deletion($"<text:p>Removed {note}<text:s/>together </text:p>"), null);
        using var input = Package(body, "", styles);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var noteParagraph = ReadHistoricalNoteParagraph(zip, "footnote");
            Assert.Equal("First nested last", Text(noteParagraph));
            var runs = noteParagraph.Elements(W + "r").Where(run => run.Element(W + "t") is not null).ToArray();
            Assert.Equal(3, runs.Length);
            var parent = runs[0].Element(W + "rPr");
            var inner = runs[1].Element(W + "rPr");
            Assert.NotNull(parent);
            Assert.NotNull(inner);
            Assert.True(XNode.DeepEquals(parent, runs[2].Element(W + "rPr")));
            Assert.NotNull(inner.Element(W + "b"));
            Assert.Contains(Read(zip, "word/styles.xml").Descendants(W + "style"), native =>
                (string?)native.Attribute(W + "styleId") == (string?)inner.Element(W + "rStyle")?.Attribute(W + "val")
                && (string?)native.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val") == "9E184D"
                && native.Element(W + "rPr")?.Element(W + "i") is not null);
        });
        Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HistoricalNoteWebLinksKeepSeparateStoryRelationships()
    {
        const string footTarget = "https://example.invalid/ref#foot";
        const string endTarget = "http://example.invalid/ref#end";
        var foot = TextDocumentNoteTests.Note("footnote", "1",
            $"<text:p>See <text:a xlink:type='simple' xlink:href='{footTarget}'>foot</text:a></text:p>", "");
        var end = TextDocumentNoteTests.Note("endnote", "i",
            $"<text:p>See <text:a xlink:actuate='onRequest' xlink:href='{endTarget}'>end</text:a></text:p>", "");
        using var input = Source("<text:p>Before <text:change text:change-id='d'/>After</text:p>",
            Deletion($"<text:p>Removed {foot}<text:s/>with {end}</text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            XNamespace package = "http://schemas.openxmlformats.org/package/2006/relationships";
            XNamespace relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            foreach (var (family, caption, target) in new[] { ("footnote", "foot", footTarget), ("endnote", "end", endTarget) })
            {
                var note = ReadHistoricalNoteParagraph(zip, family);
                Assert.Equal($"See {caption}", Text(note));
                var link = Assert.Single(note.Descendants(W + "hyperlink"), anchor => Text(anchor) == caption);
                var binding = (string?)link.Attribute(relationships + "id");
                Assert.NotNull(binding);
                var relation = Assert.Single(Read(zip, $"word/_rels/{family}s.xml.rels").Descendants(package + "Relationship"),
                    item => (string?)item.Attribute("Id") == binding);
                Assert.Equal(target, (string?)relation.Attribute("Target"));
                Assert.Equal("External", (string?)relation.Attribute("TargetMode"));
                Assert.DoesNotContain(Read(zip, "word/_rels/document.xml.rels").Descendants(package + "Relationship"),
                    item => (string?)item.Attribute("Target") == target);
            }
        });
        Assert.Contains("numbering later notes", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("#review target", true, true)]
    [InlineData("#review%20target", true, true)]
    [InlineData("#missing", true, false)]
    [InlineData("../other.odt#review%20target", false, false)]
    public async Task HistoricalNoteLinksCanFollowALiveBookmark(string href, bool keepsNote, bool keepsDestination)
    {
        const string main = """
            <text:p><text:bookmark-start text:name="review target"/>Read me<text:bookmark-end text:name="review target"/></text:p>
            <text:p>Before <text:change text:change-id="d"/>After</text:p>
            """;
        var note = TextDocumentNoteTests.Note("footnote", "1",
            $"<text:p>See <text:a xlink:type='simple' xlink:href='{href}'>the target</text:a></text:p>", "");
        using var input = Source(main, Deletion($"<text:p>Removed {note}<text:s/>together </text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            if (!keepsNote)
            {
                Assert.Empty(document.Descendants(W + "footnoteReference"));
                return;
            }

            var paragraph = ReadHistoricalNoteParagraph(zip, "footnote");
            Assert.Equal("See the target", Text(paragraph));
            if (!keepsDestination)
            {
                Assert.Empty(paragraph.Descendants(W + "hyperlink"));
                return;
            }

            var bookmark = Assert.Single(document.Descendants(W + "bookmarkStart"));
            var bookmarkEnd = Assert.Single(document.Descendants(W + "bookmarkEnd"));
            Assert.Equal((string?)bookmark.Attribute(W + "id"), (string?)bookmarkEnd.Attribute(W + "id"));
            Assert.Equal("Read me", string.Concat(bookmark.ElementsAfterSelf().TakeWhile(element => element != bookmarkEnd).Select(element => element.Value)));
            var link = Assert.Single(paragraph.Descendants(W + "hyperlink"));
            Assert.Equal("the target", Text(link));
            Assert.Equal((string?)bookmark.Attribute(W + "name"), (string?)link.Attribute(W + "anchor"));
            Assert.Null(zip.GetEntry("word/_rels/footnotes.xml.rels"));
        });
        if (!keepsNote)
        {
            Assert.Contains("cannot retain the note and its body", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("numbering later notes", StringComparison.Ordinal));
            Assert.Equal(!keepsDestination, sink.Diagnostics.Any(diagnostic =>
                diagnostic.Message.Contains("no preserved bookmark target", StringComparison.Ordinal)));
        }
    }

    [Theory]
    [InlineData("footnote", "range", true)]
    [InlineData("endnote", "range", true)]
    [InlineData("footnote", "missing", false)]
    [InlineData("endnote", "point", false)]
    public async Task HistoricalNoteTextReferencesBindLiveBodyRanges(string family, string target, bool live)
    {
        const string main = """
            <text:p><text:bookmark-start text:name="range"/>Current caption<text:bookmark-end text:name="range"/>
            <text:bookmark text:name="point"/></text:p>
            <text:p>Before <text:change text:change-id="d"/>After</text:p>
            """;
        var note = TextDocumentNoteTests.Note(family, "1",
            $"<text:p>See <text:bookmark-ref text:reference-format='text' text:ref-name='{target}'>Saved caption</text:bookmark-ref>.</text:p>", "");
        using var source = Source(main, Deletion($"<text:p>Released {note} here.</text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var paragraph = ReadHistoricalNoteParagraph(zip, family);
            Assert.Equal("See Saved caption.", Text(paragraph));
            var fields = paragraph.Descendants(W + "instrText");
            if (!live) { Assert.Empty(fields); return; }

            var document = Read(zip, "word/document.xml");
            var end = Assert.Single(document.Descendants(W + "bookmarkEnd"), marker =>
                marker.ElementsBeforeSelf().LastOrDefault()?.Value == "Current caption");
            var start = Assert.Single(document.Descendants(W + "bookmarkStart"),
                marker => (string?)marker.Attribute(W + "id") == (string?)end.Attribute(W + "id"));
            Assert.Equal($@"REF {(string?)start.Attribute(W + "name")} \* MERGEFORMAT", Assert.Single(fields).Value.Trim());
        });
        Assert.Contains(sink.Diagnostics, item => item.Message.Contains("numbering later notes", StringComparison.Ordinal));
        Assert.Equal(!live, sink.Diagnostics.Any(item =>
            item.Message.Contains("no preserved live body bookmark range", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("footnote", "footnote", true)]
    [InlineData("footnote", "endnote", true)]
    [InlineData("endnote", "footnote", false)]
    public async Task HistoricalNoteCitationReferencesIndexTheirOwnTargets(string family, string targetClass, bool live)
    {
        const string prefix = "<text:p>Before <text:change text:change-id='d'/> after.</text:p>";
        const string targetName = "live-anchor";
        var survivor = TextDocumentNoteTests.Note(targetClass, "1",
            "<text:p>Surviving target note.</text:p>", $" text:id='{targetName}'");
        var historicalNote = TextDocumentNoteTests.Note(family, "1", $"""
            <text:p>See <text:note-ref text:ref-name='{(live ? targetName : "unresolved")}' text:note-class='{targetClass}'
                     text:reference-format='text'>Saved mark</text:note-ref>.</text:p>
            """, "");
        using var source = Source(prefix + $"<text:p>Following {survivor}</text:p>",
            Deletion($"<text:p>Removed {historicalNote} together.</text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var paragraph = ReadHistoricalNoteParagraph(zip, family);
            Assert.Equal("See Saved mark.", Text(paragraph));
            Assert.Empty(document.Descendants(W + "instrText"));
            var fields = paragraph.Descendants(W + "instrText");
            if (!live)
            {
                Assert.Empty(fields);
                Assert.Empty(document.Descendants(W + "bookmarkStart"));
                return;
            }

            var bookmark = Assert.Single(document.Descendants(W + "bookmarkStart"));
            var end = Assert.Single(document.Descendants(W + "bookmarkEnd"));
            Assert.Equal((string?)bookmark.Attribute(W + "id"), (string?)end.Attribute(W + "id"));
            var anchor = Assert.Single(bookmark.ElementsAfterSelf().TakeWhile(node => node != end)
                .SelectMany(node => node.Descendants(W + (targetClass + "Reference"))));
            var id = (string?)anchor.Attribute(W + "id");
            var note = Assert.Single(Read(zip, $"word/{targetClass}s.xml").Descendants(W + targetClass),
                e => (string?)e.Attribute(W + "id") == id);
            Assert.Equal("Surviving target note.", Text(note));
            Assert.Equal($@"NOTEREF {(string?)bookmark.Attribute(W + "name")} \* MERGEFORMAT",
                Assert.Single(fields).Value.Trim());
        });
        Assert.Contains(sink.Diagnostics, item => item.Message.Contains("numbering later notes", StringComparison.Ordinal));
        var diagnostic = live ? "Writer can drop the native note field" : "no preserved target";
        Assert.Single(sink.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public async Task HistoricalNoteRetainsLiveDecimalPageCount(string family)
    {
        const string fields = """
            <text:p>Total <text:page-count style:num-format="1">4</text:page-count>.</text:p>
            """;
        var note = TextDocumentNoteTests.Note(family, "1", fields, "");
        using var source = Source("<text:p>Before <text:change text:change-id='d'/> after.</text:p>",
            Deletion($"<text:p>Removed {note} together.</text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var paragraph = ReadHistoricalNoteParagraph(zip, family);
            Assert.Equal("Total 4.", Text(paragraph));
            Assert.Equal(@"NUMPAGES \* Arabic \* MERGEFORMAT", Assert.Single(paragraph.Descendants(W + "instrText")).Value.Trim());
            Assert.Empty(Read(zip, "word/document.xml").Descendants(W + "instrText"));
            Assert.DoesNotContain(paragraph.Descendants(W + "fldChar"), field => field.Attribute(W + "fldLock") is not null);
        });
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.Contains(sink.Diagnostics, item => item.Message.Contains("numbering later notes", StringComparison.Ordinal));
        Assert.Contains(sink.Diagnostics, item => item.Message.Contains("provisional page count", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("page-number", "style:num-format='1' text:select-page='current'")]
    [InlineData("page-count", "style:num-format='i'")]
    public async Task UnqualifiedHistoricalNotePaginationLeavesTheSurroundingDeletion(string field, string attributes)
    {
        var note = TextDocumentNoteTests.Note("footnote", "1",
            $"<text:p>Note <text:{field} {attributes}>iv</text:{field}>.</text:p>", "");
        using var source = Source("<text:p>Before <text:change text:change-id='d'/> after.</text:p>",
            Deletion($"<text:p>Removed {note} together.</text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var deletion = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "del"));
            Assert.Contains("Removed", string.Concat(deletion.Descendants(W + "delText").Select(text => text.Value)), StringComparison.Ordinal);
            Assert.Empty(deletion.Descendants(W + "footnoteReference"));
            Assert.Null(zip.GetEntry("word/footnotes.xml"));
        });
        Assert.Contains("cannot retain the note and its body", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("footnote", true)]
    [InlineData("endnote", true)]
    [InlineData("footnote", false)]
    public Task HistoricalNotePicturesFollowTheRestoredNoteStory(string family, bool inline)
        => AssertHistoricalPicture(family, inline, inline, "Pictures/image.png", TextDocumentImageTests.Png, "image/png", null);

    [Theory]
    [InlineData("footnote", "Pictures/image.jpg", "image/jpeg", true)]
    [InlineData("endnote", "Pictures/image.jpeg", null, true)]
    [InlineData("footnote", "Pictures/image.jpg", "image/png", false)]
    public Task HistoricalJpegPicturesFollowTheRestoredNoteStory(string family, string path, string? declaredMedia, bool restored)
        => AssertHistoricalPicture(family, true, restored, path, TextDocumentImageTests.Jpeg, "image/jpeg", declaredMedia);

    [Theory]
    [InlineData("footnote", "svg", true)]
    [InlineData("endnote", "svg-raster", true)]
    [InlineData("footnote", "raster-svg", false)]
    [InlineData("endnote", "svg-two-rasters", false)]
    public async Task HistoricalSvgPicturesRetainTheirNativeStoryAndAuthoredFallback(string family, string order, bool restored)
    {
        const string svgPath = "Pictures/vector.svg";
        const string rasterPath = "Pictures/image.png";
        const string svg = "<draw:image xlink:href=\"Pictures/vector.svg\" draw:mime-type=\"image/svg+xml\"/>";
        const string raster = "<draw:image xlink:href=\"Pictures/image.png\" draw:mime-type=\"image/png\"/>";
        var images = order switch
        {
            "svg" => svg,
            "svg-raster" => svg + raster,
            "raster-svg" => raster + svg,
            _ => svg + raster + raster
        };
        var picture = "<draw:frame draw:style-name=\"I\" text:anchor-type=\"as-char\" svg:width=\"30pt\" svg:height=\"18pt\">"
            + images + "<svg:title>Retained vector</svg:title></draw:frame>";
        var note = TextDocumentNoteTests.Note(family, "1", "<text:p>Before " + picture + " after.</text:p>", "");
        var body = Content("<text:p>Before <text:change text:change-id='d'/> after.</text:p>",
            Deletion($"<text:p>Removed {note} together.</text:p>"), null);
        var vectorBytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures/features/svg-images.odt.parts/Pictures/vector.svg"));
        var rasterBytes = TextDocumentImageTests.Png;
        using var source = TextDocumentImageTests.ImagePackage(body, TextDocumentImageTests.InlineStyle, "", vectorBytes, "image/svg+xml", svgPath);
        if (order != "svg") { TextDocumentImageTests.AddImage(source, rasterPath, rasterBytes, "image/png"); }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var story = $"word/{family}s.xml";
            if (!restored)
            {
                Assert.Null(zip.GetEntry(story));
                return;
            }

            Assert.Equal("Before  after.", Text(ReadHistoricalNoteParagraph(zip, family)));
            var drawings = DocumentPictures.Read(path, story);
            Assert.Empty(drawings.Errors);
            var image = Assert.Single(drawings.Placements);
            Assert.Equal("Retained vector", image.Title);
            Assert.Equal("image/svg+xml", image.Media);
            Assert.Equal(SvgImageTests.Hash(vectorBytes), image.Sha256);
            Assert.Equal(381000, image.Width);
            Assert.Equal(228600, image.Height);
            if (order == "svg-raster") { Assert.Equal(new PicturePart("image/png", SvgImageTests.Hash(rasterBytes)), image.Fallback); }
            else { Assert.Null(image.Fallback); }
        });
        var diagnostic = restored ? "numbering later notes" : "cannot retain the note and its body";
        Assert.Single(sink.Diagnostics, item => item.Message.Contains(diagnostic, StringComparison.Ordinal));
    }

    private static async Task AssertHistoricalPicture(string family, bool inline, bool restored, string path, byte[] payload,
        string media, string? declaredMedia)
    {
        var picture = TextDocumentImageTests.Frame("svg:width=\"30pt\" svg:height=\"18pt\"")
            .Replace("Pictures/image.png", path, StringComparison.Ordinal);
        if (!inline) { picture = picture.Replace("as-char", "paragraph", StringComparison.Ordinal); }
        if (declaredMedia is not null)
        {
            picture = picture.Replace("<draw:image ", $"<draw:image draw:mime-type=\"{declaredMedia}\" ", StringComparison.Ordinal);
        }
        var note = TextDocumentNoteTests.Note(family, "1", "<text:p>Before " + picture + " after.</text:p>", "");
        var body = Content("<text:p>Before <text:change text:change-id='d'/> after.</text:p>",
            Deletion($"<text:p>Removed {note} together.</text:p>"), null);
        using var source = TextDocumentImageTests.ImagePackage(body, TextDocumentImageTests.InlineStyle, "", payload, media, path);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            if (!restored)
            {
                var deletion = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "del"));
                Assert.Contains("Removed", string.Concat(deletion.Descendants(W + "delText").Select(text => text.Value)), StringComparison.Ordinal);
                Assert.Null(zip.GetEntry($"word/{family}s.xml"));
                return;
            }

            var paragraph = ReadHistoricalNoteParagraph(zip, family);
            Assert.Equal("Before  after.", Text(paragraph));
            XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
            XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
            XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            XNamespace opc = "http://schemas.openxmlformats.org/package/2006/relationships";
            var placement = Assert.Single(paragraph.Descendants(wp + "inline"));
            var id = (string?)Assert.Single(placement.Descendants(a + "blip")).Attribute(r + "embed");
            Assert.NotNull(id);
            var extent = Assert.Single(placement.Elements(wp + "extent"));
            Assert.Equal("381000", (string?)extent.Attribute("cx"));
            Assert.Equal("228600", (string?)extent.Attribute("cy"));
            var instructions = Read(zip, $"word/_rels/{family}s.xml.rels").Descendants(opc + "Relationship");
            var link = Assert.Single(instructions, relation => (string?)relation.Attribute("Id") == id);
            var media = "word/" + (string?)link.Attribute("Target");
            using var bytes = Assert.IsType<ZipArchiveEntry>(zip.GetEntry(media)).Open();
            Assert.Equal(SHA256.HashData(payload), SHA256.HashData(bytes));
            Assert.Empty(Read(zip, "word/document.xml").Descendants(a + "blip"));
        });
        var message = restored ? "numbering later notes" : "cannot retain the note and its body";
        Assert.Single(sink.Diagnostics, item => item.Message.Contains(message, StringComparison.Ordinal));
    }

    private static XElement ReadHistoricalNoteParagraph(ZipArchive zip, string family)
    {
        var deletion = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "del"));
        var reference = Assert.Single(deletion.Descendants(W + (family + "Reference")));
        var id = (string?)reference.Attribute(W + "id");
        var historical = Assert.Single(Read(zip, $"word/{family}s.xml").Descendants(W + family),
            candidate => (string?)candidate.Attribute(W + "id") == id);
        return Assert.Single(historical.Elements(W + "p"));
    }

    [Fact]
    public async Task UnqualifiedHistoricalNoteKeepsTheSurroundingDeletion()
    {
        var note = TextDocumentNoteTests.Note("footnote", "1",
            "<text:p>First block</text:p><text:p>Named<text:bookmark text:name='historical'/> point</text:p>", "");
        using var input = Source("<text:p>Before <text:change text:change-id='d'/>After</text:p>",
            Deletion($"<text:p>Removed {note}<text:s/>together </text:p>"), null);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            Assert.Empty(document.Descendants(W + "footnoteReference"));
            Assert.Contains("Removed", string.Concat(document.Descendants(W + "delText").Select(run => run.Value)), StringComparison.Ordinal);
        });
        Assert.Contains("This tracked deletion cannot retain the note and its body.", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWhollyDeletedBookmarkPreservesItsGeometryInOneRevision(bool range)
    {
        const string name = "Saved Name";
        var marker = range ? $"<text:bookmark-start text:name='{name}'/>AB<text:bookmark-end text:name='{name}'/>"
            : $"A<text:bookmark text:name='{name}'/>B";
        using var input = Source("<text:p>Lead <text:change text:change-id='d'/><text:s/>Tail</text:p>",
            Deletion("<text:p>L[" + marker + "]R</text:p>"), null);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(new[] { "Lead  Tail" }, history.AcceptedParagraphs);
            Assert.Equal(new[] { "Lead L[AB]R Tail" }, history.RejectedParagraphs);
            using var zip = ZipFile.OpenRead(path);
            var body = Read(zip, "word/document.xml");
            var revision = Assert.Single(body.Descendants(W + "del"));
            var start = Assert.Single(body.Descendants(W + "bookmarkStart"));
            var end = Assert.Single(body.Descendants(W + "bookmarkEnd"));
            Assert.Same(revision, start.Parent);
            Assert.Same(revision, end.Parent);
            Assert.Equal("OdsOox1", (string?)start.Attribute(W + "name"));
            Assert.Equal((string?)start.Attribute(W + "id"), (string?)end.Attribute(W + "id"));
            Assert.Equal(range ? "L[" : "L[A", string.Concat(start.ElementsBeforeSelf().Select(item => item.Value)));
            Assert.Equal(range ? "AB" : "", string.Concat(start.ElementsAfterSelf().TakeWhile(item => item != end).Select(item => item.Value)));
            Assert.Equal(range ? "]R" : "B]R", string.Concat(end.ElementsAfterSelf().Select(item => item.Value)));
        });
    }

    [Theory]
    [InlineData("[<text:bookmark text:name='First'/>AB <text:bookmark text:name='Second'/>CD EF]", 1, 1, 4, 4)]
    [InlineData("[<text:bookmark-start text:name='First'/>AB<text:bookmark-end text:name='First'/> CD <text:bookmark-start text:name='Second'/>EF<text:bookmark-end text:name='Second'/>]", 1, 3, 7, 9)]
    [InlineData("[AB <text:bookmark text:name='First'/>CD <text:bookmark-start text:name='Second'/>EF<text:bookmark-end text:name='Second'/>]", 4, 4, 7, 9)]
    [InlineData("[<text:bookmark-start text:name='First'/>AB <text:bookmark-start text:name='Second'/>CD<text:bookmark-end text:name='Second'/> EF<text:bookmark-end text:name='First'/>]", 1, 9, 4, 6)]
    [InlineData("[<text:bookmark-start text:name='First'/>AB <text:bookmark-start text:name='Second'/>CD<text:bookmark-end text:name='First'/> EF<text:bookmark-end text:name='Second'/>]", 1, 6, 4, 9)]
    public async Task WhollyDeletedBookmarksKeepIndependentOffsetsInOneRevision(string markup, int firstStart, int firstEnd, int secondStart, int secondEnd)
    {
        using var input = Source("<text:p>Lead <text:change text:change-id='d'/><text:s/>Tail</text:p>",
            Deletion("<text:p>" + markup + "</text:p>"), null);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(new[] { "Lead  Tail" }, history.AcceptedParagraphs);
            Assert.Equal(new[] { "Lead [AB CD EF] Tail" }, history.RejectedParagraphs);
            using var zip = ZipFile.OpenRead(path);
            var body = Read(zip, "word/document.xml");
            var revision = Assert.Single(body.Descendants(W + "del"));
            Assert.Equal(2, body.Descendants(W + "bookmarkStart").Count());
            Assert.Equal(2, body.Descendants(W + "bookmarkEnd").Count());
            AssertAnchor("First", firstStart, firstEnd);
            AssertAnchor("Second", secondStart, secondEnd);

            void AssertAnchor(string name, int expectedStart, int expectedEnd)
            {
                var start = Assert.Single(revision.Elements(W + "bookmarkStart"), marker => (string?)marker.Attribute(W + "name") == name);
                var end = Assert.Single(revision.Elements(W + "bookmarkEnd"), marker => (string?)marker.Attribute(W + "id") == (string?)start.Attribute(W + "id"));
                Assert.Equal(expectedStart, start.ElementsBeforeSelf().Sum(item => item.Value.Length));
                Assert.Equal(expectedEnd, end.ElementsBeforeSelf().Sum(item => item.Value.Length));
            }
        });
    }

    [Fact]
    public async Task StyledHistoricalBookmarksKeepBothAnchorsAndTheRangeText()
    {
        const string deleted = """
            <text:p>Start <text:span text:style-name="Red">red </text:span><text:bookmark text:name="Point"/>
            <text:bookmark-start text:name="Range"/><text:span text:style-name="Red">ember</text:span> and <text:span text:style-name="Green">leaf</text:span><text:bookmark-end text:name="Range"/> end</text:p>
            """;
        using var input = Package(Content("<text:p>Before <text:change text:change-id='d'/>after</text:p>", Deletion(deleted), null), "", HistoricalBookmarkStyles);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var body = Read(zip, "word/document.xml");
            var revision = Assert.Single(body.Descendants(W + "del"));
            var point = Assert.Single(revision.Elements(W + "bookmarkStart"), b => (string?)b.Attribute(W + "name") == "Point");
            var range = Assert.Single(revision.Elements(W + "bookmarkStart"), b => (string?)b.Attribute(W + "name") == "Range");
            var pointEnd = Assert.Single(revision.Elements(W + "bookmarkEnd"), b => (string?)b.Attribute(W + "id") == (string?)point.Attribute(W + "id"));
            var rangeEnd = Assert.Single(revision.Elements(W + "bookmarkEnd"), b => (string?)b.Attribute(W + "id") == (string?)range.Attribute(W + "id"));
            Assert.Empty(point.ElementsAfterSelf().TakeWhile(b => b != pointEnd));
            Assert.Equal("ember and leaf", string.Concat(range.ElementsAfterSelf().TakeWhile(b => b != rangeEnd).Select(b => b.Value)));
            VerifyInk("ember", "B62A33"); VerifyInk("leaf", "1C6837");

            void VerifyInk(string expected, string ink)
            {
                var run = Assert.Single(revision.Elements(W + "r"), item => item.Value == expected);
                Assert.Equal(ink, (string?)run.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
            }
        });
    }

    [Theory]
    [InlineData("footnote", "1", "plain")]
    [InlineData("endnote", "i", "styled")]
    public Task StandaloneDeletionInASurvivingNoteRetainsOnlyAnInteriorBookmark(string kind, string citation, string profile)
        => AssertStandaloneNoteBookmark(kind, citation, "Cut ", " ends. ", profile, true);

    [Theory]
    [InlineData("footnote", "1", "", " ends. ", false, true)]
    [InlineData("endnote", "i", "Cut ", "", false, true)]
    [InlineData("footnote", "1", "", "", false, false)]
    [InlineData("endnote", "i", "", "", true, false)]
    public Task StandaloneDeletionInASurvivingNoteCanKeepAPlainBookmarkAtOneEdge(
        string kind, string citation, string before, string after, bool styled, bool qualifies)
        => AssertStandaloneNoteBookmark(kind, citation, before, after, styled ? "styled" : "plain", qualifies);

    [Theory]
    [InlineData("endnote", "i", "", " ends. ", "styled", true)]
    [InlineData("footnote", "1", "Cut ", "", "styled", true)]
    public Task StandaloneDeletionInASurvivingNoteCanKeepANamedSpanBookmarkAtOneEdge(
        string kind, string citation, string before, string after, string profile, bool qualifies)
        => AssertStandaloneNoteBookmark(kind, citation, before, after, profile, qualifies);

    [Theory]
    [InlineData("endnote", "i", "", " ends. ", "mixed", true)]
    [InlineData("footnote", "1", "Cut ", "", "mixed-after", true)]
    [InlineData("footnote", "1", "Cut ", " ends. ", "mixed", false)]
    public Task StandaloneDeletionInASurvivingNoteKeepsOnePlainSegmentWithANamedSpanAtOneEdge(
        string kind, string citation, string before, string after, string profile, bool qualifies)
        => AssertStandaloneNoteBookmark(kind, citation, before, after, profile, qualifies);

    [Theory]
    [InlineData("endnote", "i", "", " ends. ", "mixed-surround", true)]
    [InlineData("footnote", "1", "Cut ", "", "mixed-surround", true)]
    [InlineData("footnote", "1", "Cut ", " ends. ", "mixed-surround", false)]
    public Task StandaloneDeletionInASurvivingNoteKeepsPlainTextAroundOneNamedSpanAtOneEdge(
        string kind, string citation, string before, string after, string profile, bool qualifies)
        => AssertStandaloneNoteBookmark(kind, citation, before, after, profile, qualifies);

    [Theory]
    [InlineData("endnote", "i", "", " ends. ", "distinct-spans", true)]
    [InlineData("footnote", "1", "Cut ", "", "distinct-spans-tail-space", true)]
    public Task StandaloneDeletionInASurvivingNoteKeepsTwoDistinctNamedSpansSeparatedByPlainTextAtOneEdge(
        string kind, string citation, string before, string after, string profile, bool qualifies)
        => AssertStandaloneNoteBookmark(kind, citation, before, after, profile, qualifies);

    [Theory]
    [InlineData("endnote", "i", "Cut ", " ends. ", "distinct-spans", true)]
    [InlineData("footnote", "1", "Cut ", " ends. ", "distinct-spans", true)]
    [InlineData("endnote", "i", "", "", "distinct-spans", false)]
    public Task StandaloneDeletionInASurvivingNoteKeepsTwoDistinctNamedSpansSeparatedByPlainTextInAnInteriorRange(
        string kind, string citation, string before, string after, string profile, bool qualifies)
        => AssertStandaloneNoteBookmark(kind, citation, before, after, profile, qualifies);

    [Theory]
    [InlineData("endnote", "i", "", " ends. ", "three-distinct", true)]
    [InlineData("footnote", "1", "Cut ", " ends. ", "three-distinct", true)]
    [InlineData("footnote", "1", "", "", "three-distinct", false)]
    public Task StandaloneDeletionInASurvivingNoteKeepsThreeDistinctNamedSpansSeparatedByPlainText(
        string kind, string citation, string before, string after, string profile, bool qualifies)
        => AssertStandaloneNoteBookmark(kind, citation, before, after, profile, qualifies);

    [Theory]
    [InlineData("endnote", "i", "", " ends. ", "mixed-two-spans", true)]
    [InlineData("footnote", "1", "Cut ", " ends. ", "mixed-two-spans", true)]
    [InlineData("endnote", "i", "", " ends. ", "three-repeated-style", true)]
    [InlineData("footnote", "1", "Cut ", " ends. ", "four-distinct", true)]
    [InlineData("endnote", "i", "Cut ", "", "many-repeated", true)]
    public Task StandaloneDeletionInASurvivingNoteKeepsSeparatedNamedSpansAndTheirStyleOwners(
        string kind, string citation, string before, string after, string profile, bool qualifies)
        => AssertStandaloneNoteBookmark(kind, citation, before, after, profile, qualifies);

    [Theory]
    [InlineData("footnote", "1", "Cut ", " ends. ", "adjacent-distinct", true)]
    [InlineData("endnote", "i", "Cut ", "", "adjacent-distinct", true)]
    [InlineData("footnote", "1", "Cut ", " ends. ", "adjacent-same", true)]
    [InlineData("endnote", "i", "", " ends. ", "blank-first-gap", true)]
    [InlineData("footnote", "1", "Cut ", " ends. ", "three-blank-second-gap", true)]
    [InlineData("footnote", "1", "Cut ", "", "single-blank-suffix", false)]
    public Task StandaloneDeletionInASurvivingNoteKeepsAdjacentTextSpansAndTheirStyleOwners(
        string kind, string citation, string before, string after, string profile, bool qualifies)
        => AssertStandaloneNoteBookmark(kind, citation, before, after, profile, qualifies);

    [Theory]
    [InlineData("footnote", "1", "interior", true)]
    [InlineData("endnote", "i", "leading", true)]
    [InlineData("footnote", "1", "three", true)]
    [InlineData("footnote", "1", "nested", false)]
    [InlineData("footnote", "1", "touching", false)]
    [InlineData("footnote", "1", "whole", false)]
    public async Task StandaloneDeletionInASurvivingNoteRetainsDisjointBookmarkRanges(
        string kind, string citation, string profile, bool qualifies)
    {
        const string firstText = "prefix scarletolive";
        const string secondText = "azureamber suffix";
        const string first = "prefix <text:span text:style-name='Red'>scarlet</text:span><text:span text:style-name='Green'>olive</text:span>";
        const string second = "<text:span text:style-name='Blue'>azure</text:span><text:span text:style-name='Amber'>amber</text:span> suffix";
        var firstRange = BookmarkRange("First", first);
        var secondRange = BookmarkRange("Second", second);
        var elements = profile switch
        {
            "leading" => BookmarkRange("First", "Cut " + first) + " between " + secondRange + " end.",
            "three" => "Cut " + firstRange + " between " + secondRange + " also " + BookmarkRange("Third", "third") + " end.",
            "nested" => "Cut " + BookmarkRange("First", first + " between " + secondRange) + " end.",
            "touching" => "Cut " + firstRange + secondRange + " end.",
            "whole" => BookmarkRange("First", "Cut " + first) + " between " + BookmarkRange("Second", second + " end."),
            _ => "Cut " + firstRange + " between " + secondRange + " end."
        };
        var paragraph = XElement.Parse("<p xmlns:text='urn:oasis:names:tc:opendocument:xmlns:text:1.0'>" + elements + "</p>");
        var historical = "<text:p>" + elements + "</text:p>";
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            qualifies ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/" + kind + "s.xml");
            AssertStandaloneNoteDeletionText(note, paragraph.Value);
            if (!qualifies)
            {
                AssertStandaloneNoteBookmarkOmission(note, sink, 4);
                return;
            }
            Assert.Empty(sink.Diagnostics);
            var deletion = Assert.Single(note.Descendants(W + "del"));
            var begins = deletion.Elements(W + "bookmarkStart").ToArray();
            var ends = deletion.Elements(W + "bookmarkEnd").ToArray();
            var expected = new List<string> { profile == "leading" ? "Cut " + firstText : firstText, secondText };
            if (profile == "three") { expected.Add("third"); }
            Assert.Equal(expected.Count, begins.Length);
            Assert.Equal(expected.Count, ends.Length);
            Assert.Equal(new[] { "First", "Second", "Third" }.Take(expected.Count),
                begins.Select(element => (string?)element.Attribute(W + "name")));
            Assert.Equal(expected.Count, begins.Select(element => (string?)element.Attribute(W + "id")).Distinct().Count());
            for (var index = 0; index < begins.Length; index++)
            {
                Assert.Equal((string?)begins[index].Attribute(W + "id"), (string?)ends[index].Attribute(W + "id"));
                Assert.Equal(expected[index], string.Concat(begins[index].ElementsAfterSelf()
                    .TakeWhile(element => element != ends[index]).Select(element => element.Value)));
            }
        });
    }

    [Theory]
    [InlineData("footnote", "1", "contained", true)]
    [InlineData("endnote", "i", "contained", true)]
    [InlineData("footnote", "1", "crossing", false)]
    [InlineData("footnote", "1", "same-start", false)]
    [InlineData("endnote", "i", "same-end", false)]
    [InlineData("endnote", "i", "outer-edge", false)]
    public async Task StandaloneDeletionInASurvivingNoteRetainsOneStrictlyContainedBookmark(
        string kind, string citation, string profile, bool qualifies)
    {
        const string outerStart = "<text:bookmark-start text:name='Outer'/>";
        const string outerEnd = "<text:bookmark-end text:name='Outer'/>";
        const string innerStart = "<text:bookmark-start text:name='Inner'/>";
        const string innerEnd = "<text:bookmark-end text:name='Inner'/>";
        const string outsideInner = "prefix <text:span text:style-name='Red'>scarlet</text:span>";
        const string insideInner = "<text:span text:style-name='Green'>olive</text:span> middle <text:span text:style-name='Blue'>azure</text:span>";
        const string followingInner = "<text:span text:style-name='Amber'>amber</text:span> suffix";
        var markup = profile switch
        {
            "crossing" => outerStart + outsideInner + innerStart + insideInner + outerEnd + followingInner + innerEnd,
            "same-start" => outerStart + innerStart + outsideInner + insideInner + innerEnd + followingInner + outerEnd,
            "same-end" => outerStart + outsideInner + innerStart + insideInner + followingInner + innerEnd + outerEnd,
            _ => outerStart + outsideInner + innerStart + insideInner + innerEnd + followingInner + outerEnd
        };
        var leading = profile == "outer-edge" ? "" : "Cut ";
        var historical = "<text:p>" + leading + markup + " end.</text:p>";
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            qualifies ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/" + kind + "s.xml");
            AssertStandaloneNoteDeletionText(note, leading + "prefix scarletolive middle azureamber suffix end.");
            if (!qualifies)
            {
                AssertStandaloneNoteBookmarkOmission(note, sink, 4);
                return;
            }
            Assert.Empty(sink.Diagnostics);
            var deletion = Assert.Single(note.Descendants(W + "del"));
            var marks = deletion.Elements().Where(x => x.Name == W + "bookmarkStart" || x.Name == W + "bookmarkEnd").ToArray();
            Assert.Collection(marks,
                x => Assert.Equal("Outer", (string?)x.Attribute(W + "name")),
                x => Assert.Equal("Inner", (string?)x.Attribute(W + "name")),
                x => Assert.Equal((string?)marks[1].Attribute(W + "id"), (string?)x.Attribute(W + "id")),
                x => Assert.Equal((string?)marks[0].Attribute(W + "id"), (string?)x.Attribute(W + "id")));
            Assert.NotEqual((string?)marks[0].Attribute(W + "id"), (string?)marks[1].Attribute(W + "id"));
            Assert.Equal("prefix scarletolive middle azureamber suffix", TextBetween(marks[0], marks[3]));
            Assert.Equal("olive middle azure", TextBetween(marks[1], marks[2]));
        });

        static string TextBetween(XElement start, XElement end)
            => string.Concat(start.ElementsAfterSelf().TakeWhile(element => element != end).Select(element => element.Value));
    }

    [Theory]
    [InlineData("footnote", "1", "nested-first", true)]
    [InlineData("endnote", "i", "nested-last", true)]
    [InlineData("footnote", "1", "touching", false)]
    [InlineData("footnote", "1", "two-pairs", true)]
    [InlineData("endnote", "i", "two-pairs-reverse", true)]
    [InlineData("footnote", "1", "two-inners", false)]
    [InlineData("endnote", "i", "final-edge", false)]
    public async Task StandaloneDeletionInASurvivingNoteRetainsANestedPairAndADisjointRange(
        string kind, string citation, string profile, bool qualifies)
    {
        const string scarlet = "<text:span text:style-name='Red'>scarlet</text:span>";
        const string olive = "<text:span text:style-name='Green'>olive</text:span>";
        const string azure = "<text:span text:style-name='Blue'>azure</text:span>";
        const string copper = "<text:span text:style-name='Red'>copper</text:span>";
        const string zinc = "<text:span text:style-name='Green'>zinc</text:span>";
        var twoPairs = profile is "two-pairs" or "two-pairs-reverse";
        var reversed = profile is "nested-last" or "two-pairs-reverse";
        var prefix = profile == "two-inners" ? BookmarkRange("OtherInner", scarlet) + " gap " : scarlet;
        var pair = BookmarkRange("Outer", "prefix " + prefix + BookmarkRange("Inner", olive + " middle " + azure) + " suffix");
        var sibling = BookmarkRange("Separate", copper + (twoPairs ? BookmarkRange("OtherInner", zinc) : zinc) + " tail");
        var groups = reversed
            ? sibling + " between " + pair
            : pair + (profile == "touching" ? "" : " between ") + sibling;
        var historical = "<text:p>Cut " + groups + (profile == "final-edge" ? "" : " end.") + "</text:p>";
        if (!qualifies)
        {
            using var strict = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
            await AssertStandaloneNoteBookmarkRefusal(strict);
        }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            qualifies ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var outerText = profile == "two-inners" ? "prefix scarlet gap olive middle azure suffix" : "prefix scarletolive middle azure suffix";
            const string separateText = "copperzinc tail";
            var note = Read(zip, "word/" + kind + "s.xml");
            var expectedGroups = reversed ? separateText + " between " + outerText
                : outerText + (profile == "touching" ? "" : " between ") + separateText;
            var expectedText = "Cut " + expectedGroups + (profile == "final-edge" ? "" : " end.");
            AssertStandaloneNoteDeletionText(note, expectedText);
            if (!qualifies)
            {
                AssertStandaloneNoteBookmarkOmission(note, sink, profile == "two-inners" ? 8 : 6);
                return;
            }
            Assert.Empty(sink.Diagnostics);
            var deletion = Assert.Single(note.Descendants(W + "del"));
            var starts = deletion.Elements(W + "bookmarkStart").ToArray();
            var ends = deletion.Elements(W + "bookmarkEnd").ToArray();
            string[] siblingNames = twoPairs ? ["Separate", "OtherInner"] : ["Separate"];
            string[] names = reversed ? [..siblingNames, "Outer", "Inner"] : ["Outer", "Inner", ..siblingNames];
            Assert.Equal(names, starts.Select(start => (string?)start.Attribute(W + "name")));
            Assert.Equal(names.Length, ends.Length);
            Assert.Equal(names.Length, starts.Select(start => (string?)start.Attribute(W + "id")).Distinct().Count());
            var ranges = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Outer"] = outerText,
                ["Inner"] = "olive middle azure",
                ["Separate"] = separateText,
                ["OtherInner"] = "zinc"
            };
            foreach (var start in starts)
            {
                var end = Assert.Single(ends, end => (string?)end.Attribute(W + "id") == (string?)start.Attribute(W + "id"));
                var name = (string?)start.Attribute(W + "name") ?? throw new InvalidOperationException();
                Assert.Contains(end, start.ElementsAfterSelf());
                Assert.Equal(ranges[name], string.Concat(start.ElementsAfterSelf()
                    .TakeWhile(element => element != end).Select(element => element.Value)));
            }
        });
    }

    [Theory]
    [InlineData("footnote", "1", "separated", true)]
    [InlineData("endnote", "i", "separated", true)]
    [InlineData("footnote", "1", "touching", false)]
    [InlineData("endnote", "i", "touching", false)]
    [InlineData("footnote", "1", "blank-gap", false)]
    [InlineData("footnote", "1", "styled-gap", false)]
    [InlineData("endnote", "i", "styled-leading", false)]
    [InlineData("endnote", "i", "styled-trailing", false)]
    [InlineData("footnote", "1", "third-sibling", true)]
    [InlineData("endnote", "i", "third-named-sibling", true)]
    [InlineData("footnote", "1", "touching-third", false)]
    [InlineData("footnote", "1", "two-touching-pairs", false)]
    [InlineData("endnote", "i", "disjoint-touching-pairs", false)]
    [InlineData("footnote", "1", "three-touching-pairs", false)]
    [InlineData("footnote", "1", "fourth-sibling", true)]
    [InlineData("endnote", "i", "deeper-third", false)]
    [InlineData("endnote", "i", "preceding-range", false)]
    public async Task StandaloneDeletionInASurvivingNoteRetainsTwoSeparatedInnerBookmarks(
        string kind, string citation, string profile, bool qualifies)
    {
        const string firstText = "scarlet middle olive";
        const string secondText = "azure around copper zinc";
        var first = BookmarkRange("First", Span("Red", "scarlet") + " middle " + Span("Green", "olive"));
        var second = BookmarkRange("Second", Span("Blue", "azure") + " around " + Span("Red", "copper") + " " + Span("Green", "zinc"));
        const string leading = "prefix ";
        const string trailing = " suffix";
        var gap = profile switch { "touching" or "two-touching-pairs" or "disjoint-touching-pairs" or "three-touching-pairs" => "", "blank-gap" => " ", _ => " connects " };
        var firstMargin = profile == "styled-leading" ? Span("Red", leading) : leading;
        var separator = profile == "styled-gap" ? Span("Green", gap) : gap;
        var finalMargin = profile == "styled-trailing" ? Span("Blue", trailing) : trailing;
        var thirdText = profile switch
        {
            "third-named-sibling" => "violet beside teal",
            "deeper-third" => "third around deep tail",
            "third-sibling" or "touching-third" or "two-touching-pairs" or "disjoint-touching-pairs" or "three-touching-pairs" or "fourth-sibling" => "third",
            _ => ""
        };
        var thirdMarkup = profile switch
        {
            "third-named-sibling" => Span("Red", "violet") + " beside " + Span("Green", "teal"),
            "deeper-third" => "third around " + BookmarkRange("Deep", "deep") + " tail",
            _ => thirdText
        };
        var thirdGap = thirdText.Length == 0 || profile is "touching-third" or "two-touching-pairs" or "three-touching-pairs" ? "" : " beyond ";
        var third = thirdText.Length == 0 ? "" : thirdGap + BookmarkRange("Third", thirdMarkup);
        var fourthGap = profile == "fourth-sibling" ? " then " : "";
        var fourth = profile is "fourth-sibling" or "disjoint-touching-pairs" or "three-touching-pairs"
            ? fourthGap + BookmarkRange("Fourth", "fourth") : "";
        var preceding = profile == "preceding-range" ? BookmarkRange("Separate", "separate") + " outside " : "";
        var outer = BookmarkRange("Outer", firstMargin + first + separator + second + third + fourth + finalMargin);
        var historical = "<text:p>Cut " + preceding + outer + " end.</text:p>";
        var keepsTouchingPairs = profile is "touching" or "touching-third" or "two-touching-pairs"
            or "disjoint-touching-pairs" or "three-touching-pairs";
        const string sharedBoundary = "attach text inserted at a shared note bookmark boundary";
        if (!qualifies)
        {
            using var strict = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
            await AssertStandaloneNoteBookmarkRefusal(strict, keepsTouchingPairs ? sharedBoundary : "no qualified history binding");
        }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            qualifies ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/" + kind + "s.xml");
            var outerText = leading + firstText + gap + secondText + thirdGap + thirdText
                + (fourth.Length != 0 ? fourthGap + "fourth" : "") + trailing;
            var expectedText = "Cut " + (profile == "preceding-range" ? "separate outside " : "") + outerText + " end.";
            AssertStandaloneNoteDeletionText(note, expectedText);
            if (!qualifies && !keepsTouchingPairs)
            {
                var count = profile switch { "deeper-third" => 10, "preceding-range" => 8, _ => 6 };
                AssertStandaloneNoteBookmarkOmission(note, sink, count);
                return;
            }
            if (keepsTouchingPairs) { Assert.Contains(sharedBoundary, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
            else { Assert.Empty(sink.Diagnostics); }
            var deletion = Assert.Single(note.Descendants(W + "del"));
            var marks = deletion.Elements().Where(x => x.Name == W + "bookmarkStart" || x.Name == W + "bookmarkEnd").ToArray();
            var rangeCount = fourth.Length != 0 ? 5 : thirdText.Length == 0 ? 3 : 4;
            Assert.Equal(2 * rangeCount, marks.Length);
            Assert.Equal(rangeCount, marks.Where(x => x.Name == W + "bookmarkStart").Select(NoteDeletionBookmarkId).Distinct().Count());
            AssertNoteDeletionBookmarkRange(marks[0], marks[^1], "Outer", outerText);
            AssertNoteDeletionBookmarkRange(marks[1], marks[2], "First", firstText);
            AssertNoteDeletionBookmarkRange(marks[3], marks[4], "Second", secondText);
            if (profile is "touching" or "two-touching-pairs" or "disjoint-touching-pairs" or "three-touching-pairs")
            { Assert.Same(marks[3], marks[2].NextNode); }
            if (profile is "touching-third" or "two-touching-pairs" or "three-touching-pairs")
            { Assert.Same(marks[5], marks[4].NextNode); }
            if (profile is "disjoint-touching-pairs" or "three-touching-pairs")
            { Assert.Same(marks[7], marks[6].NextNode); }
            if (rangeCount >= 4) { AssertNoteDeletionBookmarkRange(marks[5], marks[6], "Third", thirdText); }
            if (rangeCount == 5) { AssertNoteDeletionBookmarkRange(marks[7], marks[8], "Fourth", "fourth"); }
        });

        static string Span(string owner, string text) => $"<text:span text:style-name='{owner}'>{text}</text:span>";
    }

    [Theory]
    [InlineData("endnote", "i", "four-adjacent", true)]
    [InlineData("footnote", "1", "chain-before-pair", true)]
    [InlineData("endnote", "i", "pair-before-chain", true)]
    [InlineData("footnote", "1", "no-trailing-margin", false)]
    [InlineData("footnote", "1", "five-adjacent", true)]
    [InlineData("endnote", "i", "five-adjacent-reversed", true)]
    [InlineData("endnote", "i", "four-split", false)]
    [InlineData("footnote", "1", "six-adjacent", false)]
    public async Task StandaloneNoteDeletionDistinguishesFourAdjacentLeavesFromNeighboringShapes(
        string kind, string citation, string profile, bool retained)
    {
        const string sharedBoundary = "attach text inserted at a shared note bookmark boundary";
        const string leading = "prefix ";
        var trailing = profile == "no-trailing-margin" ? "" : " suffix";
        var values = new[] { "redwood", "birch sprig", "cedar cone", "elm leaf", "maple twig", "yew" };
        var gaps = profile switch
        {
            "chain-before-pair" => new[] { "", "", " and ", "", " then ", "" },
            "pair-before-chain" => new[] { " and ", "", " then ", "", "", "" },
            "five-adjacent" => new[] { "", "", "", "", " then ", "" },
            "five-adjacent-reversed" => new[] { " and ", "", "", "", "", "" },
            "four-split" => new[] { "", "", " and ", "", "", "" },
            "six-adjacent" => new[] { "", "", "", "", "", "" },
            _ => new[] { " and ", " then ", "", "", "", "" }
        };
        var ranges = Enumerable.Range(0, values.Length)
            .Select(index => BookmarkRange("Leaf" + index, values[index]) + gaps[index]);
        var authored = leading + string.Concat(ranges) + trailing;
        var outerText = leading + string.Concat(values.Zip(gaps).Select(pair => pair.First + pair.Second)) + trailing;
        var historical = "<text:p>Cut " + BookmarkRange("Outer", authored) + " end.</text:p>";
        using var strict = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        await AssertStandaloneNoteBookmarkRefusal(strict, retained ? sharedBoundary : "no qualified history binding");

        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        var file = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(file, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/" + kind + "s.xml");
            AssertStandaloneNoteDeletionText(note, "Cut " + outerText + " end.");
            if (!retained)
            {
                AssertStandaloneNoteBookmarkOmission(note, sink, 14);
                return;
            }

            Assert.Contains(sharedBoundary, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            var deletion = Assert.Single(note.Descendants(W + "del"));
            var marks = deletion.Elements().Where(x => x.Name == W + "bookmarkStart" || x.Name == W + "bookmarkEnd").ToArray();
            Assert.Equal(14, marks.Length);
            Assert.Equal(7, marks.Where(x => x.Name == W + "bookmarkStart").Select(NoteDeletionBookmarkId).Distinct().Count());
            AssertNoteDeletionBookmarkRange(marks[0], marks[^1], "Outer", outerText);
            for (var index = 0; index < values.Length; index++)
            {
                var offset = 1 + 2 * index;
                AssertNoteDeletionBookmarkRange(marks[offset], marks[offset + 1], "Leaf" + index, values[index]);
                if (index + 1 < values.Length)
                {
                    Assert.Equal(gaps[index].Length == 0, ReferenceEquals(marks[offset + 2], marks[offset + 1].NextNode));
                }
            }
        });
    }

    [Theory]
    [InlineData("footnote", "1", 3, true)]
    [InlineData("endnote", "i", 4, false)]
    public async Task StandaloneNoteDeletionRetainsThreeDisjointTouchingBookmarkPairs(
        string kind, string citation, int pairCount, bool retained)
    {
        const string sharedBoundary = "attach text inserted at a shared note bookmark boundary";
        const string betweenPairs = " and ";
        var left = new[] { "redwood", "birch sprig", "cedar cone", "elm leaf" };
        var right = new[] { "maple twig", "yew", "holly sprig", "linden" };
        var pairs = Enumerable.Range(0, pairCount).Select(index =>
            BookmarkRange("Left" + index, left[index]) + BookmarkRange("Right" + index, right[index]));
        var expectedText = "prefix " + string.Join(betweenPairs, left.Zip(right).Take(pairCount)
            .Select(pair => pair.First + pair.Second)) + " suffix";
        var historical = "<text:p>Cut " + BookmarkRange("Outer", "prefix " + string.Join(betweenPairs, pairs) + " suffix") + " end.</text:p>";
        using var strict = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        await AssertStandaloneNoteBookmarkRefusal(strict, retained ? sharedBoundary : "no qualified history binding");

        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        var file = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        await DocumentOutputAssertions.Inspect(file, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/" + kind + "s.xml");
            AssertStandaloneNoteDeletionText(note, "Cut " + expectedText + " end.");
            if (!retained)
            {
                AssertStandaloneNoteBookmarkOmission(note, sink, 4 * pairCount + 2);
                return;
            }

            Assert.Contains(sharedBoundary, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            var deletion = Assert.Single(note.Descendants(W + "del"));
            var marks = deletion.Elements().Where(x => x.Name == W + "bookmarkStart" || x.Name == W + "bookmarkEnd").ToArray();
            Assert.Equal(4 * pairCount + 2, marks.Length);
            Assert.Equal(2 * pairCount + 1, marks.Where(x => x.Name == W + "bookmarkStart").Select(NoteDeletionBookmarkId).Distinct().Count());
            AssertNoteDeletionBookmarkRange(marks[0], marks[^1], "Outer", expectedText);
            for (var index = 0; index < pairCount; index++)
            {
                var offset = 1 + 4 * index;
                AssertNoteDeletionBookmarkRange(marks[offset], marks[offset + 1], "Left" + index, left[index]);
                AssertNoteDeletionBookmarkRange(marks[offset + 2], marks[offset + 3], "Right" + index, right[index]);
                Assert.Same(marks[offset + 2], marks[offset + 1].NextNode);
            }
        });
    }

    [Theory]
    [InlineData("footnote", "1", "separated", true)]
    [InlineData("endnote", "i", "reversed", true)]
    [InlineData("footnote", "1", "touching", false)]
    [InlineData("endnote", "i", "styled-outer-margin", false)]
    [InlineData("footnote", "1", "styled-middle-margin", false)]
    [InlineData("endnote", "i", "missing-middle-margin", false)]
    [InlineData("footnote", "1", "third-grandchild", true)]
    [InlineData("endnote", "i", "third-named-grandchild-reversed", true)]
    [InlineData("footnote", "1", "touching-third-grandchild", false)]
    [InlineData("endnote", "i", "fourth-grandchild", true)]
    [InlineData("endnote", "i", "fourth-named-grandchild-reversed", true)]
    [InlineData("footnote", "1", "fifth-grandchild", true)]
    [InlineData("footnote", "1", "touching-fourth-grandchild", false)]
    [InlineData("footnote", "1", "crossing-fourth-grandchild", false)]
    public async Task StandaloneNoteDeletionRetainsTwoSeparatedGrandchildBookmarks(
        string kind, string citation, string profile, bool qualifies)
    {
        const string firstText = "scarlet middle olive";
        const string secondText = "azure around amber";
        var first = BookmarkRange("First", "<text:span text:style-name='Red'>scarlet</text:span> middle olive");
        var second = BookmarkRange("Second", "<text:span text:style-name='Blue'>azure</text:span> around amber");
        var reversed = profile is "reversed" or "third-named-grandchild-reversed" or "fourth-named-grandchild-reversed";
        if (reversed) { (first, second) = (second, first); }
        var gap = profile == "touching" ? "" : " connects ";
        var thirdText = profile switch
        {
            "third-named-grandchild-reversed" or "fourth-named-grandchild-reversed" => "violet beside teal",
            "third-grandchild" or "touching-third-grandchild" or "fourth-grandchild" or "fifth-grandchild"
                or "touching-fourth-grandchild" or "crossing-fourth-grandchild" => "extra",
            _ => ""
        };
        var thirdMarkup = profile is "third-named-grandchild-reversed" or "fourth-named-grandchild-reversed"
            ? "<text:span text:style-name='Red'>violet</text:span> beside <text:span text:style-name='Green'>teal</text:span>"
            : thirdText;
        var thirdGap = thirdText.Length == 0 || profile == "touching-third-grandchild" ? "" : " beyond ";
        var third = thirdText.Length == 0 ? "" : thirdGap + BookmarkRange("Extra", thirdMarkup);
        var fourthText = profile switch
        {
            "fourth-named-grandchild-reversed" => "cobalt beyond gold",
            "fourth-grandchild" or "fifth-grandchild" or "touching-fourth-grandchild" or "crossing-fourth-grandchild" => "fourth",
            _ => ""
        };
        var fourthMarkup = profile == "fourth-named-grandchild-reversed"
            ? "<text:span text:style-name='Blue'>cobalt</text:span> beyond <text:span text:style-name='Green'>gold</text:span>"
            : fourthText;
        var fourthGap = fourthText.Length == 0 || profile == "touching-fourth-grandchild" ? "" : " then ";
        var fourth = fourthText.Length == 0 ? "" : fourthGap + BookmarkRange("Fourth", fourthMarkup);
        if (profile == "crossing-fourth-grandchild")
        {
            third = thirdGap + "<text:bookmark-start text:name='Extra'/>ex<text:bookmark-start text:name='Fourth'/>"
                + "tra<text:bookmark-end text:name='Extra'/>";
            fourth = fourthGap + fourthText + "<text:bookmark-end text:name='Fourth'/>";
        }
        var fifth = profile == "fifth-grandchild" ? " finally " + BookmarkRange("Fifth", "fifth") : "";
        var middleEnd = profile == "missing-middle-margin" ? "" : " close";
        var middleMarkup = profile == "styled-middle-margin"
            ? "<text:span text:style-name='Green'>inside </text:span>" : "inside ";
        var outerMarkup = profile == "styled-outer-margin"
            ? "<text:span text:style-name='Green'>prefix </text:span>" : "prefix ";
        var middle = BookmarkRange("Middle", middleMarkup + first + gap + second + third + fourth + fifth + middleEnd);
        var historical = "<text:p>Cut " + BookmarkRange("Outer", outerMarkup + middle + " suffix") + " end.</text:p>";
        if (!qualifies)
        {
            using var strict = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
            await AssertStandaloneNoteBookmarkRefusal(strict);
        }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            qualifies ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/" + kind + "s.xml");
            var middleText = "inside " + (reversed ? secondText : firstText) + gap + (reversed ? firstText : secondText)
                + thirdGap + thirdText + fourthGap + fourthText + (fifth.Length == 0 ? "" : " finally fifth") + middleEnd;
            var outerText = "prefix " + middleText + " suffix";
            AssertStandaloneNoteDeletionText(note, "Cut " + outerText + " end.");
            if (!qualifies)
            {
                var count = fifth.Length != 0 ? 14 : fourthText.Length != 0 ? 12 : thirdText.Length != 0 ? 10 : 8;
                AssertStandaloneNoteBookmarkOmission(note, sink, count);
                return;
            }
            Assert.Empty(sink.Diagnostics);
            var deletion = Assert.Single(note.Descendants(W + "del"));
            var marks = deletion.Elements().Where(x => x.Name == W + "bookmarkStart" || x.Name == W + "bookmarkEnd").ToArray();
            var rangeCount = fifth.Length != 0 ? 7 : fourthText.Length != 0 ? 6 : thirdText.Length != 0 ? 5 : 4;
            Assert.Equal(2 * rangeCount, marks.Length);
            Assert.Equal(rangeCount, marks.Where(x => x.Name == W + "bookmarkStart").Select(NoteDeletionBookmarkId).Distinct().Count());
            AssertNoteDeletionBookmarkRange(marks[0], marks[^1], "Outer", outerText);
            AssertNoteDeletionBookmarkRange(marks[1], marks[^2], "Middle", middleText);
            AssertNoteDeletionBookmarkRange(marks[2], marks[3], reversed ? "Second" : "First", reversed ? secondText : firstText);
            AssertNoteDeletionBookmarkRange(marks[4], marks[5], reversed ? "First" : "Second", reversed ? firstText : secondText);
            if (rangeCount >= 5) { AssertNoteDeletionBookmarkRange(marks[6], marks[7], "Extra", thirdText); }
            if (rangeCount >= 6) { AssertNoteDeletionBookmarkRange(marks[8], marks[9], "Fourth", fourthText); }
            if (rangeCount == 7) { AssertNoteDeletionBookmarkRange(marks[10], marks[11], "Fifth", "fifth"); }
        });
    }

    [Fact]
    public Task StandaloneNoteDeletionRetainsManySeparatedGrandchildBookmarks()
        => AssertStandaloneNoteDeletionRetainsManySeparatedBookmarks(nested: true);

    [Fact]
    public Task StandaloneNoteDeletionRetainsManySeparatedChildBookmarks()
        => AssertStandaloneNoteDeletionRetainsManySeparatedBookmarks(nested: false);

    private static async Task AssertStandaloneNoteDeletionRetainsManySeparatedBookmarks(bool nested)
    {
        const int children = 64;
        var childIds = Enumerable.Range(1, children).Select(index => "Child" + index).ToArray();
        var childText = childIds.Select(name => "Text for " + name).ToArray();
        var childrenMarkup = childIds.Zip(childText, (name, value) => BookmarkRange(name, value));
        var middleText = string.Join(" between ", childText);
        var middleMarkup = string.Join(" between ", childrenMarkup);
        if (nested)
        {
            middleText = "inside " + middleText + " close";
            middleMarkup = BookmarkRange("Middle", "inside " + middleMarkup + " close");
        }
        var outerText = "prefix " + middleText + " suffix";
        var historical = "<text:p>Cut " + BookmarkRange("Outer", "prefix " + middleMarkup + " suffix") + " end.</text:p>";
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = StandaloneNoteBookmarkSource("footnote", "1", SpacedDeletionAnchor, historical);
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            UnsupportedContentHandling.Strict, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/footnotes.xml");
            AssertStandaloneNoteDeletionText(note, "Cut " + outerText + " end.");
            Assert.Empty(sink.Diagnostics);
            var deletion = Assert.Single(note.Descendants(W + "del"));
            var marks = deletion.Elements().Where(x => x.Name == W + "bookmarkStart" || x.Name == W + "bookmarkEnd").ToArray();
            var containers = nested ? 2 : 1;
            Assert.Equal(2 * (children + containers), marks.Length);
            Assert.Equal(children + containers, marks.Where(x => x.Name == W + "bookmarkStart").Select(NoteDeletionBookmarkId).Distinct().Count());
            AssertNoteDeletionBookmarkRange(marks[0], marks[^1], "Outer", outerText);
            if (nested) { AssertNoteDeletionBookmarkRange(marks[1], marks[^2], "Middle", middleText); }
            for (var index = 0; index < childIds.Length; index++)
            {
                var start = containers + 2 * index;
                AssertNoteDeletionBookmarkRange(marks[start], marks[start + 1], childIds[index], childText[index]);
            }
        });
    }

    [Theory]
    [InlineData("footnote", "1", 3, "separated", true)]
    [InlineData("endnote", "i", 64, "separated", true)]
    [InlineData("footnote", "1", 3, "touching", false)]
    [InlineData("endnote", "i", 4, "crossing-parents", false)]
    [InlineData("footnote", "1", 4, "styled-deep-margin", false)]
    [InlineData("footnote", "1", 4, "branch-after", true)]
    [InlineData("endnote", "i", 4, "one-leaf", false)]
    public async Task StandaloneNoteDeletionRetainsADeepChainWithSeparatedBookmarkSiblings(
        string kind, string citation, int depth, string profile, bool qualifies)
    {
        const string firstText = "scarlet leaf";
        const string secondText = "azure leaf";
        var first = BookmarkRange("First", "<text:span text:style-name='Red'>scarlet</text:span> leaf");
        var second = BookmarkRange("Second", "<text:span text:style-name='Blue'>azure</text:span> leaf");
        var gap = profile == "touching" ? "" : " between ";
        var markup = profile == "one-leaf" ? first : first + gap + second;
        var text = profile == "one-leaf" ? firstText : firstText + gap + secondText;
        var enclosingText = new string[depth];
        for (var level = depth - 1; level >= 0; level--)
        {
            var name = "Container" + level;
            var prefix = "Start of " + name + ". ";
            var suffix = " End of " + name + ".";
            if (level == 1 && profile == "branch-after")
            {
                markup += " fork " + BookmarkRange("Side", "nearby");
                text += " fork nearby";
            }
            text = prefix + text + suffix;
            enclosingText[level] = text;
            var leading = level == depth - 1 && profile == "styled-deep-margin"
                ? $"<text:span text:style-name='Green'>{prefix}</text:span>" : prefix;
            var endName = profile == "crossing-parents" ? level switch
            {
                2 => "Container3",
                3 => "Container2",
                _ => name
            } : name;
            markup = $"<text:bookmark-start text:name='{name}'/>{leading}{markup}{suffix}<text:bookmark-end text:name='{endName}'/>";
        }
        var expectedText = "Cut " + text + " end.";
        var historical = "<text:p>Cut " + markup + " end.</text:p>";
        if (!qualifies)
        {
            using var strict = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
            await AssertStandaloneNoteBookmarkRefusal(strict);
        }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            qualifies ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/" + kind + "s.xml");
            AssertStandaloneNoteDeletionText(note, expectedText);
            if (!qualifies)
            {
                var count = depth + (profile == "one-leaf" ? 1 : 2);
                AssertStandaloneNoteBookmarkOmission(note, sink, 2 * count);
                return;
            }
            Assert.Empty(sink.Diagnostics);
            var deletion = Assert.Single(note.Descendants(W + "del"));
            var marks = deletion.Elements().Where(x => x.Name == W + "bookmarkStart" || x.Name == W + "bookmarkEnd").ToArray();
            var branchAfter = profile == "branch-after";
            var ranges = depth + (branchAfter ? 3 : 2);
            Assert.Equal(2 * ranges, marks.Length);
            Assert.Equal(ranges, marks.Where(x => x.Name == W + "bookmarkStart").Select(NoteDeletionBookmarkId).Distinct().Count());
            for (var level = 0; level < depth; level++)
            {
                AssertNoteDeletionBookmarkRange(marks[level], marks[^(level + (branchAfter && level > 1 ? 3 : 1))], "Container" + level, enclosingText[level]);
            }
            AssertNoteDeletionBookmarkRange(marks[depth], marks[depth + 1], "First", firstText);
            AssertNoteDeletionBookmarkRange(marks[depth + 2], marks[depth + 3], "Second", secondText);
            if (branchAfter) { AssertNoteDeletionBookmarkRange(marks[^4], marks[^3], "Side", "nearby"); }
        });
    }

    [Theory]
    [InlineData("footnote", "1", 2, "separated", true)]
    [InlineData("endnote", "i", 12, "separated", true)]
    [InlineData("footnote", "1", 2, "touching", false)]
    [InlineData("endnote", "i", 2, "styled-separator", false)]
    [InlineData("footnote", "1", 2, "mixed-first", true)]
    [InlineData("endnote", "i", 2, "mixed-last", true)]
    [InlineData("endnote", "i", 9, "late-branch", true)]
    [InlineData("footnote", "1", 9, "early-branch", true)]
    [InlineData("footnote", "1", 2, "mixed-styled-separator", false)]
    [InlineData("endnote", "i", 2, "one-leaf", false)]
    [InlineData("footnote", "1", 3, "deep-mixed-first", true)]
    [InlineData("endnote", "i", 3, "deep-mixed-last", true)]
    [InlineData("footnote", "1", 3, "deep-touching", false)]
    [InlineData("endnote", "i", 3, "deep-styled-separator", false)]
    public async Task StandaloneNoteDeletionRetainsSeparatedSiblingBookmarkBranches(
        string kind, string citation, int branchCount, string profile, bool qualifies)
    {
        const string firstText = "scarlet leaf";
        const string secondText = "azure leaf";
        var deep = profile.StartsWith("deep-", StringComparison.Ordinal);
        var markup = new string[branchCount];
        var branchText = new string[branchCount];
        var bridgeText = new string?[branchCount];
        var leaves = new bool[branchCount];
        var ranges = 1;
        for (var index = 0; index < branchCount; index++)
        {
            leaves[index] = profile switch
            {
                "mixed-first" or "mixed-styled-separator" or "deep-mixed-first" or "deep-touching" => index == 0,
                "mixed-last" or "deep-mixed-last" or "deep-styled-separator" => index == branchCount - 1,
                "late-branch" => index < branchCount - 1,
                "early-branch" => index > 0,
                _ => false
            };
            if (leaves[index])
            {
                branchText[index] = "direct sibling";
                markup[index] = BookmarkRange("Branch" + index, branchText[index]);
                ranges++;
                continue;
            }
            var children = BookmarkRange("First" + index, "<text:span text:style-name='Red'>scarlet</text:span> leaf");
            var childText = firstText;
            ranges += 2;
            if (index != branchCount - 1 || profile != "one-leaf")
            {
                children += " between " + BookmarkRange("Second" + index, "<text:span text:style-name='Blue'>azure</text:span> leaf");
                childText += " between " + secondText;
                ranges++;
            }
            if (index % 2 != 0)
            {
                childText = "Bridge " + childText + " return.";
                children = BookmarkRange("Bridge" + index, "Bridge " + children + " return.");
                bridgeText[index] = childText;
                ranges++;
            }
            branchText[index] = "Lead " + childText + " close.";
            markup[index] = BookmarkRange("Branch" + index, "Lead " + children + " close.");
        }
        var separator = profile is "touching" or "deep-touching" ? "" : " then ";
        var sourceSeparator = profile is "styled-separator" or "mixed-styled-separator" or "deep-styled-separator"
            ? "<text:span text:style-name='Green'> then </text:span>" : separator;
        var siblingText = string.Join(separator, branchText);
        var siblings = string.Join(sourceSeparator, markup);
        if (deep)
        {
            siblingText = "inner " + siblingText + " return.";
            siblings = BookmarkRange("Intermediate", "inner " + siblings + " return.");
            ranges++;
        }
        var outerText = "prefix " + siblingText + " suffix";
        var historical = "<text:p>Cut " + BookmarkRange("Outer", "prefix " + siblings + " suffix") + " end.</text:p>";
        if (!qualifies)
        {
            using var strict = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
            await AssertStandaloneNoteBookmarkRefusal(strict);
        }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = StandaloneNoteBookmarkSource(kind, citation, SpacedDeletionAnchor, historical);
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            qualifies ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/" + kind + "s.xml");
            AssertStandaloneNoteDeletionText(note, "Cut " + outerText + " end.");
            if (!qualifies)
            {
                AssertStandaloneNoteBookmarkOmission(note, sink, 2 * ranges);
                return;
            }
            Assert.Empty(sink.Diagnostics);
            var deletion = Assert.Single(note.Descendants(W + "del"));
            var marks = deletion.Elements().Where(x => x.Name == W + "bookmarkStart" || x.Name == W + "bookmarkEnd").ToArray();
            Assert.Equal(2 * ranges, marks.Length);
            Assert.Equal(ranges, marks.Where(x => x.Name == W + "bookmarkStart").Select(NoteDeletionBookmarkId).Distinct().Count());
            AssertNoteDeletionBookmarkRange(marks[0], marks[^1], "Outer", outerText);
            if (deep) { AssertNoteDeletionBookmarkRange(marks[1], marks[^2], "Intermediate", siblingText); }
            var position = deep ? 2 : 1;
            for (var index = 0; index < branchCount; index++)
            {
                var branchStart = position++;
                if (leaves[index])
                {
                    AssertNoteDeletionBookmarkRange(marks[branchStart], marks[position++], "Branch" + index, branchText[index]);
                    continue;
                }
                var bridge = bridgeText[index];
                var childStart = position;
                if (bridge is not null) { childStart++; }
                AssertNoteDeletionBookmarkRange(marks[childStart], marks[childStart + 1], "First" + index, firstText);
                AssertNoteDeletionBookmarkRange(marks[childStart + 2], marks[childStart + 3], "Second" + index, secondText);
                if (bridge is not null)
                {
                    AssertNoteDeletionBookmarkRange(marks[position], marks[childStart + 4], "Bridge" + index, bridge);
                    childStart++;
                }
                AssertNoteDeletionBookmarkRange(marks[branchStart], marks[childStart + 4], "Branch" + index, branchText[index]);
                position = childStart + 5;
            }
        });
    }

    private static string NoteDeletionBookmarkId(XElement element) => Assert.IsType<XAttribute>(element.Attribute(W + "id")).Value;

    private static void AssertNoteDeletionBookmarkRange(XElement start, XElement end, string name, string text)
    {
        Assert.Equal(W + "bookmarkStart", start.Name);
        Assert.Equal(W + "bookmarkEnd", end.Name);
        Assert.Equal(name, (string?)start.Attribute(W + "name"));
        Assert.Equal(NoteDeletionBookmarkId(start), NoteDeletionBookmarkId(end));
        Assert.Equal(text, string.Concat(start.ElementsAfterSelf().TakeWhile(element => element != end).Select(element => element.Value)));
    }

    private static async Task AssertStandaloneNoteBookmark(string kind, string citation, string before, string after,
        string profile, bool qualifies)
    {
        const string start = "<text:bookmark-start text:name='Saved Name'/>";
        const string end = "<text:bookmark-end text:name='Saved Name'/>";
        const string namedSpan = "<text:span text:style-name='Red'>marked</text:span>";
        const string secondSpan = "<text:span text:style-name='Green'>second</text:span>";
        const string thirdSpan = "<text:span text:style-name='Blue'>third</text:span>";
        const string fourthSpan = "<text:span text:style-name='Amber'>fourth</text:span>";
        const int manySpanCount = 129;
        var (marked, covered) = profile switch
        {
            "styled" => (namedSpan, "marked"),
            "mixed" => ("prefix " + namedSpan, "prefix marked"),
            "mixed-after" => (namedSpan + " suffix", "marked suffix"),
            "mixed-surround" => ("prefix " + namedSpan + " suffix", "prefix marked suffix"),
            "mixed-two-spans" => ("prefix " + namedSpan + " and " + namedSpan, "prefix marked and marked"),
            "distinct-spans" => ("prefix " + namedSpan + " and " + secondSpan, "prefix marked and second"),
            "distinct-spans-tail-space" => (namedSpan + " and " + secondSpan + " ", "marked and second "),
            "adjacent-distinct" => (namedSpan + secondSpan, "markedsecond"),
            "blank-first-gap" => (namedSpan + " " + secondSpan, "marked second"),
            "single-blank-suffix" => (namedSpan + " ", "marked "),
            "three-repeated-style" => (namedSpan + " and " + secondSpan + " then " + namedSpan, "marked and second then marked"),
            "adjacent-same" => (namedSpan + namedSpan, "markedmarked"),
            "many-repeated" => (string.Join(" then ", Enumerable.Range(0, manySpanCount).Select(i => i % 2 == 0 ? namedSpan : secondSpan)),
                string.Join(" then ", Enumerable.Range(0, manySpanCount).Select(i => i % 2 == 0 ? "marked" : "second"))),
            "three-distinct" => (namedSpan + " and " + secondSpan + " then " + thirdSpan, "marked and second then third"),
            "three-blank-second-gap" => (namedSpan + " and " + secondSpan + " " + thirdSpan, "marked and second third"),
            "four-distinct" => (namedSpan + " and " + secondSpan + " then " + thirdSpan + " and " + fourthSpan,
                "marked and second then third and fourth"),
            _ => ("marked", "marked"),
        };
        var historical = "<text:p>" + before + start + marked + end + after + "</text:p>";
        const string paragraph = "<text:p>Before <text:change text:change-id='d'/>after</text:p>";
        if (!qualifies)
        {
            using var strict = StandaloneNoteBookmarkSource(kind, citation, paragraph, historical);
            await AssertStandaloneNoteBookmarkRefusal(strict);
        }
        using var source = StandaloneNoteBookmarkSource(kind, citation, paragraph, historical);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var policy = qualifies ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy;
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source, policy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/" + kind + "s.xml");
            if (!qualifies)
            {
                AssertStandaloneNoteDeletionText(note, before + covered + after);
                AssertStandaloneNoteBookmarkOmission(note, sink, 2);
                return;
            }
            var deletion = Assert.Single(note.Descendants(W + "del"));
            Assert.Empty(deletion.Ancestors(W + "ins"));
            var bookmarkStart = Assert.Single(deletion.Elements(W + "bookmarkStart"));
            var bookmarkEnd = Assert.Single(deletion.Elements(W + "bookmarkEnd"));
            Assert.Equal("OdsOox1", (string?)bookmarkStart.Attribute(W + "name"));
            Assert.Equal((string?)bookmarkStart.Attribute(W + "id"), (string?)bookmarkEnd.Attribute(W + "id"));
            Assert.Equal(before, string.Concat(bookmarkStart.ElementsBeforeSelf().Select(item => item.Value)));
            var runs = bookmarkStart.ElementsAfterSelf().TakeWhile(item => item != bookmarkEnd).ToArray();
            Assert.Equal(covered, string.Concat(runs.Select(item => item.Value)));
            Assert.Equal(after, string.Concat(bookmarkEnd.ElementsAfterSelf().Select(item => item.Value)));
            var styles = Read(zip, "word/styles.xml");
            var styled = runs.Where(run => run.Element(W + "rPr")?.Element(W + "rStyle") is not null).ToArray();
            var expected = profile switch
            {
                "plain" => [],
                "mixed-two-spans" => new[] { "marked", "marked" },
                "adjacent-same" => ["markedmarked"],
                "distinct-spans" or "distinct-spans-tail-space" or "adjacent-distinct" or "blank-first-gap" => ["marked", "second"],
                "three-distinct" or "three-blank-second-gap" => ["marked", "second", "third"],
                "three-repeated-style" => ["marked", "second", "marked"],
                "four-distinct" => ["marked", "second", "third", "fourth"],
                "many-repeated" => Enumerable.Range(0, manySpanCount).Select(i => i % 2 == 0 ? "marked" : "second").ToArray(),
                _ => ["marked"]
            };
            Assert.Equal(expected, styled.Select(run => run.Value));
            var styleIds = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var run in styled)
            {
                var rgb = run.Value switch { "marked" or "markedmarked" => "B62A33", "second" => "1C6837", "third" => "2545A1", _ => "9E5801" };
                var styleId = AssertNamedPaint(run, rgb);
                if (!styleIds.TryAdd(run.Value, styleId)) { Assert.Equal(styleIds[run.Value], styleId); }
            }

            string AssertNamedPaint(XElement run, string expected)
            {
                var properties = run.Element(W + "rPr");
                Assert.Null(properties?.Element(W + "color"));
                var styleId = (string?)properties?.Element(W + "rStyle")?.Attribute(W + "val");
                Assert.NotNull(styleId);
                var style = Assert.Single(styles.Descendants(W + "style"), item => (string?)item.Attribute(W + "styleId") == styleId);
                Assert.Equal(expected, (string?)style.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
                return styleId;
            }
        });
    }

    private const string SpacedDeletionAnchor = "<text:p>Before <text:change text:change-id='d'/> after</text:p>";

    private static MemoryStream StandaloneNoteBookmarkSource(string kind, string citation, string current, string historical)
    {
        var body = "<text:p>Call" + TextDocumentNoteTests.Note(kind, citation, current, "") + " tail.</text:p>";
        return Package(Content(body, Deletion(historical), null), "", HistoricalBookmarkStyles);
    }

    private static string BookmarkRange(string name, string text)
        => $"<text:bookmark-start text:name='{name}'/>{text}<text:bookmark-end text:name='{name}'/>";

    private static async Task AssertStandaloneNoteBookmarkRefusal(Stream source, string diagnostic = "no qualified history binding")
    {
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    private static void AssertStandaloneNoteDeletionText(XDocument note, string expected)
        => Assert.Equal(expected, string.Concat(note.Descendants(W + "delText").Select(run => run.Value)));

    private static void AssertStandaloneNoteBookmarkOmission(
        XDocument note, SpreadsheetConversionTests.DiagnosticSink sink, int diagnosticCount)
    {
        Assert.Empty(note.Descendants(W + "bookmarkStart"));
        Assert.Empty(note.Descendants(W + "bookmarkEnd"));
        Assert.Equal(diagnosticCount, sink.Diagnostics.Count);
    }

    [Fact]
    public Task AQualifiedNoteBookmarkKeepsDirectColorSeparateFromNamedPaint()
        => AssertNoteBookmarkKeepsDirectColorSeparateFromNamedPaint(" and ");

    [Fact]
    public Task AQualifiedNoteBookmarkKeepsAdjacentDirectColorSeparateFromNamedPaint()
        => AssertNoteBookmarkKeepsDirectColorSeparateFromNamedPaint("");

    private static async Task AssertNoteBookmarkKeepsDirectColorSeparateFromNamedPaint(string separator)
    {
        const string automatic = """
            <style:style style:name="Direct" style:family="text" style:parent-style-name="Red">
                <style:text-properties fo:color="#4f172e"/>
            </style:style>
            """;
        var deleted = $"""
            <text:p>prior <text:bookmark-start text:name="Saved Name"/><text:span text:style-name="Direct">local</text:span>{separator}<text:span text:style-name="Green">named</text:span><text:bookmark-end text:name="Saved Name"/> after</text:p>
            """;
        const string current = """
            <text:p>Before <text:change text:change-id="d"/><text:span text:style-name="Green">current</text:span> after</text:p>
            """;
        var body = "<text:p>Call" + TextDocumentNoteTests.Note("footnote", "1", current, "") + " tail.</text:p>";
        using var source = Package(Content(body, Deletion(deleted), null), automatic, HistoricalBookmarkStyles);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            UnsupportedContentHandling.Strict, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/footnotes.xml");
            var deletion = Assert.Single(note.Descendants(W + "del"));
            Assert.Single(deletion.Elements(W + "bookmarkStart"));
            Assert.Single(deletion.Elements(W + "bookmarkEnd"));
            var direct = Properties(deletion, "delText", "local");
            var named = Properties(deletion, "delText", "named");
            var current = Properties(note, "t", "current");
            Assert.Equal("4F172E", (string?)direct.Element(W + "color")?.Attribute(W + "val"));
            Assert.Null(named.Element(W + "color"));
            Assert.Equal("1C6837", (string?)current.Element(W + "color")?.Attribute(W + "val"));
            Assert.Equal((string?)named.Element(W + "rStyle")?.Attribute(W + "val"),
                (string?)current.Element(W + "rStyle")?.Attribute(W + "val"));
        });

        static XElement Properties(XContainer parent, string element, string value)
            => Assert.IsType<XElement>(Assert.Single(parent.Descendants(W + element), text => text.Value == value)
                .Parent?.Element(W + "rPr"));
    }

    [Theory]
    [InlineData("55%", null)]
    [InlineData(null, "18000")]
    [InlineData("0%", null)]
    public Task QualifiedDeletedNotePaintFollowsItsNamedOpacityOnlyWhenItOwnsTheEffectivePaint(
        string? namedOpacity, string? directTransparency)
        => AssertQualifiedNoteOpacity("82%", namedOpacity, directTransparency);

    [Fact]
    public Task QualifiedDeletedNotePaintKeepsFullyTransparentParagraphOpacity()
        => AssertQualifiedNoteOpacity("0%", null, "100000");

    private static async Task AssertQualifiedNoteOpacity(string paragraphOpacity, string? namedOpacity, string? directTransparency)
    {
        const string extension = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
        XNamespace wordPaint = "http://schemas.microsoft.com/office/word/2010/wordml";
        var opacity = namedOpacity is null ? "" : $" loext:opacity='{namedOpacity}'";
        var styles = $"""
            <office:styles xmlns:loext="{extension}">
                <style:style style:name="TintedNote" style:family="paragraph">
                    <style:text-properties fo:color="#3d2631" loext:opacity="{paragraphOpacity}"/>
                </style:style>
                <style:style style:name="Paint" style:family="text">
                    <style:text-properties fo:color="#9e184d"{opacity}/>
                </style:style>
            </office:styles>
            """;
        const string deleted = """
            <text:p text:style-name="TintedNote">prior <text:bookmark-start text:name="Saved Name"/><text:span text:style-name="Paint">marked</text:span><text:bookmark-end text:name="Saved Name"/> after</text:p>
            """;
        const string current = """
            <text:p text:style-name="TintedNote">Before <text:change text:change-id="d"/> after</text:p>
            """;
        var body = "<text:p>Call" + TextDocumentNoteTests.Note("footnote", "1", current, "") + " tail.</text:p>";
        using var source = Package(Content(body, Deletion(deleted), null), "", styles);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            UnsupportedContentHandling.Strict, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/footnotes.xml");
            var deletion = Assert.Single(note.Descendants(W + "del"));
            Assert.Single(deletion.Elements(W + "bookmarkStart"));
            Assert.Single(deletion.Elements(W + "bookmarkEnd"));
            var run = Assert.Single(deletion.Descendants(W + "delText"), item => item.Value == "marked").Parent;
            var properties = Assert.IsType<XElement>(run?.Element(W + "rPr"));
            var styleId = (string?)properties.Element(W + "rStyle")?.Attribute(W + "val");
            var definitions = Read(zip, "word/styles.xml");
            var style = Assert.Single(definitions.Descendants(W + "style"), item => (string?)item.Attribute(W + "styleId") == styleId);
            var owner = Assert.IsType<XElement>(style.Element(W + "rPr"));
            Assert.Equal("9E184D", (string?)owner.Element(W + "color")?.Attribute(W + "val"));
            var alpha = properties.Descendants(wordPaint + "alpha").SingleOrDefault();
            Assert.Equal(directTransparency, (string?)alpha?.Attribute(wordPaint + "val"));
            Assert.Equal(directTransparency is null ? null : "9E184D", (string?)properties.Element(W + "color")?.Attribute(W + "val"));
            if (namedOpacity is "55%" or "0%")
            {
                Assert.Null(properties.Element(wordPaint + "textFill"));
                var ownerTransparency = namedOpacity == "55%" ? "45000" : "100000";
                Assert.Equal(ownerTransparency, (string?)Assert.Single(owner.Descendants(wordPaint + "alpha")).Attribute(wordPaint + "val"));
            }
        });
    }

    [Fact]
    public Task QualifiedNoteHistoryUsesNamedParagraphPaintWithoutLiftingIdenticalDirectPaint()
        => AssertQualifiedNoteParagraphPaint("55%", "45000", 0, null);

    [Theory]
    [InlineData("100%", "0")]
    [InlineData("0%", "100000")]
    public Task QualifiedNoteHistoryKeepsNamedParagraphOpacityEndpoints(string sourceOpacity, string ooXmlAlpha)
        => AssertQualifiedNoteParagraphPaint(sourceOpacity, ooXmlAlpha, 0, null);

    [Fact]
    public Task QualifiedNoteHistoryKeepsNamedParagraphColorWithUnspecifiedOpacity()
        => AssertQualifiedNoteParagraphPaint(null, null, 0, null);

    [Theory]
    [InlineData(null, null, 1)]
    [InlineData("55%", "45000", 2)]
    public Task QualifiedNoteHistoryKeepsPaintOnTheNamedParagraphAncestor(string? sourceOpacity, string? ooXmlAlpha, int inheritedLevels)
        => AssertQualifiedNoteParagraphPaint(sourceOpacity, ooXmlAlpha, inheritedLevels, null);

    [Theory]
    [InlineData(null, null, 1, "right")]
    [InlineData("55%", "45000", 2, "left")]
    public Task QualifiedNoteHistoryUsesTheNamedChildIndentAndAncestorPaint(string? sourceOpacity, string? ooXmlAlpha,
        int inheritedLevels, string side)
        => AssertQualifiedNoteParagraphPaint(sourceOpacity, ooXmlAlpha, inheritedLevels, side);

    [Theory]
    [InlineData(null, null, 1, "firstLine-zero")]
    [InlineData(null, null, 1, "firstLine-positive")]
    [InlineData("55%", "45000", 2, "hanging")]
    public Task QualifiedNoteHistoryUsesFixedFirstLineAndAncestorPaint(string? sourceOpacity, string? ooXmlAlpha,
        int inheritedLevels, string indent)
        => AssertQualifiedNoteParagraphPaint(sourceOpacity, ooXmlAlpha, inheritedLevels, indent);

    [Theory]
    [InlineData(null, null, 1, "right-zero")]
    [InlineData("55%", "45000", 2, "left-hanging")]
    public Task QualifiedNoteHistoryUsesCombinedNamedIndentsAndAncestorPaint(string? sourceOpacity, string? ooXmlAlpha,
        int inheritedLevels, string indent)
        => AssertQualifiedNoteParagraphPaint(sourceOpacity, ooXmlAlpha, inheritedLevels, indent);

    [Theory]
    [InlineData("55%", "45000", "split-left-hanging")]
    [InlineData(null, null, "split-right-zero")]
    public Task QualifiedNoteHistoryUsesSplitNamedIndentsAndAncestorPaint(string? sourceOpacity, string? ooXmlAlpha,
        string indent)
        => AssertQualifiedNoteParagraphPaint(sourceOpacity, ooXmlAlpha, 2, indent);

    private static async Task AssertQualifiedNoteParagraphPaint(string? sourceOpacity, string? ooXmlAlpha,
        int inheritedLevels, string? indent)
    {
        const string extension = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
        XNamespace wordPaint = "http://schemas.microsoft.com/office/word/2010/wordml";
        var opacityAttribute = sourceOpacity is null ? "" : $" loext:opacity=\"{sourceOpacity}\"";
        var paintOwner = inheritedLevels == 0 ? "TintedNote" : "PaintOwner";
        (string Property, string NativeAttribute, string NativeValue)? indentProfile = indent switch
        {
            "firstLine-zero" => ("""fo:text-indent="0cm" style:auto-text-indent="false" """, "firstLine", "0"),
            "firstLine-positive" => ("""fo:text-indent="0.2cm" style:auto-text-indent="false" """, "firstLine", "113"),
            "hanging" => ("""fo:text-indent="-0.2cm" style:auto-text-indent="false" """, "hanging", "113"),
            "right-zero" => ("""fo:margin-right="0.2cm" fo:text-indent="0cm" style:auto-text-indent="false" """, "right", "113"),
            "left-hanging" => ("""fo:margin-left="0.2cm" fo:text-indent="-0.2cm" style:auto-text-indent="false" """, "left", "113"),
            "split-left-hanging" => ("""fo:margin-left="0.2cm" """, "left", "113"),
            "split-right-zero" => ("""fo:text-indent="0cm" style:auto-text-indent="false" """, "firstLine", "0"),
            null => null,
            string side => ($"""fo:margin-{side}="0.2cm" """, side, "113")
        };
        (string Property, string NativeAttribute)? bridgeIndent = indent switch
        {
            "split-left-hanging" => ("""fo:text-indent="-0.2cm" style:auto-text-indent="false" """, "hanging"),
            "split-right-zero" => ("""fo:margin-right="0.2cm" """, "right"),
            _ => null
        };
        var bridgeProperties = bridgeIndent is { } bridge ? $"""<style:paragraph-properties {bridge.Property}/>""" : "";
        var descendants = inheritedLevels == 2
            ? $"""<style:style style:name="PaintBridge" style:family="paragraph" style:parent-style-name="PaintOwner">{bridgeProperties}</style:style>"""
            : "";
        if (inheritedLevels > 0)
        {
            var parent = inheritedLevels == 2 ? "PaintBridge" : "PaintOwner";
            var paragraphProperties = indentProfile is { } layout ? $"<style:paragraph-properties {layout.Property}/>" : "";
            descendants += $"""
                <style:style style:name="TintedNote" style:family="paragraph" style:parent-style-name="{parent}">{paragraphProperties}</style:style>
                """;
        }
        var paragraphStyle = $"""
            <office:styles xmlns:loext="{extension}">
                <style:style style:name="{paintOwner}" style:family="paragraph">
                    <style:text-properties fo:color="#9e184d"{opacityAttribute}/>
                </style:style>
                {descendants}
                <style:style style:name="Emphasis" style:family="text">
                    <style:text-properties fo:font-style="italic"/>
                </style:style>
            </office:styles>
            """;
        var direct = $"""
            <style:style style:name="DirectPaint" style:family="text" xmlns:loext="{extension}">
                <style:text-properties fo:color="#9e184d"{opacityAttribute}/>
            </style:style>
            """;
        const string deleted = """
            <text:p text:style-name="TintedNote"><text:bookmark-start text:name="Saved Name"/>plain <text:span text:style-name="Emphasis">italic</text:span> suffix<text:bookmark-end text:name="Saved Name"/> after</text:p>
            """;
        const string current = """
            <text:p text:style-name="TintedNote">Inherited <text:change text:change-id="d"/><text:span text:style-name="DirectPaint">Same paint</text:span></text:p>
            """;
        var body = "<text:p>Call" + TextDocumentNoteTests.Note("footnote", "1", current, "") + " tail.</text:p>";
        using var source = Package(Content(body, Deletion(deleted), null), direct, paragraphStyle);
        if (indent is "hanging" or "left-hanging" or "split-left-hanging")
        {
            DocumentSettingsTests.AddSettings(source, DocumentSettingsTests.Group("configuration-settings",
                DocumentSettingsTests.Item("NoGapAfterNoteNumber", "boolean", "true")));
        }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source,
            UnsupportedContentHandling.Strict, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var note = Read(zip, "word/footnotes.xml");
            var deletion = Assert.Single(note.Descendants(W + "del"));
            Assert.Single(deletion.Elements(W + "bookmarkStart"));
            Assert.Single(deletion.Elements(W + "bookmarkEnd"));
            var paragraphStyleId = (string?)deletion.Parent?.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val");
            Assert.NotNull(paragraphStyleId);
            var definitions = Read(zip, "word/styles.xml").Descendants(W + "style").ToArray();
            var owner = FindStyle(paragraphStyleId);
            if (indentProfile is { } layout)
            {
                var namedIndents = owner.Element(W + "pPr")?.Element(W + "ind");
                Assert.Equal(layout.NativeValue, (string?)namedIndents?.Attribute(W + layout.NativeAttribute));
                if (indent == "left-hanging") { Assert.Equal("113", (string?)namedIndents?.Attribute(W + "hanging")); }
                if (indent == "right-zero") { Assert.Equal("0", (string?)namedIndents?.Attribute(W + "firstLine")); }
                if (bridgeIndent is { } independent)
                {
                    var parent = FindStyle((string?)owner.Element(W + "basedOn")?.Attribute(W + "val"));
                    Assert.Single(Assert.IsType<XElement>(namedIndents).Attributes());
                    var parentIndents = Assert.IsType<XElement>(parent.Element(W + "pPr")?.Element(W + "ind"));
                    var attribute = Assert.Single(parentIndents.Attributes());
                    Assert.Equal(W + independent.NativeAttribute, attribute.Name);
                    Assert.Equal("113", attribute.Value);
                }
                Assert.Null(deletion.Parent?.Element(W + "pPr")?.Element(W + "ind"));
            }
            for (var level = 0; level < inheritedLevels; level++)
            {
                var properties = owner.Element(W + "rPr");
                Assert.Null(properties?.Element(W + "color"));
                Assert.Null(properties?.Element(wordPaint + "textFill"));
                owner = FindStyle((string?)owner.Element(W + "basedOn")?.Attribute(W + "val"));
            }
            Assert.Equal(paintOwner, (string?)owner.Element(W + "name")?.Attribute(W + "val"));
            AssertPaint(Assert.IsType<XElement>(owner.Element(W + "rPr")));
            AssertPaint(RunProperties(note, "t", "Same paint"));
            foreach (var properties in new[]
            {
                RunProperties(note, "t", "Inherited"),
                RunProperties(deletion, "delText", "plain"),
                RunProperties(deletion, "delText", "italic"),
            })
            {
                Assert.Null(properties.Element(W + "color"));
                Assert.Null(properties.Element(wordPaint + "textFill"));
            }
            Assert.NotNull(RunProperties(deletion, "delText", "italic").Element(W + "rStyle"));

            XElement FindStyle(string? id)
            {
                Assert.NotNull(id);
                return Assert.Single(definitions, style => (string?)style.Attribute(W + "styleId") == id);
            }
        });

        void AssertPaint(XElement properties)
        {
            Assert.Equal("9E184D", (string?)properties.Element(W + "color")?.Attribute(W + "val"));
            if (ooXmlAlpha is null)
            {
                Assert.Null(properties.Element(wordPaint + "textFill"));
            }
            else
            {
                Assert.Equal(ooXmlAlpha, (string?)Assert.Single(properties.Descendants(wordPaint + "alpha")).Attribute(wordPaint + "val"));
            }
        }

        static XElement RunProperties(XContainer parent, string element, string value)
            => Assert.IsType<XElement>(Assert.Single(parent.Descendants(W + element), text => text.Value.Contains(value, StringComparison.Ordinal))
                .Parent?.Element(W + "rPr"));
    }

    [Fact]
    public async Task BookmarkInAnUnqualifiedNestedDeletionKeepsTheDiagnosedFallback()
    {
        const string deleted = """
            <text:p><text:span text:style-name="Red">Old<text:span text:style-name="Green"> nested</text:span></text:span><text:bookmark text:name="Point"/> end</text:p>
            """;
        using var input = Package(Content("<text:p>Before <text:change text:change-id='d'/>after</text:p>", Deletion(deleted), null), "", HistoricalBookmarkStyles);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var body = Read(zip, "word/document.xml");
            Assert.Empty(body.Descendants(W + "bookmarkStart"));
            Assert.Equal("Old nested end", string.Concat(body.Descendants(W + "delText").Select(t => t.Value)));
        });
        Assert.Contains("no qualified history binding", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    private const string HistoricalBookmarkStyles = """
        <office:styles>
          <style:style style:name="Red" style:family="text"><style:text-properties fo:color="#b62a33"/></style:style>
          <style:style style:name="Green" style:family="text"><style:text-properties fo:color="#1c6837"/></style:style>
          <style:style style:name="Blue" style:family="text"><style:text-properties fo:color="#2545a1"/></style:style>
          <style:style style:name="Amber" style:family="text"><style:text-properties fo:color="#9e5801"/></style:style>
        </office:styles>
        """;

    [Theory]
    [InlineData(2)] [InlineData(3)]
    public async Task DeletedParagraphMarksJoinTheCurrentViewAndRestoreEveryPriorBreak(int count)
    {
        const string paragraph = "<text:p text:style-name=\"P\">";
        var deleted = string.Concat(Enumerable.Range(1, count).Select(i => paragraph + "part" + i + "</text:p>"));
        var body = paragraph + "left<text:change text:change-id=\"d\"/>right</text:p>" + paragraph + "tail</text:p>";
        using var input = Package(Content(body, Deletion(deleted), null), "", """
            <office:styles>
              <style:style style:name="P" style:family="paragraph"><style:paragraph-properties fo:margin-top="12pt"/></style:style>
            </office:styles>
            """);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(new[] { "leftright", "tail" }, history.AcceptedParagraphs);
            Assert.Equal(new[] { "leftpart1" }.Concat(Enumerable.Range(2, count - 2).Select(i => "part" + i)).Concat(new[] { "part" + count + "right", "tail" }), history.RejectedParagraphs);
            Assert.Equal(count - 1, history.Atoms.Count(a => a.Kind == "paragraph" && a.Changes.Any(c => c.Kind == "del")));
            using var zip = ZipFile.OpenRead(path);
            var style = Assert.Single(Read(zip, "word/styles.xml").Descendants(W + "style"));
            var styleId = (string?)style.Attribute(W + "styleId");
            Assert.Equal("240", (string?)style.Descendants(W + "spacing").Single().Attribute(W + "before"));
            var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(count + 1, paragraphs.Length);
            Assert.All(paragraphs, item =>
            {
                var properties = item.Element(W + "pPr");
                Assert.Equal(styleId, (string?)properties?.Element(W + "pStyle")?.Attribute(W + "val"));
                Assert.Null(properties?.Element(W + "spacing")?.Attribute(W + "before"));
            });
        });
    }

    [Fact]
    public async Task ABlockDeletionRestoresWholeParagraphsAtItsBodyPosition()
    {
        using var input = Source("<text:p>before</text:p><text:change text:change-id=\"d\"/><text:p>after</text:p>", Deletion("<text:p>first</text:p><text:p>last</text:p>"), null);
        await Inspect(input, history =>
        { Assert.Equal(new[] { "before", "after" }, history.AcceptedParagraphs); Assert.Equal(new[] { "before", "first", "last", "after" }, history.RejectedParagraphs); });
    }

    [Fact]
    public async Task TerminalDeletedBlocksKeepTheCurrentParagraphAndItsCellBoundary()
    {
        foreach (var cell in new[] { false, true })
        {
            const string content = "<text:p>before</text:p><text:change text:change-id=\"d\"/>";
            var body = cell ? "<table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row><table:table-cell>" + content + "</table:table-cell><table:table-cell><text:p>after</text:p></table:table-cell></table:table-row></table:table>" : content;
            using var input = Source(body, Deletion("<text:p>first</text:p><text:p>last</text:p>"), null);
            await Inspect(input, history =>
            {
                Assert.Equal(cell ? new[] { "before", "after" } : ["before"], history.AcceptedParagraphs);
                Assert.Equal(cell ? new[] { "before", "first", "last", "after" } : ["before", "first", "last"], history.RejectedParagraphs);
            });
        }
    }

    [Fact]
    public async Task TerminalPlansComposeWithInlineSplitsAndConsecutiveDeletedBodies()
    {
        var definitions = Deletion("<text:p>first</text:p><text:p>last</text:p>")
            + Deletion("<text:p>block one</text:p>").Replace("\"d\"", "\"one\"", StringComparison.Ordinal)
            + Deletion("<text:p>block two</text:p>").Replace("\"d\"", "\"two\"", StringComparison.Ordinal);
        using var input = Source("<text:p>a<text:change text:change-id=\"d\"/>b</text:p><text:change text:change-id=\"one\"/><text:change text:change-id=\"two\"/>", definitions, null);
        await Inspect(input, history =>
        { Assert.Equal(new[] { "ab" }, history.AcceptedParagraphs); Assert.Equal(new[] { "afirst", "lastb", "block one", "block two" }, history.RejectedParagraphs); });
    }

    [Fact]
    public async Task ReusedDeletedBodiesPlanAllInlineSplitsWithoutSharingNativeIdentities()
    {
        using var input = Source("<text:p>left<text:change text:change-id=\"d\"/>middle<text:change text:change-id=\"d\"/>right</text:p>", Deletion("<text:p>first</text:p><text:p>last</text:p>"), null);
        await Inspect(input, history =>
        { Assert.Equal(new[] { "leftmiddleright" }, history.AcceptedParagraphs); Assert.Equal(new[] { "leftfirst", "lastmiddlefirst", "lastright" }, history.RejectedParagraphs); });
    }

    [Fact]
    public async Task RepeatedCellsReplayDeletionBodiesAndTheirParagraphMarkPlans()
    {
        using var input = Source("<table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-columns-repeated=\"2\"><text:p>left<text:change text:change-id=\"d\"/>right</text:p></table:table-cell></table:table-row></table:table>", Deletion("<text:p>first</text:p><text:p>last</text:p>"), null);
        await Inspect(input, history =>
        { Assert.Equal(Enumerable.Repeat("leftright", 4), history.AcceptedParagraphs); Assert.Equal(Enumerable.Range(0, 4).SelectMany(_ => new[] { "leftfirst", "lastright" }), history.RejectedParagraphs); });
    }

    [Fact]
    public async Task DeletionsInsideNotesPreserveTheLiveCallAndUntrackedCitation()
    {
        var note = TextDocumentNoteTests.Note("footnote", "1", "<text:p>a<text:change text:change-id=\"d\"/>c</text:p>", "");
        using var input = Source("<text:p>main" + note + "tail</text:p>", Deletion("<text:p>first</text:p><text:p>last</text:p>"), null);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var main = DocumentRevisionHistory.Read(path); Assert.Empty(main.Errors); Assert.Equal(new[] { "maintail" }, main.AcceptedParagraphs); Assert.Equal(main.AcceptedParagraphs, main.RejectedParagraphs);
            var history = DocumentRevisionHistory.Read(path, "word/footnotes.xml"); Assert.Empty(history.Errors);
            Assert.Equal(new[] { "", "", "ac" }, history.AcceptedParagraphs); Assert.Equal(new[] { "", "", "afirst", "lastc" }, history.RejectedParagraphs);
            Assert.Empty(Assert.Single(history.Atoms, a => a.Kind == "footnoteRef").Changes);
        });
    }

    [Fact]
    public async Task DeletedFieldsLinksUnicodeAndWhitespaceUseTheOrdinaryContentWriter()
    {
        var deleted = "<text:p>🧮<text:tab/><text:page-number>7</text:page-number><text:line-break/><text:a xlink:href=\"https://example.invalid/history\">世界</text:a><text:s/></text:p>";
        using var input = Source("<text:p>before<text:change text:change-id=\"d\"/>after</text:p>", Deletion(deleted), null);
        await Inspect(input, history =>
        {
            Assert.Equal(new[] { "beforeafter" }, history.AcceptedParagraphs); Assert.Equal(new[] { "before🧮\t7\n世界 after" }, history.RejectedParagraphs);
            foreach (var kind in new[] { "field-begin", "field-separate", "field-end" })
            { Assert.Equal("del", Assert.Single(Assert.Single(history.Atoms, a => a.Kind == kind).Changes).Kind); }
        });
    }

    [Fact]
    public async Task DeletedPicturesKeepEncodedBytesAndInactiveDrawingMembership()
    {
        var deleted = "<text:p>old" + TextDocumentImageTests.Frame("svg:width=\"30pt\" svg:height=\"18pt\"") + "</text:p>";
        var body = Content("<text:p>before<text:change text:change-id=\"d\"/>after</text:p>", Deletion(deleted), null);
        using var input = TextDocumentImageTests.ImagePackage(body, TextDocumentImageTests.InlineStyle, "", TextDocumentImageTests.Png, "image/png");
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(new[] { "beforeafter" }, history.AcceptedParagraphs); Assert.Equal(new[] { "beforeoldafter" }, history.RejectedParagraphs);
            Assert.Equal("del", Assert.Single(Assert.Single(history.Atoms, a => a.Kind == "drawing").Changes).Kind);
            var pictures = DocumentPictures.Read(path); Assert.Empty(pictures.Errors); Assert.Equal(System.Convert.ToHexString(SHA256.HashData(TextDocumentImageTests.Png)), Assert.Single(pictures.Placements).Sha256);
        });
    }

    [Fact]
    public async Task OmittingMixedHistoryDoesNotDeleteAnyCurrentParagraphBreak()
    {
        var definitions = Deletion("<text:p>old first</text:p><text:p>old last</text:p>") + Definition("i", "Ada", "2026-11-16T13:00:00Z");
        var body = "<text:p>before" + Start("i") + "new<text:change text:change-id=\"d\"/>" + End("i") + "after</text:p><text:p>tail</text:p>";
        using var input = Source(body, definitions, null); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        { var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(new[] { "beforenewafter", "tail" }, history.AcceptedParagraphs); });
        Assert.NotEmpty(sink.Diagnostics);
    }

    internal static string Deletion(string body)
        => Definition("d", "Zoë 🧮", "2026-11-16T12:34:56+02:30").Replace("text:insertion", "text:deletion", StringComparison.Ordinal).Replace("</text:deletion>", body + "</text:deletion>", StringComparison.Ordinal);

    private static async Task Inspect(MemoryStream input, Action<RevisionHistory> inspect)
        => await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); inspect(history); });
}

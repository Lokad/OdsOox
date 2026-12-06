using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.DocumentDeletionTests;
using static Lokad.OdsOox.Tests.DocumentInsertionTests;
using static Lokad.OdsOox.Tests.DocumentInsertionBoundaryTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentDeletionBoundaryTests
{
    [Theory]
    [InlineData("range-mark")] [InlineData("missing-creator")] [InlineData("duplicate-creator")]
    [InlineData("bad-date")] [InlineData("duplicate-attribution")] [InlineData("nested-creator")]
    [InlineData("multiple-kinds")] [InlineData("raw-block-text")] [InlineData("undeclared-mark")]
    public async Task MalformedKnownDeletionDataFailsUnderBothPolicies(string mutation)
    {
        var definition = Deletion("<text:p>old</text:p>"); var body = "<text:p>before<text:change text:change-id=\"d\"/>after</text:p>";
        switch (mutation)
        {
            case "range-mark": body = "<text:p>before" + Start("d") + "after" + End("d") + "</text:p>"; break;
            case "missing-creator": definition = definition.Replace("<dc:creator>Zoë 🧮</dc:creator>", "", StringComparison.Ordinal); break;
            case "duplicate-creator": definition = definition.Replace("</dc:creator>", "</dc:creator><dc:creator>Other</dc:creator>", StringComparison.Ordinal); break;
            case "bad-date": definition = definition.Replace("2026-11-16", "2026-02-30", StringComparison.Ordinal); break;
            case "nested-creator": definition = definition.Replace("Zoë 🧮", "<text:span>name</text:span>", StringComparison.Ordinal); break;
            case "duplicate-attribution": definition = definition.Replace("</office:change-info>", "</office:change-info><office:change-info/>", StringComparison.Ordinal); break;
            case "multiple-kinds": definition = definition.Replace("</text:changed-region>", "<text:insertion/></text:changed-region>", StringComparison.Ordinal); break;
            case "raw-block-text": definition = definition.Replace("<text:p>old</text:p>", "raw deleted text", StringComparison.Ordinal); break;
            case "undeclared-mark": body = body.Replace("\"d\"", "\"missing\"", StringComparison.Ordinal); break;
        }
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(body, definition, null); var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("content.xml", error.Diagnostic.Part);
        }
    }

    [Theory]
    [InlineData("table")] [InlineData("nested-bookmark")] [InlineData("reused-bookmark")]
    [InlineData("crossing-bookmark")] [InlineData("group-crossing-bookmark")] [InlineData("note")] [InlineData("nested-history")]
    public async Task UnmappedDeletedStructureAndBindingsRequireExplicitLoss(string kind)
    {
        var deleted = kind switch
        {
            "table" => "<table:table><table:table-column/><table:table-row><table:table-cell><text:p>old</text:p></table:table-cell></table:table-row></table:table>",
            "nested-bookmark" => "<text:p><text:span><text:bookmark text:name='old-target'/>old</text:span></text:p>",
            "reused-bookmark" => "<text:p>old<text:bookmark text:name='old-target'/></text:p>",
            "crossing-bookmark" => "<text:p>old<text:bookmark-start text:name='old-target'/>text</text:p>",
            "group-crossing-bookmark" => "<text:p>old<text:bookmark text:name='inside'/><text:bookmark-start text:name='old-target'/>text</text:p>",
            "note" => "<text:p>old" + TextDocumentNoteTests.Note("footnote", "1", "<text:p>old note</text:p>", "") + "</text:p>",
            _ => "<text:p>old" + Start("d") + End("d") + "</text:p>"
        };
        const string change = "<text:change text:change-id='d'/>";
        var suffix = kind switch { "reused-bookmark" => change, "crossing-bookmark" or "group-crossing-bookmark" => "<text:bookmark-end text:name='old-target'/>", _ => "" };
        var active = "<text:p>before" + change + "after" + suffix + "</text:p>";
        using var strict = Source(active, Deletion(deleted), null);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        using var lossy = Source(active, Deletion(deleted), null); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(new[] { "beforeafter" }, history.AcceptedParagraphs);
            if (kind.EndsWith("-bookmark", StringComparison.Ordinal))
            {
                using var zip = ZipFile.OpenRead(path);
                var doc = Read(zip, "word/document.xml");
                Assert.Empty(doc.Descendants(W + "bookmarkStart"));
                Assert.Empty(doc.Descendants(W + "bookmarkEnd"));
            }
        });
        Assert.NotEmpty(sink.Diagnostics);
    }

    private const string StyledDeletionStyles = """
        <office:styles>
        <style:style style:name="First" style:family="paragraph">
          <style:paragraph-properties fo:text-align="end" fo:margin-left="1cm" fo:margin-top="0.5cm"/>
        </style:style>
        <style:style style:name="Inner" style:family="paragraph">
          <style:paragraph-properties fo:text-align="center" fo:margin-left="2cm" fo:margin-top="1cm"/>
        </style:style>
        <style:style style:name="Survivor" style:family="paragraph">
          <style:paragraph-properties fo:text-align="start" fo:margin-left="3cm" fo:margin-top="2cm"/>
        </style:style>
        </office:styles>
        """;
    private const string StyledDeletionBody = """
        <text:p text:style-name="First">First historical paragraph.</text:p><text:p text:style-name="Inner">Inner historical paragraph.</text:p><text:p text:style-name="Survivor"/>
        """;
    private const string StyledSurvivor = """
        <text:p text:style-name="Survivor"><text:change text:change-id="d"/>Survivor.</text:p>
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACompleteInnerDeletedParagraphRetainsItsOwnStyleAndReviewGeometry(bool expandedJoin)
    {
        var deleted = expandedJoin ? StyledDeletionBody.Replace("""Survivor"/>""", """Survivor"></text:p>""", StringComparison.Ordinal)
            : StyledDeletionBody;
        using var input = Package(Content(StyledSurvivor, Deletion(deleted), null), "", StyledDeletionStyles);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(["Survivor."], history.AcceptedParagraphs);
            Assert.Equal(["First historical paragraph.", "Inner historical paragraph.", "Survivor."], history.RejectedParagraphs);
            using var zip = ZipFile.OpenRead(path);
            var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(3, paragraphs.Length);
            var styleIds = paragraphs.Select(p => p.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val")?.Value).ToArray();
            Assert.NotNull(styleIds[0]);
            Assert.NotNull(styleIds[1]);
            Assert.Equal(styleIds[0], styleIds[2]);
            Assert.NotEqual(styleIds[0], styleIds[1]);
            var style = Assert.Single(Read(zip, "word/styles.xml").Descendants(W + "style"), p => p.Attribute(W + "styleId")?.Value == styleIds[1]);
            var properties = Assert.IsType<System.Xml.Linq.XElement>(style.Element(W + "pPr"));
            Assert.Equal("center", properties.Element(W + "jc")?.Attribute(W + "val")?.Value);
            Assert.Equal("1134", properties.Element(W + "ind")?.Attribute(W + "left")?.Value
                ?? properties.Element(W + "ind")?.Attribute(W + "start")?.Value);
            Assert.Equal("567", properties.Element(W + "spacing")?.Attribute(W + "before")?.Value);
            var marks = paragraphs.Take(2).Select(p => Assert.Single(p.Element(W + "pPr")!.Descendants(W + "del")));
            var runs = paragraphs.Take(2).Select(p => Assert.Single(p.Elements(W + "del")));
            var revisions = marks.Concat(runs).ToArray();
            Assert.Equal(4, revisions.Select(p => p.Attribute(W + "id")?.Value).Distinct().Count());
            Assert.All(revisions, p => Assert.Equal("Zoë 🧮", p.Attribute(W + "author")?.Value));
        });
    }

    [Fact]
    public async Task ACompleteInnerDeletedParagraphKeepsItsTrailingIndentOnItsNamedStyle()
    {
        using var source = Package(Content(StyledSurvivor, Deletion(StyledDeletionBody), null), "", TrailingIndentStyles(""));
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(["Survivor."], history.AcceptedParagraphs);
            Assert.Equal(["First historical paragraph.", "Inner historical paragraph.", "Survivor."], history.RejectedParagraphs);
            using var zip = ZipFile.OpenRead(path);
            var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(3, paragraphs.Length);
            var properties = paragraphs[1].Element(W + "pPr")!;
            var styleId = properties.Element(W + "pStyle")?.Attribute(W + "val")?.Value;
            var style = Assert.Single(Read(zip, "word/styles.xml").Descendants(W + "style"), p => p.Attribute(W + "styleId")?.Value == styleId);
            Assert.Equal("Inner", style.Element(W + "name")?.Attribute(W + "val")?.Value);
            var indent = style.Element(W + "pPr")?.Element(W + "ind");
            Assert.Equal("1440", indent?.Attribute(W + "right")?.Value ?? indent?.Attribute(W + "end")?.Value);
            Assert.Null(properties.Element(W + "ind"));
        });
    }

    [Fact]
    public async Task ThreeDeletedParagraphsKeepBothNamedTrailingIndents()
    {
        var deleted = AddSecondInterior(StyledDeletionBody);
        using var source = Package(Content(StyledSurvivor, Deletion(deleted), null), "", TwoTrailingIndentStyles(""));
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(["Survivor."], history.AcceptedParagraphs);
            Assert.Equal(["First historical paragraph.", "Inner historical paragraph.", "Another inner paragraph.", "Survivor."],
                history.RejectedParagraphs);
            using var zip = ZipFile.OpenRead(path);
            var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(4, paragraphs.Length);
            var styles = Read(zip, "word/styles.xml");
            var inner = paragraphs.Skip(1).Take(2).Select(paragraph => paragraph.Element(W + "pPr")!).ToArray();
            Assert.All(inner, properties => Assert.Null(properties.Element(W + "ind")));
            var applied = inner.Select(properties => properties.Element(W + "pStyle")?.Attribute(W + "val")?.Value).ToArray();
            Assert.NotEqual(applied[0], applied[1]);
            var indents = applied.Select(id => Assert.Single(styles.Descendants(W + "style"), p => p.Attribute(W + "styleId")?.Value == id))
                .Select(style => style.Element(W + "pPr")?.Element(W + "ind"));
            Assert.Equal(["1440", "720"], indents.Select(indent => indent?.Attribute(W + "right")?.Value ?? indent?.Attribute(W + "end")?.Value));
        });
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(16, true)]
    public async Task LongPlainDeletionFollowsNamedTrailingIndentsIncludingRepeatedStyles(int repeats, bool expandedJoin)
    {
        var deleted = LongStyledDeletion(Enumerable.Repeat(
            """<text:p text:style-name="Survivor">Same style.</text:p><text:p text:style-name="Inner">Repeated style.</text:p>""", repeats), expandedJoin);
        using var source = Package(Content(StyledSurvivor, Deletion(deleted), null), "", TwoTrailingIndentStyles(""));
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(["Survivor."], history.AcceptedParagraphs);
            Assert.Equal(new[] { "First historical paragraph.", "Inner historical paragraph.", "Another inner paragraph.", "Third inner paragraph." }
                .Concat(Enumerable.Range(0, repeats).SelectMany(_ => new[] { "Same style.", "Repeated style." }))
                .Append("Survivor."), history.RejectedParagraphs);
            using var zip = ZipFile.OpenRead(path);
            var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(5 + repeats * 2, paragraphs.Length);
            var styles = Read(zip, "word/styles.xml").Descendants(W + "style").ToDictionary(
                style => style.Attribute(W + "styleId")!.Value, style => style.Element(W + "name")!.Attribute(W + "val")!.Value);
            var names = paragraphs.Select(paragraph => styles[paragraph.Element(W + "pPr")!.Element(W + "pStyle")!.Attribute(W + "val")!.Value]);
            Assert.Equal(new[] { "Survivor", "Inner", "AnotherInner", "Inner" }
                .Concat(Enumerable.Range(0, repeats).SelectMany(_ => new[] { "Survivor", "Inner" })).Append("Survivor"), names);
            Assert.All(paragraphs.Select((paragraph, index) => (paragraph, index)).Where(x => x.index is 1 or 2 or 3
                || x.index >= 5 && x.index < paragraphs.Length - 1 && x.index % 2 == 1),
                x => Assert.Null(x.paragraph.Element(W + "pPr")?.Element(W + "ind")));
        });
    }

    private const string NamedSideIndentStyles = """
        <office:styles>
        <style:style style:name="Survivor" style:family="paragraph">
            <style:paragraph-properties fo:margin-left="0in" fo:margin-right="0in"/>
        </style:style>
        <style:style style:name="Inner" style:family="paragraph">
            <style:paragraph-properties fo:margin-left="0.5in" fo:margin-right="0in"/>
        </style:style>
        <style:style style:name="AnotherInner" style:family="paragraph">
            <style:paragraph-properties fo:margin-left="0.25in" fo:margin-right="0.75in"/>
        </style:style>
        </office:styles>
        """;

    [Fact]
    public async Task LongPlainDeletionBindsLeadingAndPairedInsetsToTheirNamedStyles()
    {
        using var source = Package(Content(StyledSurvivor, Deletion(LongStyledDeletion([], false)), null), "", NamedSideIndentStyles);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(["Survivor."], history.AcceptedParagraphs);
            Assert.Equal(["First historical paragraph.", "Inner historical paragraph.", "Another inner paragraph.", "Third inner paragraph.", "Survivor."],
                history.RejectedParagraphs);
            using var zip = ZipFile.OpenRead(path);
            var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(5, paragraphs.Length);
            var inner = paragraphs.Skip(1).Take(3).Select(paragraph => paragraph.Element(W + "pPr")!).ToArray();
            Assert.All(inner, properties => Assert.Null(properties.Element(W + "ind")));
            var styles = Read(zip, "word/styles.xml");
            var bindings = inner.Select(properties => properties.Element(W + "pStyle")?.Attribute(W + "val")?.Value)
                .Select(id => Assert.Single(styles.Descendants(W + "style"), p => p.Attribute(W + "styleId")?.Value == id)).ToArray();
            Assert.Equal(["Inner", "AnotherInner", "Inner"],
                bindings.Select(p => p.Element(W + "name")?.Attribute(W + "val")?.Value));
            var insets = bindings.Select(style => style.Element(W + "pPr")?.Element(W + "ind")).ToArray();
            Assert.Equal(["720", "360", "720"], insets.Select(indent =>
                indent?.Attribute(W + "left")?.Value ?? indent?.Attribute(W + "start")?.Value));
            Assert.Equal("1080", insets[1]?.Attribute(W + "right")?.Value ?? insets[1]?.Attribute(W + "end")?.Value);
        });
    }

    private static string LongStyledDeletion(IEnumerable<string> extra, bool expandedJoin)
        => AddSecondInterior(StyledDeletionBody).Replace("style-name=\"First\"", "style-name=\"Survivor\"", StringComparison.Ordinal)
            .Replace("""<text:p text:style-name="Survivor"/>""", """<text:p text:style-name="Inner">Third inner paragraph.</text:p>"""
                + string.Concat(extra) + (expandedJoin ? """<text:p text:style-name="Survivor"></text:p>""" : """<text:p text:style-name="Survivor"/>"""),
                StringComparison.Ordinal);

    private static string AddSecondInterior(string deleted)
        => deleted.Replace("""<text:p text:style-name="Survivor"/>""",
            """<text:p text:style-name="AnotherInner">Another inner paragraph.</text:p><text:p text:style-name="Survivor"/>""",
            StringComparison.Ordinal);

    private static string TwoTrailingIndentStyles(string secondExtra)
        => TrailingIndentStyles("").Replace("</office:styles>",
            """
            <style:style style:name="AnotherInner" style:family="paragraph">
                <style:paragraph-properties fo:text-align="start" fo:margin-left="3cm" fo:margin-top="2cm" fo:margin-right="0.5in"
            """ + secondExtra + "/></style:style></office:styles>", StringComparison.Ordinal);

    private static string TrailingIndentStyles(string other)
        => StyledDeletionStyles.Replace("""fo:text-align="center" fo:margin-left="2cm" fo:margin-top="1cm"/>""",
            "fo:text-align=\"start\" fo:margin-left=\"3cm\" fo:margin-top=\"2cm\" fo:margin-right=\"1in\"" + other + "/>",
            StringComparison.Ordinal);

    [Theory]
    [InlineData("partial-start")]
    [InlineData("nonempty-join")]
    [InlineData("reused-change")]
    [InlineData("different-run-format")]
    [InlineData("trailing-indent-with-bottom-margin")]
    [InlineData("second-interior-with-bottom-margin")]
    [InlineData("four-deleted-paragraphs")]
    [InlineData("long-deletion-with-mixed-layout")]
    [InlineData("long-deletion-with-negative-leading-indent")]
    public async Task UnqualifiedInnerParagraphStylesRetainTheLossDiagnostic(string boundary)
    {
        var current = StyledSurvivor;
        var historical = StyledDeletionBody;
        var styles = StyledDeletionStyles;
        switch (boundary)
        {
            case "partial-start": current = current.Replace("><text:change", ">Live prefix <text:change", StringComparison.Ordinal); break;
            case "nonempty-join": historical = historical.Replace("""Survivor"/>""", """Survivor">Partial survivor.</text:p>""", StringComparison.Ordinal); break;
            case "reused-change": current += current; break;
            case "trailing-indent-with-bottom-margin":
                styles = TrailingIndentStyles(" fo:margin-bottom=\"0.05in\"");
                break;
            case "second-interior-with-bottom-margin":
                historical = AddSecondInterior(historical);
                styles = TwoTrailingIndentStyles(" fo:margin-bottom=\"0.05in\"");
                break;
            case "four-deleted-paragraphs":
                historical = AddSecondInterior(historical).Replace("""<text:p text:style-name="Survivor"/>""",
                    """<text:p text:style-name="Survivor">One more deleted paragraph.</text:p><text:p text:style-name="Survivor"/>""",
                    StringComparison.Ordinal);
                styles = TwoTrailingIndentStyles("");
                break;
            case "long-deletion-with-mixed-layout":
                historical = LongStyledDeletion([], false);
                styles = TwoTrailingIndentStyles(" fo:margin-bottom=\"0.05in\"");
                break;
            case "long-deletion-with-negative-leading-indent":
                historical = LongStyledDeletion([], false);
                styles = NamedSideIndentStyles.Replace("""fo:margin-left="0.25in" """, """fo:margin-left="-0.25in" """, StringComparison.Ordinal);
                break;
            case "different-run-format":
                styles = styles.Replace("""fo:margin-top="1cm"/>""", """fo:margin-top="1cm"/><style:text-properties fo:font-weight="bold"/>""", StringComparison.Ordinal);
                break;
        }
        var body = Content(current, Deletion(historical), null);
        const string expected = "Historical paragraph formatting across this deletion has no qualified revision mapping";
        using var strict = Package(body, "", styles);
        var strictError = await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Contains(expected, strictError.Diagnostic.Message, StringComparison.Ordinal);
        using var lossy = Package(body, "", styles);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Contains("Inner historical paragraph.", history.RejectedParagraphs);
        });
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public async Task DifferentHistoricalParagraphFormatsRequireLossWithoutChangingCurrentText()
    {
        const string styles = "<style:style style:name=\"Old\" style:family=\"paragraph\"><style:paragraph-properties fo:text-align=\"center\"/></style:style>";
        var body = Content("<text:p>left<text:change text:change-id=\"d\"/>right</text:p>", Deletion("<text:p>first</text:p><text:p text:style-name=\"Old\">last</text:p>"), null);
        using var strict = TextDocumentConversionTests.Package(body, styles, "");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        using var lossy = TextDocumentConversionTests.Package(body, styles, ""); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        { var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(new[] { "leftright" }, history.AcceptedParagraphs); Assert.Equal(new[] { "leftfirst", "lastright" }, history.RejectedParagraphs); });
        Assert.NotEmpty(sink.Diagnostics);
    }
}

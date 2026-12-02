using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.DocumentDeletionTests;
using static Lokad.OdsOox.Tests.DocumentInsertionTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentListDeletionTests
{
    private const string Point = "<text:change text:change-id=\"d\"/>";
    private const string Paragraph = "<text:p text:style-name=\"P\">";
    private const string Styles = """
        <text:list-style style:name="N">
          <text:list-level-style-number text:level="1" style:num-format="1" text:start-value="4" style:num-suffix="."/>
        </text:list-style>
        <text:list-style style:name="M">
          <text:list-level-style-number text:level="1" style:num-format="1" text:start-value="30" style:num-suffix="."/>
        </text:list-style>
        <style:style style:name="P" style:family="paragraph">
          <style:paragraph-properties fo:margin-top="12pt"/>
        </style:style>
        """;

    [Fact]
    public async Task MiddleNumberedDeletionKeepsTheOriginalNumberingAndSeparateParagraphHistory()
    {
        using var source = Input();
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var list = Read(zip, "word/numbering.xml");
            Assert.Equal(new string?[] { null, "4.", "5.", "6.", null }, DocumentNumbering.Labels(document, list));
            var paragraphs = document.Descendants(W + "p").ToArray();
            Assert.Single(paragraphs.Select(item => (string?)item.Descendants(W + "numId").SingleOrDefault()?.Attribute(W + "val"))
                .OfType<string>().Distinct());
            var historical = paragraphs[2];
            Assert.Equal(paragraphs[3].Descendants(W + "pStyle").Single().Attribute(W + "val")?.Value,
                historical.Descendants(W + "pStyle").Single().Attribute(W + "val")?.Value);
            var mark = historical.Element(W + "pPr")?.Element(W + "rPr")?.Element(W + "del");
            Assert.NotNull(mark);
            var text = historical.Element(W + "del");
            Assert.NotNull(text);
            Assert.Equal("Removed middle", Assert.Single(text.Descendants(W + "delText")).Value);
            Assert.NotEqual(mark.Attribute(W + "id")?.Value, text.Attribute(W + "id")?.Value);
            Assert.Equal("Zo\u00EB \U0001F9EE", mark.Attribute(W + "author")?.Value);
            Assert.Equal(mark.Attribute(W + "author")?.Value, text.Attribute(W + "author")?.Value);
            Assert.Equal("2026-11-16T12:34:56+02:30", text.Attribute(W + "date")?.Value);
            Assert.Equal(mark.Attribute(W + "date")?.Value, text.Attribute(W + "date")?.Value);

            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(["Lead", "First item", "Last item", "Tail"], history.AcceptedParagraphs);
            Assert.Equal(["Lead", "First item", "Removed middle", "Last item", "Tail"], history.RejectedParagraphs);
        });
    }

    [Theory]
    [InlineData("history-restart")]
    [InlineData("history-restart-multiple")]
    [InlineData("history-restart-explicit-edge")]
    public async Task HistoricalRestartKeepsEditableNumberingWithSeparateReview(string variant)
    {
        using var strict = Input(variant);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(
            strict, UnsupportedContentHandling.Strict, strictSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("separate review decision", Assert.Single(strictSink.Diagnostics).Message, StringComparison.Ordinal);

        using var lossy = Input(variant);
        var lossySink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentInsertionBoundaryTests.Convert(lossy, UnsupportedContentHandling.AllowLossy, lossySink);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(lossySink.Diagnostics).Message);
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var list = Read(zip, "word/numbering.xml");
            var paragraphs = document.Descendants(W + "p").ToArray();
            var deleted = paragraphs[2];
            Assert.Equal("Removed middle", Assert.Single(deleted.Descendants(W + "delText")).Value);
            var deletion = Assert.Single(deleted.Descendants(W + "rPr").Elements(W + "del"));
            var historicalId = NumberingId(deleted.Element(W + "pPr"));
            var histories = paragraphs.Select(p => p.Element(W + "pPr")).OfType<XElement>().Where(p => p.Element(W + "pPrChange") is not null).ToArray();
            Assert.Equal(variant == "history-restart" ? 1 : 3, histories.Length);
            var currentId = NumberingId(paragraphs[1].Element(W + "pPr"));
            Assert.NotEqual(currentId, historicalId);
            var currentAbstract = AbstractId(currentId);
            var historicalAbstract = AbstractId(historicalId);
            if (variant == "history-restart-explicit-edge")
            {
                Assert.NotEqual(currentAbstract, historicalAbstract);
                var ordinary = new XElement(Assert.Single(list.Descendants(W + "abstractNum"),
                    node => (string?)node.Attribute(W + "abstractNumId") == currentAbstract));
                ordinary.SetAttributeValue(W + "abstractNumId", historicalAbstract);
                var historical = Assert.Single(list.Descendants(W + "abstractNum"),
                    node => (string?)node.Attribute(W + "abstractNumId") == historicalAbstract);
                Assert.True(XNode.DeepEquals(ordinary, historical));
            }
            else { Assert.Equal(currentAbstract, historicalAbstract); }
            foreach (var properties in histories)
            {
                var history = Assert.IsType<XElement>(properties.Elements().Last());
                Assert.Equal(W + "pPrChange", history.Name);
                Assert.Equal(deletion.Attribute(W + "author")?.Value, history.Attribute(W + "author")?.Value);
                Assert.Equal(deletion.Attribute(W + "date")?.Value, history.Attribute(W + "date")?.Value);
                Assert.Equal(currentId, NumberingId(properties));
                var prior = Assert.Single(history.Elements(W + "pPr"));
                Assert.Equal(historicalId, NumberingId(prior));
                var currentBase = new XElement(properties);
                currentBase.Element(W + "pPrChange")?.Remove();
                Assert.IsType<XAttribute>(currentBase.Element(W + "numPr")?.Element(W + "numId")?.Attribute(W + "val")).Value = historicalId;
                Assert.True(XNode.DeepEquals(currentBase, prior));
            }
            Assert.Equal(variant switch
            {
                "history-restart-multiple" => new string?[] { null, "4.", "5.", "6.", "7.", "20.", "21.", null, "30.", "31.", null },
                "history-restart-explicit-edge" => [null, "4.", "5.", null, "30.", "31.", null, "6.", "7.", null],
                _ => [null, "4.", "5.", null],
            }, DocumentNumbering.Labels(Project(document, reject: false), list));
            Assert.Equal(variant switch
            {
                "history-restart-multiple" => new string?[] { null, "4.", "9.", "10.", "11.", "12.", "20.", "21.", null, "30.", "31.", null },
                "history-restart-explicit-edge" => [null, "4.", "9.", "10.", null, "30.", "31.", null, "11.", "12.", null],
                _ => [null, "4.", "9.", "10.", null],
            }, DocumentNumbering.Labels(Project(document, reject: true), list));
            var revisionIds = document.Descendants().Where(node => node.Name == W + "del" || node.Name == W + "pPrChange")
                .Select(mark => mark.Attribute(W + "id")?.Value).ToArray();
            Assert.Equal(revisionIds.Length, revisionIds.Distinct().Count());

            string AbstractId(string id) => Assert.IsType<XAttribute>(list.Descendants(W + "num")
                .Single(num => (string?)num.Attribute(W + "numId") == id)
                .Element(W + "abstractNumId")?.Attribute(W + "val")).Value;
        });
    }

    [Fact]
    public async Task ExplicitHistoricalContinuationResolvesSharedLabelFormattingOnce()
    {
        using var source = Input("history-restart-explicit-edge", lowercaseLabel: true);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        _ = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("Lowercase display", StringComparison.Ordinal));
        Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("separate review decision", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RemovingTheExplicitEdgeKeepsTheLaterListIndependentInBothProjections()
    {
        using var source = Input("history-restart-without-edge");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("separate review decision", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            var list = Read(zip, "word/numbering.xml");
            Assert.Single(document.Descendants(W + "pPrChange"));
            Assert.Equal(new string?[] { null, "4.", "5.", null, "30.", "31.", null, "4.", "5.", null },
                DocumentNumbering.Labels(Project(document, reject: false), list));
            Assert.Equal(new string?[] { null, "4.", "9.", "10.", null, "30.", "31.", null, "4.", "5.", null },
                DocumentNumbering.Labels(Project(document, reject: true), list));
        });
    }

    [Theory]
    [InlineData("history-restart-complex-tail")]
    [InlineData("history-restart-continued")]
    [InlineData("history-restart-overflow")]
    [InlineData("history-restart-equivalent-boundary")]
    [InlineData("history-restart-edge-complex")]
    [InlineData("history-restart-edge-other-style")]
    [InlineData("history-restart-edge-reset")]
    [InlineData("history-restart-edge-fan-out")]
    [InlineData("history-restart-edge-chain")]
    public async Task UnqualifiedHistoricalRestartStillKeepsEditableDeletedText(string variant)
    {
        using var lossy = Input(variant);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentInsertionBoundaryTests.Convert(lossy, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("surrounding list's numbering", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var document = Read(zip, "word/document.xml");
            Assert.Empty(document.Descendants(W + "pPrChange"));
            Assert.Equal("Removed middle", Assert.Single(document.Descendants(W + "delText")).Value);
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Contains("Removed middle", history.RejectedParagraphs);
        });
    }

    private static string NumberingId(XElement? properties)
        => Assert.IsType<XAttribute>(properties?.Element(W + "numPr")?.Element(W + "numId")?.Attribute(W + "val")).Value;

    private static XDocument Project(XDocument original, bool reject)
    {
        var document = new XDocument(original);
        foreach (var paragraph in document.Descendants(W + "p").ToArray())
        {
            var properties = paragraph.Element(W + "pPr");
            if (properties?.Element(W + "rPr")?.Element(W + "del") is { } mark)
            {
                if (!reject) { paragraph.Remove(); continue; }
                mark.Remove();
                var deletion = Assert.IsType<XElement>(paragraph.Element(W + "del"));
                foreach (var text in deletion.Descendants(W + "delText")) { text.Name = W + "t"; }
                deletion.ReplaceWith(deletion.Elements().ToArray());
            }
            if (properties?.Element(W + "pPrChange") is { } history)
            {
                if (reject) { properties.ReplaceWith(history.Elements().Single()); }
                else { history.Remove(); }
            }
        }
        return document;
    }

    [Theory]
    [InlineData("live-restart")]
    [InlineData("history-and-live-restart")]
    [InlineData("history-restart-complex")]
    [InlineData("history-restart-outside-bound")]
    [InlineData("sentinel-restart")]
    [InlineData("different-list")]
    [InlineData("different-paragraph")]
    [InlineData("complex-history")]
    [InlineData("complex-live")]
    [InlineData("nonleading")]
    [InlineData("leading-item")]
    [InlineData("reused-point")]
    public async Task UnqualifiedNumberedDeletionsRetainCurrentContentAndDiagnoseHistoryLoss(string variant)
    {
        using var strict = Input(variant);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(strict, UnsupportedContentHandling.Strict, strictSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("deleted block structure", error.Diagnostic.Message, StringComparison.Ordinal);

        using var lossy = Input(variant);
        var lossySink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentInsertionBoundaryTests.Convert(lossy, UnsupportedContentHandling.AllowLossy, lossySink);
        Assert.Contains(lossySink.Diagnostics, diagnostic => diagnostic.Message.Contains("deleted block structure", StringComparison.Ordinal));
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            var history = DocumentRevisionHistory.Read(path);
            var retained = variant switch { "nonleading" => "Prefix Last item", "leading-item" => "Last item", _ => "Last item" };
            Assert.Equal(variant == "leading-item" ? ["Lead", retained, "Tail"] : ["Lead", "First item", retained, "Tail"], history.AcceptedParagraphs);
            Assert.Equal(history.AcceptedParagraphs, history.RejectedParagraphs);
            Assert.DoesNotContain(history.Atoms, atom => atom.Changes.Count != 0);
            if (variant is "live-restart" or "history-and-live-restart")
            { Assert.Equal(new string?[] { null, "4.", "9.", null }, DocumentNumbering.Labels(path)); }
        });
    }

    [Fact]
    public async Task AnotherPointCannotUseTheNumberedItemsNativeHistory()
    {
        using var source = Input("unqualified-block-point");
        using var strict = Input("unqualified-block-point");
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(strict, UnsupportedContentHandling.Strict, strictSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("deleted block structure", error.Diagnostic.Message, StringComparison.Ordinal);

        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("deleted block structure", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            var history = DocumentRevisionHistory.Read(path);
            Assert.Empty(history.Errors);
            Assert.Equal(["Lead", "First item", "Last item", "Tail"], history.AcceptedParagraphs);
            Assert.Equal(["Lead", "First item", "Removed middle", "Last item", "Tail"], history.RejectedParagraphs);
        });
    }

    [Fact]
    public async Task NumberedDeletionPlanningAndReplayRefundMemoryOnFailure()
    {
        using var input = Input();
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), Convert, 32 * 1024 * 1024);
    }

    private static MemoryStream Input(string? variant = null, bool lowercaseLabel = false)
    {
        var oldText = variant is "complex-history" or "history-restart-complex" ? "Removed <text:span>middle</text:span>" : "Removed middle";
        var oldStyle = variant == "different-paragraph" ? "<text:p>" : Paragraph;
        var sentinel = variant == "different-paragraph" ? "<text:p/>" : "<text:p text:style-name=\"P\"/>";
        var restoredList = variant == "different-list" ? "Other" : "N";
        var historicalItem = variant switch
        {
            "history-restart-overflow" => "<text:list-item text:start-value=\"2147483647\">",
            _ when variant?.StartsWith("history-restart", StringComparison.Ordinal) == true && variant != "history-restart-outside-bound"
                || variant == "history-and-live-restart" => "<text:list-item text:start-value=\"9\">",
            "history-restart-outside-bound" => "<text:list-item text:start-value=\"2147483648\">",
            _ => "<text:list-item>"
        };
        var joinItem = variant == "sentinel-restart" ? "<text:list-item text:start-value=\"9\">" : "<text:list-item>";
        var deleted = $"<text:list text:style-name=\"{restoredList}\">"
            + historicalItem + oldStyle + oldText + "</text:p></text:list-item>" + joinItem + sentinel + "</text:list-item></text:list>";
        var lastText = variant switch
        {
            "nonleading" => "Prefix " + Point + "Last item",
            "reused-point" => Point + "Last item" + Point,
            "complex-live" => Point + "<text:span>Last item</text:span>",
            _ => Point + "Last item"
        };
        var first = variant == "leading-item" ? "" : "<text:list-item>" + Paragraph + "First item</text:p></text:list-item>";
        var last = variant is "live-restart" or "history-and-live-restart" ? "<text:list-item text:start-value=\"9\">" : "<text:list-item>";
        var tail = (variant == "unqualified-block-point" ? Point : "") + "<text:p>Tail</text:p>";
        var suffix = variant switch
        {
            "history-restart-multiple" => Item("Second survivor") + Item("Third survivor") + Item("Later restart", 20) + Item("After later restart"),
            "history-restart-complex-tail" => Item("<text:span>Second survivor</text:span>"),
            "history-restart-equivalent-boundary" => Item("Later restart", 6),
            _ => "",
        };
        var following = variant switch
        {
            "history-restart-multiple" => "<text:p>Unrelated list follows</text:p><text:list text:style-name=\"M\" text:continue-list=\"initialList\">"
                + Item("Unrelated first", 30) + Item("Unrelated second") + "</text:list>",
            "history-restart-continued" => "<text:list text:style-name=\"N\" text:continue-numbering=\"true\">" + Item("Continued") + "</text:list>",
            _ => "",
        };
        var edgeScenario = variant is "history-restart-explicit-edge" or "history-restart-without-edge"
            || variant?.StartsWith("history-restart-edge-", StringComparison.Ordinal) == true;
        if (edgeScenario)
        {
            var linkedStyle = variant == "history-restart-edge-other-style" ? "M" : "N";
            var edge = variant == "history-restart-without-edge" ? "" : " text:continue-list=\"initialList\"";
            var second = variant switch
            {
                "history-restart-edge-complex" => Item("<text:span>Second survivor</text:span>"),
                "history-restart-edge-reset" => Item("Second survivor", 12),
                _ => Item("Second survivor"),
            };
            following = "<text:p>Unrelated list follows</text:p><text:list text:style-name=\"M\">"
                + Item("Unrelated first", 30) + Item("Unrelated second") + "</text:list>"
                + "<text:p>Continuation follows</text:p>"
                + $"<text:list text:style-name=\"{linkedStyle}\" xml:id=\"linkedList\"{edge}>"
                + second + Item("Third survivor") + "</text:list>";
            if (variant is "history-restart-edge-fan-out" or "history-restart-edge-chain")
            {
                var target = variant == "history-restart-edge-fan-out" ? "initialList" : "linkedList";
                following += $"<text:list text:style-name=\"N\" text:continue-list=\"{target}\">"
                    + Item("Additional survivor") + "</text:list>";
            }
        }
        var listId = variant == "history-restart-multiple" || edgeScenario ? " xml:id=\"initialList\"" : "";
        var styles = lowercaseLabel ? Styles.Replace("text:start-value=\"4\" style:num-suffix=\".\"/>",
            "text:start-value=\"4\" style:num-suffix=\".\"><style:text-properties fo:text-transform=\"lowercase\"/></text:list-level-style-number>",
            StringComparison.Ordinal) : Styles;
        return Package(Content("<text:p>Lead</text:p><text:list text:style-name=\"N\" text:continue-numbering=\"true\"" + listId + ">"
            + first + last + Paragraph + lastText + "</text:p></text:list-item>" + suffix + "</text:list>" + following + tail,
            Deletion(deleted), null), styles, "");

        static string Item(string text, int? start = null) => (start is { } value
            ? FormattableString.Invariant($"<text:list-item text:start-value=\"{value}\">")
            : "<text:list-item>") + Paragraph + text + "</text:p></text:list-item>";
    }
}

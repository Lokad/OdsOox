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
            var multiple = variant == "history-restart-multiple";
            var paragraphs = document.Descendants(W + "p").ToArray();
            var deleted = paragraphs[2];
            Assert.Equal("Removed middle", Assert.Single(deleted.Descendants(W + "delText")).Value);
            var deletion = Assert.Single(deleted.Descendants(W + "rPr").Elements(W + "del"));
            var historicalId = NumberingId(deleted.Element(W + "pPr"));
            var histories = paragraphs.Select(p => p.Element(W + "pPr")).OfType<XElement>().Where(p => p.Element(W + "pPrChange") is not null).ToArray();
            Assert.Equal(multiple ? 3 : 1, histories.Length);
            var currentId = NumberingId(paragraphs[1].Element(W + "pPr"));
            Assert.NotEqual(currentId, historicalId);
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
            Assert.Equal(multiple
                ? new string?[] { null, "4.", "5.", "6.", "7.", "20.", "21.", null, "30.", "31.", null }
                : [null, "4.", "5.", null], DocumentNumbering.Labels(Project(document, reject: false), list));
            Assert.Equal(multiple
                ? new string?[] { null, "4.", "9.", "10.", "11.", "12.", "20.", "21.", null, "30.", "31.", null }
                : [null, "4.", "9.", "10.", null], DocumentNumbering.Labels(Project(document, reject: true), list));
            var revisionIds = document.Descendants().Where(node => node.Name == W + "del" || node.Name == W + "pPrChange")
                .Select(mark => mark.Attribute(W + "id")?.Value).ToArray();
            Assert.Equal(revisionIds.Length, revisionIds.Distinct().Count());
        });
    }

    [Theory]
    [InlineData("history-restart-complex-tail")]
    [InlineData("history-restart-continued")]
    [InlineData("history-restart-overflow")]
    [InlineData("history-restart-equivalent-boundary")]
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

    private static MemoryStream Input(string? variant = null)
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
        var listId = variant == "history-restart-multiple" ? " xml:id=\"initialList\"" : "";
        return Package(Content("<text:p>Lead</text:p><text:list text:style-name=\"N\" text:continue-numbering=\"true\"" + listId + ">"
            + first + last + Paragraph + lastText + "</text:p></text:list-item>" + suffix + "</text:list>" + following + tail,
            Deletion(deleted), null), Styles, "");

        static string Item(string text, int? start = null) => (start is { } value
            ? FormattableString.Invariant($"<text:list-item text:start-value=\"{value}\">")
            : "<text:list-item>") + Paragraph + text + "</text:p></text:list-item>";
    }
}

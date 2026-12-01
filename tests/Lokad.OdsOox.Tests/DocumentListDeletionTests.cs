using System.IO.Compression;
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

    [Fact]
    public async Task HistoricalRestartRequiresLossPermissionButKeepsTheEditableDeletedItem()
    {
        using var strict = Input("history-restart");
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(
            strict, UnsupportedContentHandling.Strict, strictSink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("explicit restart of a deleted numbered list item", Assert.Single(strictSink.Diagnostics).Message, StringComparison.Ordinal);

        using var lossy = Input("history-restart");
        var lossySink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentInsertionBoundaryTests.Convert(lossy, UnsupportedContentHandling.AllowLossy, lossySink);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(lossySink.Diagnostics).Message);
        using var ordinary = Input();
        Assert.Equal(await ConvertBytes(ordinary), bytes);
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
            "history-restart" or "history-and-live-restart" or "history-restart-complex" => "<text:list-item text:start-value=\"9\">",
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
        return Package(Content("<text:p>Lead</text:p><text:list text:style-name=\"N\" text:continue-numbering=\"true\">"
            + first + last + Paragraph + lastText + "</text:p></text:list-item></text:list>" + tail, Deletion(deleted), null), Styles, "");
    }
}

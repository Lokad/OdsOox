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

using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.DocumentInsertionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentInsertionBoundaryTests
{
    [Theory]
    [InlineData("duplicate-id")] [InlineData("bad-id")] [InlineData("missing-definition")]
    [InlineData("missing-end")] [InlineData("duplicate-end")] [InlineData("cross-story")]
    [InlineData("duplicate-author")] [InlineData("duplicate-date")] [InlineData("bad-date")]
    [InlineData("missing-creator")] [InlineData("missing-date")] [InlineData("nested-creator")]
    [InlineData("nonempty-marker")] [InlineData("bad-tracking")]
    [InlineData("insertion-point")]
    public async Task MalformedKnownChangeDataFailsUnderBothPolicies(string mutation)
    {
        var definition = Definition("i", "Ada", "2026-11-16T12:00:00Z"); var body = "<text:p>a" + Start("i") + "b" + End("i") + "c</text:p>"; string? tracking = null;
        switch (mutation)
        {
            case "duplicate-id": definition += definition; break;
            case "bad-id": definition = definition.Replace("\"i\"", "\"bad id\"", StringComparison.Ordinal); break;
            case "missing-definition": body = body.Replace("\"i\"", "\"absent\"", StringComparison.Ordinal); break;
            case "missing-end": body = body.Replace(End("i"), "", StringComparison.Ordinal); break;
            case "duplicate-end": body = body.Replace(End("i"), End("i") + End("i"), StringComparison.Ordinal); break;
            case "cross-story": body = "<text:p>" + Start("i") + TextDocumentNoteTests.Note("footnote", "1", "<text:p>note" + End("i") + "</text:p>", "") + "</text:p>"; break;
            case "duplicate-author": definition = definition.Replace("</dc:creator>", "</dc:creator><dc:creator>Second</dc:creator>", StringComparison.Ordinal); break;
            case "duplicate-date": definition = definition.Replace("</dc:date>", "</dc:date><dc:date>2026-11-17T12:00:00Z</dc:date>", StringComparison.Ordinal); break;
            case "bad-date": definition = definition.Replace("2026-11-16", "2026-02-30", StringComparison.Ordinal); break;
            case "missing-creator": definition = definition.Replace("<dc:creator>Ada</dc:creator>", "", StringComparison.Ordinal); break;
            case "missing-date": definition = definition.Replace("<dc:date>2026-11-16T12:00:00Z</dc:date>", "", StringComparison.Ordinal); break;
            case "nested-creator": definition = definition.Replace("Ada", "<text:span>Ada</text:span>", StringComparison.Ordinal); break;
            case "nonempty-marker": body = body.Replace(Start("i"), "<text:change-start text:change-id=\"i\"><text:span>nested</text:span></text:change-start>", StringComparison.Ordinal); break;
            case "bad-tracking": tracking = "yes"; break;
            case "insertion-point": body = "<text:p>a<text:change text:change-id=\"i\"/>c</text:p>"; break;
        }
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(body, definition, tracking);
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("content.xml", error.Diagnostic.Part);
        }
    }

    [Fact]
    public async Task MultipleUsesAndLegacyAliasesKeepTheSameAttribution()
    {
        var definition = Definition("modern", "Ada", "2026-11-16T12:00:00Z").Replace("text:id=\"modern\"", "text:id=\"legacy\"", StringComparison.Ordinal);
        using var input = Source("<text:p>" + Start("modern") + "first" + End("legacy") + " middle " + Start("legacy") + "last" + End("modern") + "</text:p>", definition, null);
        await DocumentOutputAssertions.Inspect(await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), path =>
        {
            var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(new[] { "first middle last" }, history.AcceptedParagraphs); Assert.Equal(new[] { " middle " }, history.RejectedParagraphs);
            Assert.Equal(new[] { "first", "last" }, history.Atoms.Where(a => a.Changes.Count != 0).Select(a => a.Text));
        });
    }

    [Fact]
    public async Task OverlappingInlineInsertionsRetainBothMembershipsWithoutRequiringStackOrder()
    {
        using var input = Source("<text:p>" + Start("a") + "A" + Start("b") + "B" + End("a") + "C" + End("b") + "D</text:p>", Definition("a", "Ada", "2026-11-16T12:00:00Z") + Definition("b", "Bob", "2026-11-16T13:00:00Z"), null);
        await DocumentOutputAssertions.Inspect(await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), path =>
        {
            var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(new[] { "ABCD" }, history.AcceptedParagraphs); Assert.Equal(new[] { "D" }, history.RejectedParagraphs);
            Assert.Equal(new[] { "Ada", "Bob" }, Assert.Single(history.Atoms, a => a.Text == "B").Changes.Select(c => c.Author));
            Assert.Equal("Bob", Assert.Single(Assert.Single(history.Atoms, a => a.Text == "C").Changes).Author);
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task StructuralInsertionsRequireExplicitLossPermission(bool section)
    {
        var inner = section ? "<text:section text:name=\"S\"><text:p>inserted</text:p></text:section>"
            : "<table:table><table:table-column/><table:table-row><table:table-cell><text:p>inserted</text:p></table:table-cell></table:table-row></table:table>";
        var body = Start("i") + inner + End("i") + "<text:p>tail</text:p>";
        using var strict = Source(body, Definition("i", "Ada", "2026-11-16T12:00:00Z"), null);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        using var lossy = Source(body, Definition("i", "Ada", "2026-11-16T12:00:00Z"), null); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        { var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Contains("inserted", history.AcceptedParagraphs); Assert.Contains("tail", history.AcceptedParagraphs); });
        Assert.NotEmpty(sink.Diagnostics);
    }

    [Fact]
    public async Task InsertionAttributionIsBoundedWithoutTruncatingTheSourceAuthor()
    {
        using var input = Source("<text:p>" + Start("i") + "inserted" + End("i") + "</text:p>", Definition("i", new string('a', 256), "2026-11-16T12:00:00Z"), null);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
    }

    [Theory]
    [InlineData("deletion")] [InlineData("format-change")] [InlineData("comment")]
    [InlineData("empty")] [InlineData("unused")] [InlineData("overlapping-marks")]
    public async Task UnmappedHistoryRequiresExplicitLossPermission(string kind)
    {
        var definition = Definition("i", "Ada", "2026-11-16T12:00:00Z");
        var body = "<text:p>before" + Start("i") + "inserted" + End("i") + "after</text:p>";
        if (kind is "deletion" or "format-change")
        {
            definition = definition.Replace("text:insertion", "text:" + kind, StringComparison.Ordinal);
            if (kind == "deletion") { body = "<text:p>before<text:change text:change-id=\"i\"/>after</text:p>"; }
        }
        else if (kind == "comment") { definition = definition.Replace("</office:change-info>", "<text:p>Reason for change</text:p></office:change-info>", StringComparison.Ordinal); }
        else if (kind == "empty") { body = "<text:p>before" + Start("i") + End("i") + "after</text:p>"; }
        else if (kind == "unused") { body = "<text:p>beforeafter</text:p>"; }
        else
        {
            definition += Definition("j", "Bob", "2026-11-16T13:00:00Z");
            body = "<text:p>before" + Start("i") + Start("j") + "inserted</text:p><text:p>last" + End("i") + End("j") + "after</text:p>";
        }
        using var strict = Source(body, definition, null);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => Convert(strict, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        using var lossy = Source(body, definition, null); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await DocumentOutputAssertions.Inspect(await Convert(lossy, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors);
            Assert.StartsWith("before", history.AcceptedParagraphs[0]); Assert.EndsWith("after", history.AcceptedParagraphs[^1]);
        });
        Assert.NotEmpty(sink.Diagnostics);
    }

    [Fact]
    public async Task SharedMetadataCanonicalizesEndOfDayWithoutInventingAnAuthor()
    {
        using var input = Source("<text:p>" + Start("i") + "inserted" + End("i") + "</text:p>", Definition("i", "", "2024-02-29T24:00:00.000+02:30"), null);
        await DocumentOutputAssertions.Inspect(await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()), path =>
        { var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(new RevisionAnnotation("ins", "", "2024-03-01T00:00:00.000+02:30"), Assert.Single(Assert.Single(history.Atoms, a => a.Changes.Count != 0).Changes)); });
    }

    internal static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }
}

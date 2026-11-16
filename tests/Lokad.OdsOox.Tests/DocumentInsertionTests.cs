using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentInsertionTests
{
    [Fact]
    public async Task InsertionRetainsAuthoredAttributionAndBothTextViews()
    {
        using var input = Source("<text:p>before " + Start("i") + "inserted" + End("i") + " after</text:p>", Definition("i", "Zoë 🧮", "2026-11-16T12:34:56.123456789+02:30"), null);
        await Inspect(input, history =>
        {
            Assert.True(history.Tracking); Assert.Equal(new[] { "before inserted after" }, history.AcceptedParagraphs); Assert.Equal(new[] { "before  after" }, history.RejectedParagraphs);
            var atom = Assert.Single(history.Atoms, a => a.Changes.Count != 0); Assert.Equal("inserted", atom.Text);
            Assert.Equal(new RevisionAnnotation("ins", "Zoë 🧮", "2026-11-16T12:34:56.123456789+02:30"), Assert.Single(atom.Changes));
        });
    }

    [Fact]
    public async Task RejectingAnInsertionAcrossParagraphsRestoresTheOriginalParagraphBreaks()
    {
        using var input = Source("<text:p>Before " + Start("i") + "first</text:p><text:p>last" + End("i") + " after.</text:p>", Definition("i", "Ada", "2026-11-16T12:00:00Z"), null);
        await Inspect(input, history =>
        {
            Assert.Equal(new[] { "Before first", "last after." }, history.AcceptedParagraphs);
            Assert.Equal(new[] { "Before  after." }, history.RejectedParagraphs);
            Assert.Equal("Ada", Assert.Single(Assert.Single(history.Atoms, a => a.Kind == "paragraph" && a.Changes.Count != 0).Changes).Author);
        });
    }

    [Fact]
    public async Task BlockMarkersTrackCompleteInsertedParagraphsAndTheirMarks()
    {
        using var input = Source("<text:p>before</text:p>" + Start("i") + "<text:p>inserted one</text:p><text:p>inserted two</text:p>" + End("i") + "<text:p>after</text:p>", Definition("i", "Ada", "2026-11-16T12:00:00Z"), null);
        await Inspect(input, history =>
        { Assert.Equal(new[] { "before", "inserted one", "inserted two", "after" }, history.AcceptedParagraphs); Assert.Equal(new[] { "before", "after" }, history.RejectedParagraphs); });
    }

    [Theory]
    [InlineData(null, true)] [InlineData("true", true)] [InlineData("false", false)]
    public async Task FutureEditTrackingUsesTheOdfDefaultOrAuthoredFlag(string? value, bool expected)
    {
        using var input = Source("<text:p>" + Start("i") + "inserted" + End("i") + "</text:p>", Definition("i", "A", "2026-11-16T12:00:00Z"), value);
        await Inspect(input, history => { Assert.Equal(expected, history.Tracking); Assert.Equal(new[] { "inserted" }, history.AcceptedParagraphs); Assert.Equal(new[] { "" }, history.RejectedParagraphs); });
    }

    [Fact]
    public async Task MarkersWithoutTrackedDefinitionsAreIgnoredUnderTheOdfScopeRule()
    {
        using var input = Package("<text:p>before" + Start("missing") + "content" + End("missing") + "after</text:p>", "", "");
        await Inspect(input, history => { Assert.False(history.Tracking); Assert.Equal(new[] { "beforecontentafter" }, history.AcceptedParagraphs); Assert.Equal(history.AcceptedParagraphs, history.RejectedParagraphs); Assert.All(history.Atoms, atom => Assert.Empty(atom.Changes)); });
    }

    [Fact]
    public async Task ZeroWidthBoundariesDoNotCommitATrailingRawSpace()
    {
        using var input = Source("<text:p>" + Start("i") + "text " + End("i") + "</text:p>", Definition("i", "Ada", "2026-11-16T12:00:00Z"), null);
        await Inspect(input, history => { Assert.Equal(new[] { "text" }, history.AcceptedParagraphs); Assert.Equal(new[] { "" }, history.RejectedParagraphs); Assert.Equal("text", Assert.Single(history.Atoms, a => a.Kind == "text").Text); });
    }

    [Fact]
    public async Task ExplicitSpacesTabsBreaksUnicodeAndLinksKeepTheirMembership()
    {
        var content = "<text:p>before" + Start("i") + "<text:s/>🧮<text:tab/><text:a xlink:href=\"https://example.invalid/revision\">link</text:a><text:line-break/>世界<text:s/>" + End("i") + "after</text:p>";
        using var input = Source(content, Definition("i", "Ada", "2026-11-16T12:00:00Z"), null);
        await Inspect(input, history => { Assert.Equal(new[] { "before 🧮\tlink\n世界 after" }, history.AcceptedParagraphs); Assert.Equal(new[] { "beforeafter" }, history.RejectedParagraphs); });
    }

    [Fact]
    public async Task RepeatedCellsAllocateFreshNativeRecordsForEachInsertionCopy()
    {
        using var input = Source("<table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-columns-repeated=\"2\"><text:p>a" + Start("i") + "b" + End("i") + "c</text:p></table:table-cell></table:table-row></table:table>", Definition("i", "Ada", "2026-11-16T12:00:00Z"), null);
        await Inspect(input, history => { Assert.Equal(Enumerable.Repeat("abc", 4), history.AcceptedParagraphs); Assert.Equal(Enumerable.Repeat("ac", 4), history.RejectedParagraphs); });
    }

    [Fact]
    public async Task ReplayedParagraphMarkPlansJoinOnlyTheParagraphsInsideEachRepeatedCell()
    {
        using var input = Source("<table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-columns-repeated=\"2\"><text:p>a" + Start("i") + "b</text:p><text:p>c" + End("i") + "d</text:p></table:table-cell></table:table-row></table:table>", Definition("i", "Ada", "2026-11-16T12:00:00Z"), null);
        await Inspect(input, history =>
        {
            Assert.Equal(Enumerable.Range(0, 4).SelectMany(_ => new[] { "ab", "cd" }), history.AcceptedParagraphs);
            Assert.Equal(Enumerable.Repeat("ad", 4), history.RejectedParagraphs);
            Assert.Equal(4, history.Atoms.Count(a => a.Kind == "paragraph" && a.Changes.Count != 0));
        });
    }

    [Fact]
    public async Task OriginalInsertionFixtureRetainsAuthoredTextAndEditableHistory()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(AppContext.BaseDirectory, "fixtures/features/boundaries/odt-tracked-changes.odt.xml"), path);
            using var input = File.OpenRead(path);
            await DocumentOutputAssertions.Inspect(await ConvertBytes(input), output =>
            {
                var history = DocumentRevisionHistory.Read(output); Assert.Empty(history.Errors);
                Assert.Equal(new[] { "Before source paragraph", "Active inserted text", "After source paragraph" }, history.AcceptedParagraphs);
                Assert.Equal(new[] { "Before source paragraph", "", "After source paragraph" }, history.RejectedParagraphs);
            });
        }
        finally { File.Delete(path); }
    }

    internal static MemoryStream Source(string content, string definitions, string? tracking)
        => Package(Content(content, definitions, tracking), "", "");
    internal static string Content(string content, string definitions, string? tracking)
        => "<text:tracked-changes" + (tracking is null ? "" : " text:track-changes=\"" + tracking + "\"") + ">" + definitions + "</text:tracked-changes>" + content;
    internal static string Definition(string id, string author, string date)
        => "<text:changed-region xml:id=\"" + id + "\" text:id=\"" + id + "\"><text:insertion><office:change-info xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:creator>" + System.Security.SecurityElement.Escape(author) + "</dc:creator><dc:date>" + System.Security.SecurityElement.Escape(date) + "</dc:date></office:change-info></text:insertion></text:changed-region>";
    internal static string Start(string id) => "<text:change-start text:change-id=\"" + id + "\"/>";
    internal static string End(string id) => "<text:change-end text:change-id=\"" + id + "\"/>";
    private static async Task Inspect(MemoryStream input, Action<RevisionHistory> inspect)
    {
        await DocumentOutputAssertions.Inspect(await ConvertBytes(input), path => { var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); inspect(history); });
    }
}

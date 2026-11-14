using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeadingTests;
using static Lokad.OdsOox.Tests.TextDocumentNoteTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentStoryStateTests
{
    [Fact]
    public async Task BodyHeadersFootersAndSuccessiveNotesKeepTheirOwnCountersAndAutomaticStyles()
    {
        using var input = Source("");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var (part, prefix, color) in new[]
            {
                ("word/document.xml", "body", "FF0000"),
                ("word/header1.xml", "header", "0000FF"),
                ("word/footer2.xml", "footer", "0000FF")
            })
            {
                Assert.Equal(new[] { "1.", "2." }, DocumentNumbering.Labels(path, part).Where(label => label is not null));
                CheckColors(part, prefix, color);
            }
            Assert.Equal(new[] { "1.", "2.", "1.", "2." }, DocumentNumbering.Labels(path, "word/footnotes.xml").Where(label => label is not null));
            Assert.Equal(new[] { "1.", "2." }, DocumentNumbering.Labels(path, "word/endnotes.xml").Where(label => label is not null));
            CheckColors("word/footnotes.xml", "foot", "FF0000");
            CheckColors("word/endnotes.xml", "end", "FF0000");
            var main = Read(zip, "word/document.xml");
            var after = main.Descendants(W + "p").Single(paragraph => Text(paragraph) == "after-cell");
            Assert.NotEmpty(after.Descendants(W + "color"));
            Assert.All(after.Descendants(W + "color"), color => Assert.Equal("000000", (string?)color.Attribute(W + "val")));
            var cell = main.Descendants(W + "p").Single(paragraph => Text(paragraph) == "cell");
            Assert.NotEmpty(cell.Descendants(W + "color"));
            Assert.All(cell.Descendants(W + "color"), color => Assert.Equal("00AA00", (string?)color.Attribute(W + "val")));
            foreach (var kind in new[] { "footnote", "endnote" })
            {
                var notes = Read(zip, "word/" + kind + "s.xml").Descendants(W + kind).Where(note => note.Attribute(W + "type") is null).ToArray();
                Assert.Equal(kind == "footnote" ? 2 : 1, notes.Length);
                Assert.All(notes, note => Assert.Single(note.Descendants(W + kind + "Ref")));
            }

            void CheckColors(string part, string prefix, string expected)
            {
                var runs = Read(zip, part).Descendants(W + "r").Where(run => Text(run).StartsWith(prefix, StringComparison.Ordinal)).ToArray();
                Assert.Equal(prefix == "foot" ? 4 : 2, runs.Length);
                Assert.All(runs, run => Assert.Equal(expected, (string?)run.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val")));
            }
        });
    }

    [Theory]
    [InlineData("word/header1.xml")]
    [InlineData("word/footnotes.xml")]
    public async Task OutputFailureInsideALargeStoryCellPreservesTheExceptionAndRefundsForReplay(string part)
    {
        var bytes = new byte[128 * 1024];
        new Random(17).NextBytes(bytes);
        using var original = Source(System.Convert.ToHexString(bytes));
        var source = original.ToArray();
        var expected = await ConvertBytes(original);
        var failure = new IOException("Controlled story output failure.");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var input = new MemoryStream(source, false);
        using var backing = new MemoryStream();
        using var failing = new ArmedWriteFailureStream(backing, failure);
        using var output = new ZipPartGateStream(failing, part);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var conversion = Convert(input, output, budget, sink, CancellationToken.None);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.False(conversion.IsCompleted);
            Assert.True(budget.Current > 1024 * 1024);
            failing.FailWrites = true;
        }
        finally { output.Release.TrySetResult(); }
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => conversion));
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        Assert.True(input.CanRead);
        Assert.False(output.Disposed);
        Assert.False(failing.Disposed);

        using var replay = new MemoryStream(source, false);
        using var recovered = new MemoryStream();
        await Convert(replay, recovered, budget, sink, CancellationToken.None);
        Assert.Equal(expected, recovered.ToArray());
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Source(string payload)
    {
        string Headings(string prefix) => H(1, prefix + "-one", "text:style-name=\"Scope\"") + H(1, prefix + "-two", "text:style-name=\"Scope\"");
        string Table(string text) => "<table:table><table:table-column/><table:table-row><table:table-cell table:style-name=\"Cell\"><text:p>" + text + "</text:p></table:table-cell></table:table-row></table:table>";
        var cell = Table(payload);
        var foot = Note("footnote", "1", Headings("foot-first") + cell, "") + Note("footnote", "2", Headings("foot-second"), "");
        var end = Note("endnote", "i", Headings("end"), "");
        var body = "<text:p text:style-name=\"A\">start</text:p>" + Headings("body") + "<text:p>calls" + foot + end + "</text:p>"
            + Table("cell") + "<text:p>after-cell</text:p>";
        const string content = "<style:style style:name=\"Scope\" style:family=\"paragraph\"><style:text-properties fo:color=\"#FF0000\"/></style:style>";
        const string automatic = "<style:style style:name=\"Scope\" style:family=\"paragraph\"><style:text-properties fo:color=\"#0000FF\"/></style:style>";
        const string cellStyle = "<style:style style:name=\"Cell\" style:family=\"table-cell\"><style:text-properties fo:color=\"#00AA00\"/></style:style>";
        var stories = TextDocumentHeaderFooterTests.Styles("<style:header>" + Headings("header") + cell + "</style:header><style:footer>" + Headings("footer") + "</style:footer>", automatic + cellStyle, "");
        return Package(body, TextDocumentHeaderFooterTests.BodyStyles + content + cellStyle, "<office:styles>" + Outline + "</office:styles>" + stories);
    }

    private sealed class ArmedWriteFailureStream(Stream inner, IOException failure) : AsyncOnlyStream(inner, false)
    {
        public bool FailWrites { get; set; }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
            => FailWrites ? ValueTask.FromException(failure) : base.WriteAsync(buffer, cancellationToken);
    }
}

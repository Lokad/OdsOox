using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeadingTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentNoteTests
{
    [Fact]
    public async Task AuthoredNotesMatchIndependentIntent()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "notes.odt.xml"), source);
            using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path => Assert.Empty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "notes")));
        }
        finally { File.Delete(source); }
    }

    [Theory]
    [InlineData("text")]
    [InlineData("reference")]
    [InlineData("numbering")]
    [InlineData("custom")]
    [InlineData("table")]
    [InlineData("section")]
    [InlineData("position")]
    public async Task SchemaValidNoteMutationsFailIndependentIntent(string mutation)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "notes.odt.xml"), source);
            using var input = File.OpenRead(source); using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
            {
                var part = mutation is "reference" or "custom" or "section" or "position" ? "word/document.xml" : mutation == "numbering" ? "word/settings.xml" : mutation == "table" ? "word/endnotes.xml" : "word/footnotes.xml";
                var xml = Read(zip, part);
                if (mutation == "text") { xml.Descendants(W + "t").First().Value = "changed"; }
                else if (mutation == "reference")
                {
                    var references = xml.Descendants(W + "footnoteReference").Where(e => e.Attribute(W + "customMarkFollows") is null).ToArray();
                    var first = (string?)references[0].Attribute(W + "id"); references[0].SetAttributeValue(W + "id", (string?)references[1].Attribute(W + "id")); references[1].SetAttributeValue(W + "id", first);
                }
                else if (mutation == "numbering") { xml.Descendants(W + "footnotePr").Single().Element(W + "numStart")?.SetAttributeValue(W + "val", "7"); }
                else if (mutation == "section") { xml.Descendants(W + "footnotePr").First().Element(W + "numStart")?.SetAttributeValue(W + "val", "7"); }
                else if (mutation == "position")
                {
                    var run = xml.Descendants(W + "footnoteReference").First().Parent ?? throw new InvalidDataException();
                    var paragraph = run.Parent ?? throw new InvalidDataException(); run.Remove(); paragraph.Element(W + "pPr")?.AddAfterSelf(run);
                }
                else if (mutation == "custom") { xml.Descendants(W + "footnoteReference").Single(e => e.Attribute(W + "customMarkFollows") is not null).SetAttributeValue(W + "customMarkFollows", "0"); }
                else { xml.Descendants(W + "gridCol").Single().SetAttributeValue(W + "w", "4000"); }
                zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
            }
            await Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "notes")));
        }
        finally { File.Delete(source); }
    }

    internal static string Note(string kind, string citation, string body, string attributes)
        => "<text:note text:note-class=\"" + kind + "\" " + attributes + "><text:note-citation" + (citation == "*" ? " text:label=\"*\"" : "") + ">" + citation + "</text:note-citation><text:note-body>" + body + "</text:note-body></text:note>";

    [Theory]
    [InlineData("")]
    [InlineData("<table:table><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table>")]
    public async Task EmptyAndTableFirstNotesHaveOneCitationAndRetainTheirContent(string body)
    {
        using var input = Package("<text:p>call" + Note("footnote", "1", body, "") + "</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var note = Read(zip, "word/footnotes.xml").Descendants(W + "footnote").Single(n => n.Attribute(W + "type") is null);
            Assert.Equal(W + "p", note.Elements().First().Name); Assert.Single(note.Descendants(W + "footnoteRef")); Assert.Equal(body.Length == 0 ? "" : "cell", Text(note));
        });
    }

    [Fact]
    public async Task NoteConfigurationReferencesNamedStylesAcrossAutomaticNameCollisions()
    {
        const string automatic = "<style:style style:name=\"C\" style:family=\"text\"><style:text-properties fo:color=\"#FF0000\"/></style:style>";
        const string named = "<office:styles><style:style style:name=\"C\" style:family=\"text\"><style:text-properties fo:color=\"#0000FF\"/></style:style><text:notes-configuration text:note-class=\"footnote\" text:citation-style-name=\"C\"/></office:styles><office:automatic-styles>" + automatic + "</office:automatic-styles>";
        using var input = Package("<text:p>call" + Note("footnote", "1", "<text:p>body</text:p>", "") + "</text:p>", automatic, named);
        await Inspect(await ConvertBytes(input), path => { using var zip = ZipFile.OpenRead(path); Assert.Equal("0000FF", (string?)Read(zip, "word/document.xml").Descendants(W + "footnoteReference").Single().Parent?.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val")); });
    }

    [Fact]
    public async Task NestedNotesAndNotesInHeadersRequireLossPermission()
    {
        var note = Note("footnote", "1", "<text:p>nested</text:p>", "");
        using var nested = Package("<text:p>call" + Note("footnote", "1", "<text:p>outer" + note + "</text:p>", "") + "</text:p>", "", "");
        await TextDocumentTableEdgeTests.Reject(nested, ConversionFailure.UnsupportedContent);
        using var header = Package("<text:p text:style-name=\"A\">body</text:p>", TextDocumentHeaderFooterTests.BodyStyles,
            TextDocumentHeaderFooterTests.Styles("<style:header><text:p>header" + note + "</text:p></style:header>", "", ""));
        await TextDocumentTableEdgeTests.Reject(header, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task NotesComposeWithFirstAndEvenHeaderSettings()
    {
        using var input = Package("<text:p text:style-name=\"A\">body" + Note("endnote", "i", "<text:p>end</text:p>", "") + "</text:p>", TextDocumentHeaderFooterTests.BodyStyles,
            TextDocumentHeaderFooterTests.Styles("<style:header><text:p>header</text:p></style:header><style:header-left><text:p>even</text:p></style:header-left>", "", ""));
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var settings = Read(zip, "word/settings.xml");
            Assert.Single(settings.Descendants(W + "evenAndOddHeaders")); Assert.Single(settings.Descendants(W + "endnotePr")); Assert.Single(Read(zip, "word/document.xml").Descendants(W + "endnoteReference"));
        });
    }

    [Fact]
    public async Task NativeNotesKeepReferencesBodiesWhitespaceAndCustomMarks()
    {
        using var input = Package("<text:p>before " + Note("footnote", "99", "<text:p>foot 世界 🧮</text:p><text:p>second</text:p>", "text:id=\"f\"") + " after "
            + Note("endnote", "*", "<text:p>custom end</text:p>", "") + " tail</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var main = Read(zip, "word/document.xml");
            Assert.Equal("before  after * tail", string.Concat(main.Descendants(W + "t").Select(t => t.Value)));
            Assert.Equal("1", (string?)main.Descendants(W + "footnoteReference").Single().Attribute(W + "id"));
            var reference = main.Descendants(W + "endnoteReference").Single(); Assert.Equal("2", (string?)reference.Attribute(W + "id")); Assert.Equal("1", (string?)reference.Attribute(W + "customMarkFollows"));
            var foot = Read(zip, "word/footnotes.xml").Descendants(W + "footnote").Single(n => (string?)n.Attribute(W + "id") == "1");
            Assert.Equal(new[] { "foot 世界 🧮", "second" }, foot.Elements(W + "p").Select(Text)); Assert.Single(foot.Descendants(W + "footnoteRef"));
            var end = Read(zip, "word/endnotes.xml").Descendants(W + "endnote").Single(n => (string?)n.Attribute(W + "id") == "2");
            Assert.Equal("*custom end", Text(end)); Assert.Empty(end.Descendants(W + "endnoteRef"));
            Assert.Equal("decimal", (string?)Read(zip, "word/settings.xml").Descendants(W + "footnotePr").Single().Element(W + "numFmt")?.Attribute(W + "val"));
        });
    }

    [Fact]
    public async Task NoteConfigurationMapsNumberFormatsStartsRestartsAndStyles()
    {
        const string named = "<office:styles><style:style style:name=\"C\" style:family=\"text\"><style:text-properties fo:color=\"#FF0000\"/></style:style><style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties fo:font-weight=\"bold\"/></style:style><text:notes-configuration text:note-class=\"footnote\" text:start-value=\"4\" text:start-numbering-at=\"page\" style:num-format=\"A\" text:citation-style-name=\"C\" text:citation-body-style-name=\"C\" text:default-style-name=\"P\"/></office:styles>";
        using var input = Package("<text:p>call" + Note("footnote", "D", "<text:p>styled</text:p>", "") + "</text:p>", "", named);
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var properties = Read(zip, "word/settings.xml").Descendants(W + "footnotePr").Single();
            Assert.Equal("upperLetter", (string?)properties.Element(W + "numFmt")?.Attribute(W + "val")); Assert.Equal("4", (string?)properties.Element(W + "numStart")?.Attribute(W + "val")); Assert.Equal("eachPage", (string?)properties.Element(W + "numRestart")?.Attribute(W + "val"));
            var body = Read(zip, "word/footnotes.xml"); var styled = body.Descendants(W + "t").Single(t => t.Value == "styled").Parent;
            Assert.Equal("1", (string?)styled?.Element(W + "rPr")?.Element(W + "b")?.Attribute(W + "val"));
            Assert.Equal("FF0000", (string?)Read(zip, "word/document.xml").Descendants(W + "footnoteReference").Single().Parent?.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
        });
    }

    [Fact]
    public async Task NotesInRepeatedCellsGetIndependentNativeIdsAndBodies()
    {
        var note = Note("footnote", "1", "<text:p>repeated body</text:p>", "text:id=\"n\"");
        using var input = Package("<table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-columns-repeated=\"2\"><text:p>cell" + note + "</text:p></table:table-cell></table:table-row></table:table>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var references = Read(zip, "word/document.xml").Descendants(W + "footnoteReference").Select(n => (string?)n.Attribute(W + "id")).ToArray();
            Assert.Equal(new[] { "1", "2", "3", "4" }, references);
            var bodies = Read(zip, "word/footnotes.xml").Descendants(W + "footnote").Where(n => n.Attribute(W + "type") is null).ToArray();
            Assert.Equal(references, bodies.Select(n => (string?)n.Attribute(W + "id"))); Assert.All(bodies, b => Assert.Equal("repeated body", Text(b)));
        });
    }

    [Fact]
    public async Task NoteHyperlinksUseTheirOwnPartRelationshipsAndBookmarks()
    {
        using var input = Package("<text:p><text:bookmark text:name=\"Body\"/>call" + Note("footnote", "1", "<text:p><text:bookmark text:name=\"InNote\"/><text:a xlink:href=\"https://example.invalid/note\">external</text:a><text:a xlink:href=\"#Body\">back</text:a></text:p>", "") + "<text:a xlink:href=\"#InNote\">to note</text:a></text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
            Assert.DoesNotContain(Read(zip, "word/_rels/document.xml.rels").Descendants(p + "Relationship"), r => (string?)r.Attribute("Target") == "https://example.invalid/note");
            Assert.Contains(Read(zip, "word/_rels/footnotes.xml.rels").Descendants(p + "Relationship"), r => (string?)r.Attribute("Target") == "https://example.invalid/note");
            Assert.Contains(Read(zip, "word/footnotes.xml").Descendants(W + "bookmarkStart"), b => (string?)b.Attribute(W + "name") == "InNote");
        });
    }

    [Theory]
    [InlineData("<text:note text:note-class=\"footnote\"/>")]
    [InlineData("<text:note text:note-class=\"other\"><text:note-citation>1</text:note-citation><text:note-body/></text:note>")]
    [InlineData("<text:note text:note-class=\"footnote\"><text:note-body/><text:note-citation>1</text:note-citation></text:note>")]
    [InlineData("<text:note text:note-class=\"footnote\"><text:note-citation><text:span>x</text:span></text:note-citation><text:note-body/></text:note>")]
    public async Task MalformedNotesFailWithCleanup(string note)
    { using var input = Package("<text:p>call" + note + "</text:p>", "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput); }

    [Fact]
    public async Task DuplicateNoteIdsAndCrossStoryBookmarkRangesAreInvalid()
    {
        var note = Note("footnote", "1", "<text:p>body</text:p>", "text:id=\"same\"");
        using var duplicate = Package("<text:p>" + note + note + "</text:p>", "", ""); await TextDocumentTableEdgeTests.Reject(duplicate, ConversionFailure.InvalidInput);
        using var crossed = Package("<text:p><text:bookmark-start text:name=\"b\"/>" + Note("footnote", "1", "<text:p><text:bookmark-end text:name=\"b\"/></text:p>", "") + "</text:p>", "", ""); await TextDocumentTableEdgeTests.Reject(crossed, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("text:start-numbering-at=\"chapter\"")]
    [InlineData("text:footnotes-position=\"section\"")]
    [InlineData("style:num-prefix=\"[\"")]
    public async Task UnmappedConfigurationRequiresLossPermissionAndRetainsBodies(string attribute)
    {
        using var input = Package("<text:p>call" + Note("footnote", "1", "<text:p>retained</text:p>", "") + "</text:p>", "", "<office:styles><text:notes-configuration text:note-class=\"footnote\" " + attribute + "/></office:styles>");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, d => d.Part == "styles.xml"); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path => { using var zip = ZipFile.OpenRead(path); Assert.Contains(Read(zip, "word/footnotes.xml").Descendants(W + "t"), t => t.Value == "retained"); });
    }
}

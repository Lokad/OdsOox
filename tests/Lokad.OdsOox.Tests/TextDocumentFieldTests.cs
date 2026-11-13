using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeadingTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentFieldTests
{
    [Fact]
    public async Task AuthoredFieldsMatchIndependentIntentAcrossStories()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "fields.odt.xml"), source); using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path => Assert.Empty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "fields")));
        }
        finally { File.Delete(source); }
    }

    [Theory]
    [InlineData("operation")]
    [InlineData("cache")]
    [InlineData("target")]
    [InlineData("lock")]
    [InlineData("marker")]
    public async Task SchemaValidFieldMutationsFailIndependentIntent(string mutation)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "fields.odt.xml"), source); using var input = File.OpenRead(source); using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
            {
                var xml = Read(zip, "word/document.xml");
                if (mutation == "operation") { xml.Descendants(W + "instrText").First().Value = " NUMPAGES "; }
                else if (mutation == "cache") { xml.Descendants(W + "t").Single(t => t.Value == "LOCK").Value = "changed"; }
                else if (mutation == "target")
                {
                    var code = xml.Descendants(W + "instrText").First(t => t.Value.TrimStart().StartsWith("PAGEREF", StringComparison.Ordinal));
                    var target = xml.Descendants(W + "bookmarkStart").Select(b => (string?)b.Attribute(W + "name")).First(n => n is not null && !code.Value.Contains(n, StringComparison.Ordinal));
                    code.Value = " PAGEREF " + target + " \\* MERGEFORMAT ";
                }
                else if (mutation == "lock") { xml.Descendants(W + "fldChar").Single(f => (string?)f.Attribute(W + "fldLock") == "1").SetAttributeValue(W + "fldLock", "0"); }
                else
                { xml.Descendants(W + "fldChar").First(f => (string?)f.Attribute(W + "fldCharType") == "end").SetAttributeValue(W + "fldCharType", "separate"); }
                zip.GetEntry("word/document.xml")?.Delete(); using var stream = zip.CreateEntry("word/document.xml").Open(); xml.Save(stream);
            }
            await Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "fields")));
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public async Task MovingAnEmptyFieldFailsIntentWithoutChangingItsInstructionCacheOrParagraphText()
    {
        using var input = Package("<text:p>before<text:page-number/>after</text:p>", "", "");
        using var intent = System.Text.Json.JsonDocument.Parse("""{"fields":[{"story":"body","paragraph":0,"offset":6,"operation":"PAGE","result":""}]}""");
        var original = await ConvertBytes(input); await Inspect(original, path => Assert.Empty(FieldExpectations.Check(path, intent.RootElement)));
        using var bytes = new MemoryStream(); bytes.Write(original);
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = Read(zip, "word/document.xml"); var paragraph = xml.Descendants(W + "p").Single();
            var runs = paragraph.Elements(W + "r").Where(r => r.Element(W + "fldChar") is not null || r.Element(W + "instrText") is not null).ToArray();
            foreach (var run in runs) { run.Remove(); } paragraph.Element(W + "pPr")?.AddAfterSelf(runs);
            zip.GetEntry("word/document.xml")?.Delete(); using var stream = zip.CreateEntry("word/document.xml").Open(); xml.Save(stream);
        }
        await Inspect(bytes.ToArray(), path =>
        {
            var value = Assert.Single(DocumentFields.Read(path).Values); Assert.Equal("", value.Result); Assert.Equal("PAGE \\* MERGEFORMAT", value.Instruction);
            using var zip = ZipFile.OpenRead(path); Assert.Equal("beforeafter", Text(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
            Assert.NotEmpty(FieldExpectations.Check(path, intent.RootElement));
        });
    }

    [Fact]
    public async Task OrdinaryEmptyHeaderParagraphsRemainSignificantToFieldPositions()
    {
        using var input = Package("<text:p text:style-name=\"A\">body</text:p>", TextDocumentHeaderFooterTests.BodyStyles,
            TextDocumentHeaderFooterTests.Styles("<style:header><text:p/><text:p><text:page-number>1</text:page-number></text:p></style:header>", "", ""));
        await Inspect(await ConvertBytes(input), path => Assert.Equal(1, Assert.Single(DocumentFields.Read(path).Values).Paragraph));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryDuplicateFieldDestinationMustResolveToTheExpectedNote(bool changed)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "fields.odt.xml"), source); using var input = File.OpenRead(source); using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
            {
                var xml = Read(zip, "word/document.xml"); var code = xml.Descendants(W + "instrText").Single(c => c.Value.TrimStart().StartsWith("NOTEREF", StringComparison.Ordinal)); var name = code.Value.Trim().Split(' ')[1];
                var start = xml.Descendants(W + "bookmarkStart").Single(b => (string?)b.Attribute(W + "name") == name); var id = (string?)start.Attribute(W + "id");
                var end = xml.Descendants(W + "bookmarkEnd").Single(b => (string?)b.Attribute(W + "id") == id);
                var copyStart = new System.Xml.Linq.XElement(start); copyStart.SetAttributeValue(W + "id", "99"); var copyEnd = new System.Xml.Linq.XElement(end); copyEnd.SetAttributeValue(W + "id", "99");
                if (changed) { var paragraph = xml.Descendants(W + "p").Last(); paragraph.Element(W + "pPr")?.AddAfterSelf(copyStart); paragraph.Add(copyEnd); }
                else { start.AddBeforeSelf(copyStart); end.AddAfterSelf(copyEnd); }
                zip.GetEntry("word/document.xml")?.Delete(); using var stream = zip.CreateEntry("word/document.xml").Open(); xml.Save(stream);
            }
            await Inspect(bytes.ToArray(), path =>
            {
                var errors = ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "fields");
                if (changed) { Assert.NotEmpty(errors); } else { Assert.Empty(errors); }
            });
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public async Task ReferencesToRepeatedNotesRequireExplicitIdentityLossPermission()
    {
        var note = TextDocumentNoteTests.Note("footnote", "1", "<text:p>body</text:p>", "text:id=\"n\"");
        using var input = Package("<text:p><text:note-ref text:ref-name=\"n\" text:note-class=\"footnote\" text:reference-format=\"text\">1</text:note-ref></text:p><table:table><table:table-column table:number-columns-repeated=\"2\"/><table:table-row><table:table-cell table:number-columns-repeated=\"2\"><text:p>" + note + "</text:p></table:table-cell></table:table-row></table:table>", "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path =>
        {
            using var zip = ZipFile.OpenRead(path); var main = Read(zip, "word/document.xml"); Assert.Single(main.Descendants(W + "bookmarkStart")); Assert.Equal(2, main.Descendants(W + "footnoteReference").Count()); Assert.Single(DocumentFields.Read(path).Values);
        });
    }

    [Fact]
    public async Task AReferenceCannotUseTheWrongNoteClass()
    {
        using var input = Package("<text:p><text:note-ref text:ref-name=\"n\" text:note-class=\"endnote\" text:reference-format=\"text\">i</text:note-ref>" + TextDocumentNoteTests.Note("footnote", "1", "<text:p>body</text:p>", "text:id=\"n\"") + "</text:p>", "", "");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }
    [Theory]
    [InlineData("", "PAGE", false)]
    [InlineData("text:fixed=\"true\"", "PAGE", true)]
    [InlineData("text:fixed=\" true \" text:select-page=\" current \"", "PAGE", true)]
    [InlineData("style:num-format=\"I\"", "PAGE \\* ROMAN", false)]
    [InlineData("style:num-format=\"i\"", "PAGE \\* roman", false)]
    [InlineData("style:num-format=\"a\" style:num-letter-sync=\"false\"", "PAGE \\* alphabetic", false)]
    [InlineData("style:num-format=\"A\"", "PAGE \\* ALPHABETIC", false)]
    [InlineData("style:num-format=\"1\" text:page-adjust=\"+000\"", "PAGE \\* Arabic", false)]
    public async Task PageFieldsKeepNativeMeaningLockingAndLiteralCachedWhitespace(string attributes, string instruction, bool locked)
    {
        using var input = Package("<text:p> before <text:page-number " + attributes + "> 7  世界 🧮 </text:page-number> after </text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var read = DocumentFields.Read(path); Assert.Empty(read.Errors); var field = Assert.Single(read.Values);
            Assert.Equal(instruction + " \\* MERGEFORMAT", field.Instruction); Assert.Equal(locked, field.Locked); Assert.Equal(!locked, field.Dirty);
            Assert.Equal(" 7  世界 🧮 ", field.Result); Assert.Equal(7, field.Offset);
            using var zip = ZipFile.OpenRead(path); Assert.Equal("before  7  世界 🧮  after", Text(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
        });
    }

    [Fact]
    public async Task PageCountAndEmptyCachedFieldsRemainRealFields()
    {
        using var input = Package("<text:p><text:page-count style:num-format=\"1\">2</text:page-count> <text:page-number/> tail</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            var fields = DocumentFields.Read(path); Assert.Empty(fields.Errors); Assert.Equal(new[] { "NUMPAGES \\* Arabic \\* MERGEFORMAT", "PAGE \\* MERGEFORMAT" }, fields.Values.Select(f => f.Instruction));
            Assert.Equal(new[] { "2", "" }, fields.Values.Select(f => f.Result));
        });
    }

    [Theory]
    [InlineData("text", "REF", "")]
    [InlineData("page", "PAGEREF", "")]
    [InlineData("direction", "REF", " \\p")]
    public async Task BookmarkFieldsResolveMangledForwardNamesAndKeepCachedText(string format, string operation, string suffix)
    {
        using var input = Package("<text:p><text:bookmark-ref text:ref-name=\"a &quot; \\ 🧮\" text:reference-format=\"" + format + "\">cached</text:bookmark-ref></text:p><text:p><text:bookmark-start text:name=\"a &quot; \\ 🧮\"/>target<text:bookmark-end text:name=\"a &quot; \\ 🧮\"/></text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var name = (string?)Read(zip, "word/document.xml").Descendants(W + "bookmarkStart").Single().Attribute(W + "name");
            var field = Assert.Single(DocumentFields.Read(path).Values); Assert.Equal(operation + " " + name + suffix + " \\* MERGEFORMAT", field.Instruction); Assert.Equal("cached", field.Result);
            Assert.DoesNotContain('"', field.Instruction); Assert.DoesNotContain("🧮", field.Instruction);
        });
    }

    [Fact]
    public async Task NoteFieldsCreateReferencedCallSiteBookmarksWithoutChangingNoteBodies()
    {
        using var input = Package("<text:p><text:note-ref text:ref-name=\"n\" text:note-class=\"footnote\" text:reference-format=\"text\">1</text:note-ref> " + TextDocumentNoteTests.Note("footnote", "1", "<text:p>note body</text:p>", "text:id=\"n\"") + "</text:p>", "", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var main = Read(zip, "word/document.xml"); var bookmark = main.Descendants(W + "bookmarkStart").Single();
            Assert.Contains(main.Descendants(W + "footnoteReference").Single(), bookmark.ElementsAfterSelf().SelectMany(e => e.Descendants(W + "footnoteReference")));
            Assert.Equal("NOTEREF " + (string?)bookmark.Attribute(W + "name") + " \\* MERGEFORMAT", Assert.Single(DocumentFields.Read(path).Values).Instruction);
            Assert.Equal("note body", Text(Read(zip, "word/footnotes.xml").Root ?? throw new InvalidDataException()));
        });
    }

    [Fact]
    public async Task FieldsComposeWithHyperlinksSpansAndBoldResultFormatting()
    {
        using var input = Package("<text:p><text:a xlink:href=\"https://example.invalid/field\"><text:span text:style-name=\"B\">page <text:page-number>1</text:page-number></text:span></text:a> tail</text:p>", "<style:style style:name=\"B\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style>", "");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var xml = Read(zip, "word/document.xml"); var result = xml.Descendants(W + "t").Single(t => t.Value == "1");
            Assert.Equal("1", (string?)result.Parent?.Element(W + "rPr")?.Element(W + "b")?.Attribute(W + "val")); Assert.Single(result.Ancestors(W + "hyperlink")); Assert.Empty(DocumentFields.Read(path).Errors);
        });
    }

    [Theory]
    [InlineData("<text:page-number text:fixed=\"yes\">1</text:page-number>")]
    [InlineData("<text:page-number text:page-adjust=\"1x\">1</text:page-number>")]
    [InlineData("<text:page-number text:select-page=\"last\">1</text:page-number>")]
    [InlineData("<text:page-number><text:span>x</text:span></text:page-number>")]
    [InlineData("<text:bookmark-ref text:reference-format=\"other\">x</text:bookmark-ref>")]
    public async Task MalformedFieldsFailWithCleanup(string field)
    { using var input = Package("<text:p>" + field + "</text:p>", "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("<text:page-number text:page-adjust=\"1\"> cached  value </text:page-number>")]
    [InlineData("<text:page-number text:select-page=\"next\"> cached  value </text:page-number>")]
    [InlineData("<text:page-count style:num-format=\"unsupported\"> cached  value </text:page-count>")]
    [InlineData("<text:bookmark-ref text:ref-name=\"missing\"> cached  value </text:bookmark-ref>")]
    [InlineData("<text:bookmark-ref text:reference-format=\"number\"> cached  value </text:bookmark-ref>")]
    public async Task UnmappedFieldBehaviorRequiresLossPermissionAndRetainsLiteralCache(string field)
    {
        using var input = Package("<text:p>" + field + "</text:p>", "", ""); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path => { Assert.Empty(DocumentFields.Read(path).Values); using var zip = ZipFile.OpenRead(path); Assert.Equal(" cached  value ", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException())); });
    }
}

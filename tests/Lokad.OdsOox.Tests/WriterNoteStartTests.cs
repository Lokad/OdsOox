using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.MetadataTestPackages;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class WriterNoteStartFixture() : SemanticFeatureFixture("writer-note-starts.odt.xml",
    "features/writer-note-starts-expectations.json", ["notes", "numbering"]);

public sealed class WriterNoteStartTests(WriterNoteStartFixture fixture) : IClassFixture<WriterNoteStartFixture>
{
    private const string Writer = "LibreOffice/26.8.2.2";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("note-body", "notes")]
    [InlineData("section-start", "numbering")]
    [InlineData("live-settings-start", "numbering")]
    public Task NoteContentAndNumberingAreIndependentlyChecked(string change, string fails)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                if (change == "live-settings-start")
                {
                    var settings = Read(zip, "word/settings.xml");
                    ChangeStart(settings, "endnotePr", 2);
                    NativeDocumentMutation.RedirectRelatedPart(zip, "word/document.xml", "word/settings.xml",
                        "word/alternate-settings.xml", "settings", settings);
                }
                else
                {
                    var part = change == "note-body" ? "word/footnotes.xml" : "word/document.xml";
                    var document = Read(zip, part);
                    if (change == "note-body")
                    { document.Descendants(W + "t").Single(e => e.Value == "First footnote.").Value = "Edited footnote."; }
                    else { ChangeStart(document, "footnotePr", 4); }
                    zip.GetEntry(part)?.Delete();
                    using var stream = zip.CreateEntry(part).Open();
                    document.Save(stream);
                }
            }
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var intent in new[] { "notes", "numbering" })
            {
                Assert.Equal(intent == fails, ContentExpectations.Check(path, expected, intent).Count != 0);
            }
        });

    [Theory]
    [InlineData(Writer, "document", "0", "0", 1, 1)]
    [InlineData(Writer, "document", null, null, 1, 1)]
    [InlineData(Writer, "document", "32767", " +0002 ", 32768, 3)]
    [InlineData(Writer, "page", "5", "3", 1, 4)]
    [InlineData(null, "page", "5", "0", 5, 0)]
    [InlineData("OtherEditor + LibreOffice/26.8.2.2", "document", "0", "2", 0, 2)]
    public async Task ExplicitOffsetsApplyOnlyToActiveWriterNumbering(string? generator, string restart,
        string? footnoteStart, string? endnoteStart, int expectedFootnote, int expectedEndnote)
    {
        using var input = Source(generator, restart, footnoteStart, endnoteStart);
        var bytes = await ConvertBytes(input);
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var part in new[] { "word/settings.xml", "word/document.xml" })
            {
                var document = Read(zip, part);
                var footnote = document.Descendants(W + "footnotePr").Single();
                var endnote = document.Descendants(W + "endnotePr").Single();
                Assert.Equal(expectedFootnote, (int?)footnote.Element(W + "numStart")?.Attribute(W + "val"));
                Assert.Equal(expectedEndnote, (int?)endnote.Element(W + "numStart")?.Attribute(W + "val"));
                Assert.Equal(restart == "page" ? "eachPage" : "continuous", (string?)footnote.Element(W + "numRestart")?.Attribute(W + "val"));
            }
        });
    }

    [Theory]
    [InlineData("I", "6", "upperRoman", 7, false)]
    [InlineData("i", "4", "lowerRoman", 5, false)]
    [InlineData("1", "2", "decimal", 3, true)]
    public async Task FutureEndnoteNumberingUsesSectionPropertiesWithLossPermission(string sourceFormat, string offset,
        string nativeFormat, int start, bool hasFootnote)
    {
        using var source = Template(sourceFormat, offset, hasFootnote);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);
        var diagnostic = Assert.Single(strict.Diagnostics);
        Assert.Equal("styles.xml", diagnostic.Part);
        Assert.Contains("before inserting its first endnote", diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(diagnostic.Message, Assert.Single(lossy.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        await DocumentOutputAssertions.Inspect(output.ToArray(), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var main = Read(zip, "word/document.xml");
            var endnote = Assert.Single(main.Descendants(W + "sectPr").Elements(W + "endnotePr"));
            Assert.Equal(nativeFormat, (string?)endnote.Element(W + "numFmt")?.Attribute(W + "val"));
            Assert.Equal(start, (int?)endnote.Element(W + "numStart")?.Attribute(W + "val"));
            Assert.Equal("continuous", (string?)endnote.Element(W + "numRestart")?.Attribute(W + "val"));
            Assert.Empty(main.Descendants(W + "endnoteReference"));
            Assert.Null(zip.GetEntry("word/endnotes.xml"));
            if (hasFootnote)
            {
                Assert.Single(main.Descendants(W + "footnoteReference"));
                Assert.NotNull(zip.GetEntry("word/footnotes.xml"));
                Assert.Empty(Read(zip, "word/settings.xml").Descendants(W + "endnotePr"));
            }
            else
            {
                Assert.Null(zip.GetEntry("word/settings.xml"));
                Assert.Null(zip.GetEntry("word/footnotes.xml"));
            }
        });
    }

    [Fact]
    public async Task ExplicitDefaultEndnoteNumberingDoesNotAddUnusedProperties()
    {
        using var source = Template("i", "0", false);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Empty(Read(zip, "word/document.xml").Descendants(W + "endnotePr"));
            Assert.Null(zip.GetEntry("word/settings.xml"));
            Assert.Null(zip.GetEntry("word/endnotes.xml"));
        });
    }

    private static MemoryStream Template(string format, string offset, bool hasFootnote)
    {
        var footnote = hasFootnote ? TextDocumentNoteTests.Note("footnote", "1", "<text:p>Existing note.</text:p>", "") : "";
        var styles = $"""
            <office:styles>
              <text:notes-configuration text:note-class="endnote" style:num-format="{format}" text:start-value="{offset}"/>
            </office:styles>
            """;
        return WithMetadata(Package("<text:p>Body" + footnote + "</text:p>", "", styles), "<meta:generator>" + Writer + "</meta:generator>");
    }

    [Theory]
    [InlineData(UnsupportedContentHandling.Strict)]
    [InlineData(UnsupportedContentHandling.AllowLossy)]
    public async Task AnUnrepresentableWriterOffsetFailsWithAFormatLimit(UnsupportedContentHandling policy)
    {
        using var input = Source(Writer, "document", "2147483647", "0");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(
            input, output, new(policy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Source(string? generator, string restart, string? footnote, string? endnote)
    {
        const string body = """
            <text:p>Body<text:note text:note-class="footnote">
              <text:note-citation>1</text:note-citation><text:note-body><text:p>Foot.</text:p></text:note-body>
            </text:note><text:note text:note-class="endnote">
              <text:note-citation>1</text:note-citation><text:note-body><text:p>End.</text:p></text:note-body>
            </text:note></text:p>
            """;
        var styles = $"""
            <office:styles>
              <text:notes-configuration text:note-class="footnote" text:start-numbering-at="{restart}"{Start(footnote)}/>
              <text:notes-configuration text:note-class="endnote"{Start(endnote)}/>
            </office:styles>
            """;
        var input = Package(body, "", styles);
        return generator is null ? input : WithMetadata(input, "<meta:generator>" + generator + "</meta:generator>");

        static string Start(string? value) => value is null ? "" : $""" text:start-value="{value}" """;
    }

    private static void ChangeStart(XDocument document, string kind, int start)
        => document.Descendants(W + kind).Single().Element(W + "numStart")?.SetAttributeValue(W + "val", start);
}

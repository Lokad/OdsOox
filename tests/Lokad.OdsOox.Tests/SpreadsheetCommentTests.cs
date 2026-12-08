using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetCommentTests
{
    internal static readonly XNamespace S = SpreadsheetPrintTests.S;
    internal static readonly XNamespace V = "urn:schemas-microsoft-com:vml";
    internal static readonly XNamespace X = "urn:schemas-microsoft-com:office:excel";
    internal static string Note(string body, string attributes) => "<office:annotation xmlns:dc=\"http://purl.org/dc/elements/1.1/\" " + attributes + ">" + body + "</office:annotation>";
    internal static MemoryStream Source(string body, string styles, string row, string cell) =>
        SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + styles + "</office:automatic-styles>",
            "<table:table table:name=\"Notes\"><table:table-column table:number-columns-repeated=\"8\"/><table:table-row " + row + "><table:table-cell " + cell + ">" + body + "</table:table-cell></table:table-row></table:table>");
    internal static XDocument Notes(ZipArchive zip) => SpreadsheetConversionTests.ReadXml(zip, "xl/comments1.xml");
    internal static XDocument Shapes(ZipArchive zip) => SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/notes1.vml");

    [Fact]
    public async Task AnnotationTextStyleAppliesBeforeAnUnstyledParagraphDefault()
    {
        using var input = SpreadsheetStyleTests.Package("<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties fo:font-weight=\"normal\" fo:font-size=\"10pt\"/></style:default-style><style:style style:name=\"NoteBase\" style:family=\"paragraph\"><style:text-properties fo:font-weight=\"bold\" fo:font-size=\"16pt\"/></style:style></office:styles>", "",
            "<table:table table:name=\"Notes\"><table:table-column/><table:table-row><table:table-cell>"
            + Note("<text:p>note</text:p>", "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" draw:text-style-name=\"NoteBase\"")
            + "</table:table-cell></table:table-row></table:table>");
        await Check(input, zip =>
        {
            var notes = Notes(zip); Assert.Equal("1", (string?)notes.Descendants(S + "b").Single().Attribute("val"));
            Assert.Equal("16", (string?)notes.Descendants(S + "sz").Single().Attribute("val"));
        });
    }

    [Fact]
    public async Task NotesPicturesAndHyperlinksUseDistinctLiveWorksheetRelationships()
    {
        var note = Note("<text:p>note</text:p>", "");
        var body = "<table:table-row><table:table-cell office:value-type=\"string\">" + note
            + SpreadsheetImageTests.Frame("svg:width=\"1in\" svg:height=\"0.5in\"")
            + "<text:p><text:a xlink:href=\"https://example.invalid/\" xlink:type=\"simple\">linked</text:a></text:p></table:table-cell></table:table-row>";
        using var input = SpreadsheetImageTests.Source(SpreadsheetImageTests.Table(body), "", TextDocumentImageTests.Png, "image/png");
        await Check(input, zip =>
        {
            var sheet = SpreadsheetPrintTests.Sheet(zip); Assert.Single(sheet.Elements(S + "drawing")); Assert.Single(sheet.Elements(S + "legacyDrawing")); Assert.Single(sheet.Descendants(S + "hyperlink"));
            var links = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/_rels/sheet1.xml.rels");
            Assert.Equal(4, links.Root?.Elements().Count()); Assert.Equal("note", Notes(zip).Descendants(S + "t").Single().Value);
        });
    }

    [Fact]
    public async Task RichNoteAuthorsWhitespaceGeometryAndCellValuesRemainSeparate()
    {
        using var input = Source(Note("<dc:creator>Ada _x0041_ 🧮</dc:creator><text:p> A <text:span text:style-name=\"B\">bold</text:span><text:s text:c=\"2\"/>tail<text:tab/>tab<text:line-break/>line</text:p><text:p>second</text:p>",
            "office:display=\"true\" svg:x=\"1in\" svg:y=\"-0.5in\" svg:width=\"2in\" svg:height=\"1in\"")
            + "<text:p>cell only</text:p>", "<style:style style:name=\"B\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\" fo:color=\"#ab1234\"/></style:style>", "", "office:value-type=\"string\"");
        await Check(input, zip =>
        {
            var notes = Notes(zip); Assert.Equal("Ada _x005F_x0041_ 🧮", notes.Descendants(S + "author").Single().Value);
            Assert.Equal("A bold  tail\ttab\nline\nsecond", string.Concat(notes.Descendants(S + "t").Select(t => t.Value)));
            Assert.Equal("A1", (string?)notes.Descendants(S + "comment").Single().Attribute("ref"));
            Assert.Contains(notes.Descendants(S + "r"), r => r.Element(S + "t")?.Value == "bold" && (string?)r.Element(S + "rPr")?.Element(S + "b")?.Attribute("val") == "1");
            Assert.Contains(notes.Descendants(S + "color"), c => (string?)c.Attribute("rgb") == "FFAB1234");
            var shape = Shapes(zip).Descendants(V + "shape").Single(); var css = (string?)shape.Attribute("style") ?? "";
            Assert.Contains("margin-left:72pt", css); Assert.Contains("margin-top:-36.0pt", css); Assert.Contains("width:144pt", css); Assert.Contains("height:72pt", css);
            Assert.Equal("#ffffe1", (string?)shape.Attribute("fillcolor"));
            Assert.Single(shape.Descendants(X + "Visible")); Assert.Equal("0", shape.Descendants(X + "Column").Single().Value);
            Assert.Equal("cell only", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "t").Single().Value);
        });
    }

    [Fact]
    public async Task UniformJustifiedNoteParagraphsPreserveTheSharedHorizontalAlignmentStrictly()
    {
        using var source = JustifiedNote("Justified", "Justified");
        await Check(source, zip => CheckJustifiedNote(zip, "Justify"));
    }

    [Theory]
    [InlineData("Justified", "Right", "Justify")]
    [InlineData("Right", "Justified", "Right")]
    public async Task MixedJustifiedNoteParagraphsRequireLossPermissionAndKeepTheFirstAlignment(string first, string second, string native)
    {
        const string message = "Different paragraph alignments in one note have no native mapping; the first alignment is retained.";
        using var source = JustifiedNote(first, second);
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, strict, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(message, Assert.Single(sink.Diagnostics).Message);
        source.Position = 0;
        using var lossy = new MemoryStream();
        var warnings = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, lossy, new(UnsupportedContentHandling.AllowLossy), budget, warnings, CancellationToken.None);
        Assert.Equal(message, Assert.Single(warnings.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        lossy.Position = 0;
        await SpreadsheetFormulaTests.Validate(lossy);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read, true);
        CheckJustifiedNote(zip, native);
    }

    private static MemoryStream JustifiedNote(string first, string second)
        => Source(Note($"""
            <dc:creator>Author</dc:creator><text:p text:style-name="{first}">first</text:p><text:p text:style-name="{second}">second</text:p>
            """, "office:display=\"true\""), """
            <style:style style:name="Justified" style:family="paragraph"><style:paragraph-properties fo:text-align="justify"/></style:style>
            <style:style style:name="Right" style:family="paragraph"><style:paragraph-properties fo:text-align="right"/></style:style>
            """, "", "");

    private static void CheckJustifiedNote(ZipArchive zip, string horizontal)
    {
        var client = Assert.Single(Shapes(zip).Descendants(X + "ClientData"));
        Assert.Equal(horizontal, (string?)client.Element(X + "TextHAlign"));
        Assert.NotNull(client.Element(X + "Visible"));
        var comments = Notes(zip);
        Assert.Equal("Author", Assert.Single(comments.Descendants(S + "author")).Value);
        Assert.Equal("A1", (string?)Assert.Single(comments.Descendants(S + "comment")).Attribute("ref"));
        Assert.Equal("first\nsecond", string.Concat(comments.Descendants(S + "t").Select(text => text.Value)));
    }

    [Theory]
    [InlineData("Liberation Sans", "DejaVu Sans", 14, true)]
    [InlineData("Arial", "Arial", 10, false)]
    public Task CalcNoteKeepsItsInheritedWesternContinuationAfterAQualifiedPrefix(
        string prefixFace, string continuationFace, int continuationSize, bool retained) =>
        AssertCalcNoteWesternContinuationAsync(prefixFace, "suffix", continuationFace, continuationSize, retained);

    [Theory]
    [InlineData("révisé Łódź Švédská", true)]
    [InlineData("révisé 漢 אב", false)]
    [InlineData("Cafe\u0301", false)]
    [InlineData("é × ö", false)]
    public Task CalcNoteKeepsOnlyPrecomposedWesternLettersInItsPlainContinuation(string continuation, bool retained) =>
        AssertCalcNoteWesternContinuationAsync("Liberation Sans", continuation,
            retained ? "DejaVu Sans" : "Arial", retained ? 14 : 10, retained);

    private static async Task AssertCalcNoteWesternContinuationAsync(
        string prefixFace, string continuation, string continuationFace, int continuationSize, bool retained)
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        const string styles = """
            <office:styles>
              <style:style style:name="Default" style:family="graphic"/>
              <style:style style:name="Note" style:family="graphic" style:parent-style-name="Default">
                <style:text-properties fo:font-family="'DejaVu Sans'" fo:font-size="14pt"/>
              </style:style>
            </office:styles>
            """;
        var automatic = $$"""
            <office:automatic-styles>
              <style:style style:name="Caption" style:family="graphic" style:parent-style-name="Note"/>
              <style:style style:name="Prefix" style:family="text">
                <style:text-properties fo:font-family="'{{prefixFace}}'" fo:font-size="10pt"/>
              </style:style>
            </office:automatic-styles>
            """;
        var noteStyle = draw + " draw:style-name=\"Caption\"";
        using var source = SpreadsheetStyleTests.Package(styles, automatic, $"""
            <table:table table:name="Notes"><table:table-column table:number-columns-repeated="2"/>
              <table:table-row>
                <table:table-cell>{Note($"""<text:p><text:span text:style-name="Prefix">First </text:span>{continuation}</text:p>""", noteStyle)}</table:table-cell>
                <table:table-cell>{Note("<text:p>Uniform control</text:p>", noteStyle)}</table:table-cell>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        const string message = "The inherited Western face and size are retained on the note continuation. Later edits to the named graphic style do not update this XLSX note.";
        if (retained)
        {
            using var refused = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024);
            var strict = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                source, refused, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);
            source.Position = 0;
        }
        using var output = new MemoryStream();
        using var lossyBudget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), lossyBudget, sink, CancellationToken.None);
        if (retained) { Assert.Equal(message, Assert.Single(sink.Diagnostics).Message); }
        else { Assert.Empty(sink.Diagnostics); }
        Assert.Equal(0, lossyBudget.Current);
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Collection(Notes(zip).Descendants(S + "comment"),
            note => Assert.Collection(note.Descendants(S + "r"),
                run => CheckRun(run, "First ", prefixFace, "10"),
                run => CheckRun(run, continuation, continuationFace, continuationSize.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            note => CheckRun(Assert.Single(note.Descendants(S + "r")), "Uniform control", "Arial", "10"));

        static void CheckRun(XElement run, string text, string face, string size)
        {
            Assert.Equal(text, (string?)run.Element(S + "t"));
            var font = Assert.IsType<XElement>(run.Element(S + "rPr"));
            Assert.Equal(face, (string?)font.Element(S + "rFont")?.Attribute("val"));
            Assert.Equal(size, (string?)font.Element(S + "sz")?.Attribute("val"));
        }
    }

    [Theory]
    [InlineData(true, "100%", null)]
    [InlineData(false, "100%", null)]
    [InlineData(true, "50%", null)]
    [InlineData(true, "100%", "#a04010")]
    public async Task CalcNoteRetainsOnlyQualifiedInheritedContinuationColor(
        bool automaticPrefix, string opacity, string? directColor)
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        const string loext = "xmlns:loext=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\"";
        var prefixColor = automaticPrefix ? "style:use-window-font-color=\"true\"" : "";
        var continuation = directColor is null ? "suffix" : """<text:span text:style-name="Direct">suffix</text:span>""";
        var directStyle = directColor is null ? "" : $$"""
            <style:style style:name="Direct" style:family="text">
              <style:text-properties fo:color="{{directColor}}"/>
            </style:style>
            """;
        using var source = SpreadsheetStyleTests.Package($$"""
            <office:styles>
              <style:style style:name="Default" style:family="graphic"/>
              <style:style style:name="Note" style:family="graphic" style:parent-style-name="Default">
                <style:text-properties {{loext}} fo:font-family="'DejaVu Sans'" fo:font-size="14pt"
                  fo:color="#2050a0" loext:opacity="{{opacity}}"/>
              </style:style>
            </office:styles>
            """, $$"""
            <office:automatic-styles>
              <style:style style:name="Caption" style:family="graphic" style:parent-style-name="Note"/>
              <style:style style:name="Prefix" style:family="text">
                <style:text-properties fo:font-family="'Liberation Sans'" fo:font-size="10pt" {{prefixColor}}/>
              </style:style>
              {{directStyle}}
            </office:automatic-styles>
            """, $$"""
            <table:table table:name="Notes"><table:table-row>
              <table:table-cell>{{Note($"""<text:p><text:span text:style-name="Prefix">First </text:span>{continuation}</text:p>""",
                  draw + " draw:style-name=\"Caption\"")}}</table:table-cell>
            </table:table-row></table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        var useNativeColor = automaticPrefix && opacity == "100%" && directColor is null;
        const string message = "The inherited Western face, size and color are retained on the note continuation. Later edits to the named graphic style do not update this XLSX note.";
        if (useNativeColor)
        {
            using var refused = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024);
            var strict = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                source, refused, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(message, Assert.Single(strict.Diagnostics).Message);
            source.Position = 0;
        }
        using var output = new MemoryStream();
        using var lossyBudget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), lossyBudget, sink, CancellationToken.None);
        if (useNativeColor) { Assert.Equal(message, Assert.Single(sink.Diagnostics).Message); }
        else if (opacity == "50%") { Assert.Contains("opacity", Assert.Single(sink.Diagnostics).Message); }
        else { Assert.Empty(sink.Diagnostics); }
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Collection(Notes(zip).Descendants(S + "r"),
            lead =>
            {
                Assert.Equal("First ", (string?)lead.Element(S + "t"));
                Assert.Equal(automaticPrefix ? "1" : null, (string?)lead.Element(S + "rPr")?.Element(S + "color")?.Attribute("auto"));
            },
            suffix =>
            {
                Assert.Equal("suffix", (string?)suffix.Element(S + "t"));
                Assert.Equal(useNativeColor ? "DejaVu Sans" : "Arial",
                    (string?)suffix.Element(S + "rPr")?.Element(S + "rFont")?.Attribute("val"));
                Assert.Equal(useNativeColor ? "FF2050A0" : directColor is null ? null : "FFA04010",
                    (string?)suffix.Element(S + "rPr")?.Element(S + "color")?.Attribute("rgb"));
            });
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, false)]
    public async Task CalcNoteRetainsInheritedBoldAndItalicAfterExplicitRegularPrefix(
        bool bold, bool italic, bool painted, bool resets)
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        var owner = (bold ? " fo:font-weight=\"bold\"" : "") + (italic ? " fo:font-style=\"italic\"" : "")
            + (painted ? " fo:color=\"#2050a0\"" : "");
        var prefix = (bold && resets ? " fo:font-weight=\"normal\"" : "") + (italic ? " fo:font-style=\"normal\"" : "")
            + (painted ? " style:use-window-font-color=\"true\"" : "");
        using var source = SpreadsheetStyleTests.Package($$"""
            <office:styles>
              <style:style style:name="Default" style:family="graphic"/>
              <style:style style:name="Note" style:family="graphic" style:parent-style-name="Default">
                <style:text-properties fo:font-family="'DejaVu Sans'" fo:font-size="14pt"{{owner}}/>
              </style:style>
            </office:styles>
            """, $$"""
            <office:automatic-styles>
              <style:style style:name="Caption" style:family="graphic" style:parent-style-name="Note"/>
              <style:style style:name="Prefix" style:family="text">
                <style:text-properties fo:font-family="'Liberation Sans'" fo:font-size="10pt"{{prefix}}/>
              </style:style>
            </office:automatic-styles>
            """, $$"""
            <table:table table:name="Notes"><table:table-row>
              <table:table-cell>{{Note("""<text:p><text:span text:style-name="Prefix">First </text:span>suffix</text:p>""",
                  draw + " draw:style-name=\"Caption\"")}}</table:table-cell>
            </table:table-row></table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        if (resets)
        {
            var typography = painted ? "face, size, emphasis and color" : "face, size and emphasis";
            Assert.Equal($"The inherited Western {typography} are retained on the note continuation. Later edits to the named graphic style do not update this XLSX note.",
                Assert.Single(sink.Diagnostics).Message);
        }
        else { Assert.Empty(sink.Diagnostics); }
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Collection(Notes(zip).Descendants(S + "r"),
            lead => ReadNoteRun(lead, "First ", "Liberation Sans", "10", false, false, null),
            suffix => ReadNoteRun(suffix, "suffix", resets ? "DejaVu Sans" : "Arial", resets ? "14" : "10",
                resets && bold, resets && italic, painted ? "FF2050A0" : null));
    }

    [Theory]
    [InlineData("100%", false)]
    [InlineData("50%", false)]
    [InlineData("100%", true)]
    public async Task CalcNoteMiddleColorAndWeightOverrideKeepsOtherContinuationFormatting(string opacity, bool resetItalic)
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        const string loext = "xmlns:loext=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\"";
        var localItalic = resetItalic ? " fo:font-style=\"normal\"" : "";
        using var source = SpreadsheetStyleTests.Package("""
            <office:styles>
              <style:style style:name="Default" style:family="graphic"/>
              <style:style style:name="Note" style:family="graphic" style:parent-style-name="Default">
                <style:text-properties fo:font-family="'DejaVu Sans'" fo:font-size="14pt"
                  fo:font-weight="bold" fo:font-style="italic" fo:color="#2050a0"/>
              </style:style>
            </office:styles>
            """, $$"""
            <office:automatic-styles>
              <style:style style:name="Caption" style:family="graphic" style:parent-style-name="Note"/>
              <style:style style:name="Prefix" style:family="text">
                <style:text-properties fo:font-family="'Liberation Sans'" fo:font-size="10pt"
                  fo:font-weight="normal" fo:font-style="normal" style:use-window-font-color="true"/>
              </style:style>
              <style:style style:name="Local" style:family="text">
                <style:text-properties {{loext}} fo:color="#994020" loext:opacity="{{opacity}}" fo:font-weight="normal"{{localItalic}}/>
              </style:style>
            </office:automatic-styles>
            """, $$"""
            <table:table table:name="Notes"><table:table-row>
              <table:table-cell>{{Note("""<text:p><text:span text:style-name="Prefix">Native </text:span>o<text:span text:style-name="Local">wn</text:span>er note</text:p>""",
                  draw + " draw:style-name=\"Caption\"")}}</table:table-cell>
            </table:table-row></table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        var qualified = opacity == "100%" && !resetItalic;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        if (qualified)
        {
            Assert.Equal("The inherited Western face, size, emphasis and color are retained on the note continuation. Later edits to the named graphic style do not update this XLSX note.",
                Assert.Single(sink.Diagnostics).Message);
        }
        else if (opacity == "50%") { Assert.Contains("opacity", Assert.Single(sink.Diagnostics).Message); }
        else { Assert.Empty(sink.Diagnostics); }
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var face = qualified ? "DejaVu Sans" : "Arial";
        var size = qualified ? "14" : "10";
        var ownerColor = qualified ? "FF2050A0" : null;
        Assert.Collection(Notes(zip).Descendants(S + "r"),
            lead => ReadNoteRun(lead, "Native ", "Liberation Sans", "10", false, false, null),
            before => ReadNoteRun(before, "o", face, size, qualified, qualified, ownerColor),
            local => ReadNoteRun(local, "wn", face, size, false, qualified, "FF994020"),
            after => ReadNoteRun(after, "er note", face, size, qualified, qualified, ownerColor));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task CalcNoteRetainsIndependentColorAndItalicSpansWithInheritedTextBetween(bool colorFirst, bool separated)
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        const string named = """
            <office:styles>
              <style:style style:name="Default" style:family="graphic"/>
              <style:style style:name="Note" style:family="graphic" style:parent-style-name="Default">
                <style:text-properties fo:font-family="'DejaVu Sans'" fo:font-size="14pt"
                  fo:font-weight="bold" fo:font-style="italic" fo:color="#2050a0"/>
              </style:style>
            </office:styles>
            """;
        const string automatic = """
            <office:automatic-styles>
              <style:style style:name="Caption" style:family="graphic" style:parent-style-name="Note"/>
              <style:style style:name="Prefix" style:family="text">
                <style:text-properties fo:font-family="'Liberation Sans'" fo:font-size="10pt"
                  fo:font-weight="normal" fo:font-style="normal" style:use-window-font-color="true"/>
              </style:style>
              <style:style style:name="Color" style:family="text">
                <style:text-properties fo:color="#994020" fo:font-weight="normal"/>
              </style:style>
              <style:style style:name="Italic" style:family="text">
                <style:text-properties fo:font-style="normal"/>
              </style:style>
            </office:automatic-styles>
            """;
        var first = colorFirst ? "Color" : "Italic";
        var second = colorFirst ? "Italic" : "Color";
        var middle = separated ? "er " : "";
        var text = $"""
            <text:p><text:span text:style-name="Prefix">Native </text:span>o<text:span text:style-name="{first}">wn</text:span>{middle}<text:span text:style-name="{second}">no</text:span>te</text:p>
            """;
        using var source = SpreadsheetStyleTests.Package(named, automatic, $$"""
            <table:table table:name="Notes"><table:table-row>
              <table:table-cell>{{Note(text, draw + " draw:style-name=\"Caption\"")}}</table:table-cell>
            </table:table-row></table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        if (separated)
        {
            Assert.Equal("The inherited Western face, size, emphasis and color are retained on the note continuation. Later edits to the named graphic style do not update this XLSX note.",
                Assert.Single(sink.Diagnostics).Message);
        }
        else { Assert.Empty(sink.Diagnostics); }
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var runs = Notes(zip).Descendants(S + "r").ToArray();
        Assert.Equal(separated ? 6 : 5, runs.Length);
        ReadNoteRun(runs[0], "Native ", "Liberation Sans", "10", false, false, null);
        var face = separated ? "DejaVu Sans" : "Arial";
        var size = separated ? "14" : "10";
        var inheritedColor = separated ? "FF2050A0" : null;
        ReadNoteRun(runs[1], "o", face, size, separated, separated, inheritedColor);
        ReadNoteRun(runs[2], "wn", face, size, separated && !colorFirst, separated && colorFirst,
            colorFirst ? "FF994020" : inheritedColor);
        if (separated) { ReadNoteRun(runs[3], "er ", face, size, true, true, inheritedColor); }
        ReadNoteRun(runs[^2], "no", face, size, separated && colorFirst, separated && !colorFirst,
            colorFirst ? inheritedColor : "FF994020");
        ReadNoteRun(runs[^1], "te", face, size, separated, separated, inheritedColor);
    }

    [Theory]
    [InlineData("a<text:line-break/>b", "a\nb", true)]
    [InlineData("a</text:p><text:p>b", "a\nb", false)]
    [InlineData("a<text:line-break/><text:line-break/>b", "a\n\nb", false)]
    [InlineData("<text:line-break/>ab", "\nab", false)]
    [InlineData("a<text:tab/>b", "a\tb", false)]
    public async Task CalcNoteRetainsInheritedContinuationAcrossOneDirectInteriorSoftBreak(
        string continuation, string storedText, bool retained)
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        var body = $"""<text:p><text:span text:style-name="Prefix">Native </text:span>{continuation}</text:p>""";
        using var source = SpreadsheetStyleTests.Package("""
            <office:styles>
              <style:style style:name="Default" style:family="graphic"/>
              <style:style style:name="Note" style:family="graphic" style:parent-style-name="Default">
                <style:text-properties fo:font-family="'DejaVu Sans'" fo:font-size="14pt"/>
              </style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <style:style style:name="Caption" style:family="graphic" style:parent-style-name="Note"/>
              <style:style style:name="Prefix" style:family="text">
                <style:text-properties fo:font-family="'Liberation Sans'" fo:font-size="10pt"/>
              </style:style>
            </office:automatic-styles>
            """, $$"""
            <table:table table:name="Notes"><table:table-row>
              <table:table-cell>{{Note(body, draw + " draw:style-name=\"Caption\"")}}</table:table-cell>
            </table:table-row></table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        if (retained)
        {
            Assert.Equal("The inherited Western face and size are retained on the note continuation. Later edits to the named graphic style do not update this XLSX note.",
                Assert.Single(sink.Diagnostics).Message);
        }
        else { Assert.Empty(sink.Diagnostics); }
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Collection(Notes(zip).Descendants(S + "r"),
            lead => ReadNoteRun(lead, "Native ", "Liberation Sans", "10", false, false, null),
            suffix => ReadNoteRun(suffix, storedText, retained ? "DejaVu Sans" : "Arial", retained ? "14" : "10", false, false, null));
    }

    private static void ReadNoteRun(XElement run, string text, string name, string size, bool bold, bool italic, string? color)
    {
        Assert.Equal(text, (string?)run.Element(S + "t"));
        var font = Assert.IsType<XElement>(run.Element(S + "rPr"));
        Assert.Equal(name, (string?)font.Element(S + "rFont")?.Attribute("val"));
        Assert.Equal(size, (string?)font.Element(S + "sz")?.Attribute("val"));
        Assert.Equal(bold ? "1" : "0", (string?)font.Element(S + "b")?.Attribute("val"));
        Assert.Equal(italic ? "1" : "0", (string?)font.Element(S + "i")?.Attribute("val"));
        Assert.Equal(color, (string?)font.Element(S + "color")?.Attribute("rgb"));
    }

    [Fact]
    public async Task ResolvedOpaqueNoteFillPreservesInheritedAndExplicitColorsWithIndependentShadow()
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        using var source = SpreadsheetStyleTests.Package($"""
            <office:styles>
              <style:style {draw} style:name="Parent" style:family="graphic">
                <style:graphic-properties draw:fill="solid" draw:fill-color="#9463c7" {SpreadsheetNoteShadowTests.Properties}/>
              </style:style>
            </office:styles>
            """, $"""
            <office:automatic-styles>
              <style:style style:name="Inherited" style:family="graphic" style:parent-style-name="Parent"/>
              <style:style {draw} style:name="Restored" style:family="graphic" style:parent-style-name="Parent">
                <style:graphic-properties draw:fill="solid" draw:fill-color="#2aa876" draw:opacity="100%" draw:shadow="hidden"/>
              </style:style>
            </office:automatic-styles>
            """, $"""
            <table:table table:name="Notes"><table:table-column table:number-columns-repeated="2"/><table:table-row>
              <table:table-cell>{Note("<text:p>Inherited note</text:p>", draw + " draw:style-name=\"Inherited\"")}</table:table-cell>
              <table:table-cell>{Note("<text:p>Explicit note</text:p>", draw + " draw:style-name=\"Restored\"")}</table:table-cell>
            </table:table-row></table:table>
            """);
        await Check(source, zip =>
        {
            Assert.Collection(Notes(zip).Descendants(S + "comment"),
                e => CheckBody(e, "A1", "Inherited note"),
                e => CheckBody(e, "B1", "Explicit note"));
            Assert.Collection(Shapes(zip).Descendants(V + "shape"),
                e =>
                {
                    CheckShape(e, "0", "#9463c7 [80]");
                    var shadow = Assert.Single(e.Elements(V + "shadow"));
                    Assert.Equal("#204060", (string?)shadow.Attribute("color"));
                    Assert.Equal("0.75", (string?)shadow.Attribute("opacity"));
                    Assert.Equal("3pt,4pt", (string?)shadow.Attribute("offset"));
                },
                e =>
                {
                    CheckShape(e, "1", "#2aa876");
                    Assert.Empty(e.Elements(V + "shadow"));
                    Assert.Empty(e.Elements(V + "fill"));
                });
        });

        static void CheckBody(XElement comment, string address, string body)
        {
            Assert.Equal(address, (string?)comment.Attribute("ref"));
            Assert.Equal(body, Assert.Single(comment.Descendants(S + "t")).Value);
        }

        static void CheckShape(XElement shape, string column, string fill)
        {
            Assert.Equal(fill, (string?)shape.Attribute("fillcolor"));
            var client = Assert.Single(shape.Elements(X + "ClientData"));
            Assert.Equal("0", (string?)client.Element(X + "Row"));
            Assert.Equal(column, (string?)client.Element(X + "Column"));
        }
    }

    [Fact]
    public async Task BoundImplicitNoteFillUsesDeclaredOpacityAndResolvedRgb()
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        using var source = SpreadsheetStyleTests.Package($"""
            <office:styles>
              <style:default-style {draw} style:family="graphic">
                <style:graphic-properties draw:fill="none" draw:fill-color="#113355" draw:opacity="35%"/>
              </style:default-style>
              <style:style {draw} style:name="Tint" style:family="graphic">
                <style:graphic-properties draw:fill-color="#9463c7"/>
              </style:style>
            </office:styles>
            """, $"""
            <office:automatic-styles>
              <style:style style:name="Inherited" style:family="graphic" style:parent-style-name="Tint"/>
              <style:style {draw} style:name="Half" style:family="graphic">
                <style:graphic-properties draw:opacity="50%"/>
              </style:style>
              <style:style style:name="Plain" style:family="graphic"/>
            </office:automatic-styles>
            """, $"""
            <table:table table:name="Notes"><table:table-column table:number-columns-repeated="3"/><table:table-row>
              <table:table-cell>{StyledNote("Inherited")}</table:table-cell>
              <table:table-cell>{StyledNote("Half")}</table:table-cell>
              <table:table-cell>{StyledNote("Plain")}</table:table-cell>
            </table:table-row></table:table>
            """);
        await Check(source, zip => Assert.Collection(Shapes(zip).Descendants(V + "shape"),
            e => CheckFill(e, "#9463c7", null),
            e => CheckFill(e, "#113355", "0.5"),
            e => CheckFill(e, "#113355", null)));

        static string StyledNote(string style) => Note($"<text:p>{style}</text:p>", $"{draw} draw:style-name=\"{style}\"");
        static void CheckFill(XElement shape, string color, string? opacity)
        {
            Assert.Equal(color, (string?)shape.Attribute("fillcolor"));
            if (opacity is null) { Assert.Empty(shape.Elements(V + "fill")); }
            else { Assert.Equal(opacity, (string?)Assert.Single(shape.Elements(V + "fill")).Attribute("opacity")); }
        }
    }

    [Fact]
    public async Task UnboundNoteUsesDefaultEvenWithAnExplicitSolidGraphicFamilyDefault()
    {
        using var source = SpreadsheetStyleTests.Package("""
            <office:styles><style:default-style xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" style:family="graphic">
              <style:graphic-properties draw:fill="solid" draw:fill-color="#113355" draw:opacity="25%"/>
            </style:default-style></office:styles>
            """, "", """
            <table:table table:name="Notes"><table:table-column/><table:table-row><table:table-cell>
              <office:annotation><text:p>Unbound note</text:p></office:annotation>
            </table:table-cell></table:table-row></table:table>
            """);
        await Check(source, zip =>
        {
            var shape = Assert.Single(Shapes(zip).Descendants(V + "shape"));
            Assert.Equal("#ffffe1", (string?)shape.Attribute("fillcolor"));
            Assert.Empty(shape.Elements(V + "fill"));
        });
    }

    [Fact]
    public async Task StableSolidNoteOpacitiesRemainEditableRgbBackgrounds()
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        var opaqueFractions = new[] { "0", "0.25", "0.5", "0.75" };
        var styles = string.Concat(new[] { "0", "25", "50", "75" }.Select((opacity, i) => $"""
            <style:style style:name="Fill{i}" style:family="graphic" style:parent-style-name="Base" {draw}>
              <style:graphic-properties draw:opacity="{opacity}%"/>
            </style:style>
            """));
        var cells = string.Concat(opaqueFractions.Select((_, i) => "<table:table-cell>"
            + Note($"<text:p>Note {i}</text:p>", $"{draw} draw:style-name=\"Fill{i}\"")
            + "</table:table-cell>"));
        using var source = SpreadsheetStyleTests.Package($"""
            <office:styles>
              <style:style {draw} style:name="Base" style:family="graphic">
                <style:graphic-properties draw:fill="solid" draw:fill-color="#9463c7" {SpreadsheetNoteShadowTests.Properties}/>
              </style:style>
            </office:styles>
            """, "<office:automatic-styles>" + styles + "</office:automatic-styles>",
            "<table:table table:name=\"Notes\"><table:table-column table:number-columns-repeated=\"4\"/><table:table-row>"
            + cells + "</table:table-row></table:table>");
        await Check(source, zip =>
        {
            var shapes = Shapes(zip).Descendants(V + "shape").ToArray();
            Assert.Equal(opaqueFractions.Length, shapes.Length);
            Assert.Equal(new[] { "A1", "B1", "C1", "D1" }, Notes(zip).Descendants(S + "comment").Select(e => (string?)e.Attribute("ref")));
            Assert.Equal(new[] { "Note 0", "Note 1", "Note 2", "Note 3" }, Notes(zip).Descendants(S + "t").Select(e => e.Value));
            for (var i = 0; i < shapes.Length; i++)
            {
                var shape = shapes[i];
                Assert.Equal("#9463c7 [80]", (string?)shape.Attribute("fillcolor"));
                Assert.Null(shape.Attribute("filled"));
                var fill = Assert.Single(shape.Elements(V + "fill"));
                Assert.Equal("solid", (string?)fill.Attribute("type"));
                Assert.Equal(opaqueFractions[i], (string?)fill.Attribute("opacity"));
                Assert.Equal("#204060", (string?)Assert.Single(shape.Elements(V + "shadow")).Attribute("color"));
                Assert.Equal(i.ToString(System.Globalization.CultureInfo.InvariantCulture), shape.Descendants(X + "Column").Single().Value);
            }
        });
    }

    [Theory]
    [InlineData("draw:fill=\"none\" draw:fill-color=\"#2aa876\"", true)]
    [InlineData("draw:fill=\"solid\" draw:fill-color=\"#2aa876\" draw:opacity=\"35%\"", false)]
    [InlineData("draw:fill=\"solid\" draw:fill-color=\"#2aa876\" draw:opacity=\"25.001%\"", false)]
    [InlineData("draw:opacity=\"35%\" draw:fill-color=\"#2aa876\"", false)]
    [InlineData("draw:opacity=\"50%\"", false)]
    public async Task UnqualifiedRetainedNoteFillRequiresLossPermission(string properties, bool disabled)
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        var style = $"""
            <style:style {draw} style:name="Note" style:family="graphic">
              <style:graphic-properties {properties}/>
            </style:style>
            """;
        using var source = Source(Note("<text:p>Note</text:p>", draw + " draw:style-name=\"Note\""), style, "", "");
        using var rejected = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, rejected, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var diagnostic = Assert.Single(strict.Diagnostics);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, diagnostic.Code);
        Assert.Equal(ConversionDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(disabled
            ? "A disabled annotation background has no qualified Excel mapping; the note uses the default fill."
            : "This annotation background opacity has no qualified Excel mapping; the note uses the default fill.", diagnostic.Message);
        Assert.Equal("content.xml", diagnostic.Part);
        Assert.Equal("Notes", diagnostic.Sheet);
        Assert.Equal("A1", diagnostic.Cell);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        using var target = new MemoryStream();
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(lossy.Diagnostics));
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(target);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var shape = Assert.Single(Shapes(zip).Descendants(V + "shape"));
        Assert.Equal("#ffffe1", (string?)shape.Attribute("fillcolor"));
        Assert.Null(shape.Attribute("filled"));
        Assert.Empty(shape.Elements(V + "fill"));
        Assert.Equal("Note", Assert.Single(Notes(zip).Descendants(S + "t")).Value);
    }

    [Fact]
    public async Task CalcNoteKeepsOnlyLocalOpaqueRectangleOutlineJoins()
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        var styles = $$"""
            <office:styles {{draw}}>
              <style:style style:name="Default" style:family="graphic"/>
              <style:style style:name="Note" style:family="graphic" style:parent-style-name="Default">
                <style:graphic-properties draw:stroke-linejoin="round"/>
              </style:style>
            </office:styles>
            """;
        const string outline = """svg:stroke-width="1.6mm" svg:stroke-color="#000000" draw:marker-start="" """;
        var cases = new (string Name, string Stroke, string Opacity, string Properties, string Attributes, string? Join, string? Rgb)[]
        {
            ("Round", "solid", "100%", """draw:stroke-linejoin="round" """, "", "round", null),
            ("Bevel", "solid", "100%", """draw:stroke-linejoin="bevel" """, "", "bevel", null),
            ("Miter", "solid", "100%", """draw:stroke-linejoin="miter" """, "", "miter", null),
            ("Partial", "solid", "75%", """draw:stroke-linejoin="bevel" """, "", null, null),
            ("Shadow", "solid", "100%", """draw:stroke-linejoin="bevel" draw:shadow="visible" draw:shadow-color="#663344" draw:shadow-offset-x="1mm" draw:shadow-offset-y="1mm" """, "", null, null),
            ("Disabled", "none", "100%", """draw:stroke-linejoin="bevel" """, "", null, null),
            ("Inherited", "solid", "100%", "", "", null, null),
            ("Radius", "solid", "100%", """draw:stroke-linejoin="round" """, """draw:corner-radius="3mm" """, null, null),
            ("Purple", "solid", "100%", """draw:stroke-linejoin="miter" """, "", "miter", "#5d2094"),
            ("Green", "solid", "100%", """draw:stroke-linejoin="round" """, "", "round", "#15844d"),
            ("Tint", "solid", "75%", """draw:stroke-linejoin="round" """, "", null, "#5d2094"),
            ("ColoredBevel", "solid", "100%", """draw:stroke-linejoin="bevel" """, "", null, "#5d2094"),
            ("ColoredShadow", "solid", "100%", """draw:stroke-linejoin="miter" draw:shadow="visible" draw:shadow-color="#663344" """, "", null, "#5d2094"),
            ("ColoredRadius", "solid", "100%", """draw:stroke-linejoin="miter" """, """draw:corner-radius="3mm" """, null, "#5d2094"),
            ("ColoredNoLocalJoin", "solid", "100%", "", "", null, "#5d2094"),
            ("ColoredDisabled", "none", "100%", """draw:stroke-linejoin="miter" """, "", null, "#5d2094")
        };
        var local = string.Concat(cases.Select(item => $"""
            <style:style style:name="{item.Name}" style:family="graphic" style:parent-style-name="Note">
              <style:graphic-properties svg:stroke-opacity="{item.Opacity}" draw:stroke="{item.Stroke}" {outline.Replace("#000000", item.Rgb ?? "#000000", StringComparison.Ordinal)} {item.Properties}/>
            </style:style>
            """));
        var notes = string.Concat(cases.Select(item => "<table:table-cell>" +
            Note($"<text:p>{item.Name}</text:p>", $"""{draw} draw:style-name="{item.Name}" {item.Attributes}""") +
            "</table:table-cell>"));
        using var source = SpreadsheetStyleTests.Package(styles, $"<office:automatic-styles {draw}>" + local + "</office:automatic-styles>",
            $"""
            <table:table table:name="Notes"><table:table-column table:number-columns-repeated="{cases.Length}"/>
              <table:table-row>{notes}</table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var target = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(cases.Length, sink.Diagnostics.Count(diagnostic => diagnostic.Message.Contains("stroke-opacity", StringComparison.Ordinal)));
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(target);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var shapes = Shapes(zip).Descendants(V + "shape").ToArray();
        Assert.Equal(cases.Length, shapes.Length);
        Assert.Equal(cases.Select(item => item.Join),
            shapes.Select(shape => (string?)shape.Element(V + "stroke")?.Attribute("joinstyle")));
        for (var index = 0; index < shapes.Length; index++)
        {
            var item = cases[index];
            var shape = shapes[index];
            var colored = item.Rgb is not null && item.Join is not null;
            Assert.Equal(colored ? item.Rgb : null, (string?)shape.Attribute("strokecolor"));
            Assert.Equal(colored ? "1.6mm" : null, (string?)shape.Attribute("strokeweight"));
            Assert.Equal(colored ? "t" : item.Stroke == "none" ? "f" : null, (string?)shape.Attribute("stroked"));
            if (colored) { Assert.Null(shape.Element(V + "stroke")?.Attribute("weight")); }
        }
        Assert.Equal(5, sink.Diagnostics.Count(diagnostic =>
            diagnostic.Message.Contains("A nonblack solid annotation outline", StringComparison.Ordinal)));
        Assert.Equal("f", (string?)shapes[5].Attribute("stroked"));
        Assert.Equal("#663344", (string?)shapes[4].Element(V + "shadow")?.Attribute("color"));
        Assert.Equal(cases.Select(item => item.Name), Notes(zip).Descendants(S + "t").Select(node => node.Value));

        source.Position = 0;
        using var refused = new MemoryStream();
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, refused, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("stroke-opacity", Assert.Single(strict.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("bevel", "bevel")]
    [InlineData("miter", "miter")]
    [InlineData("round", null)]
    public async Task CalcNoteCopiesOnlyNondefaultInheritedOutlineJoin(string ownerJoin, string? inheritedJoin)
    {
        const string draw = """xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" """;
        const string outline = """svg:stroke-width="1.6mm" svg:stroke-color="#000000" draw:stroke="solid" draw:marker-start="" """;
        const string ownerLoss = "The inherited annotation outline join is retained on this note. Edits to the named graphic style do not update the XLSX note.";
        var styles = $$"""
            <office:styles {{draw}}>
              <style:style style:name="Default" style:family="graphic"/>
              <style:style style:name="Note" style:family="graphic" style:parent-style-name="Default">
                <style:graphic-properties draw:stroke-linejoin="{{ownerJoin}}"/>
              </style:style>
            </office:styles>
            """;
        var automatic = $$"""
            <office:automatic-styles {{draw}}>
              <style:style style:name="Inherit" style:family="graphic" style:parent-style-name="Note">
                <style:graphic-properties svg:stroke-opacity="100%" {{outline}}/>
              </style:style>
              <style:style style:name="Override" style:family="graphic" style:parent-style-name="Note">
                <style:graphic-properties svg:stroke-opacity="100%" {{outline}} draw:stroke-linejoin="round"/>
              </style:style>
              <style:style style:name="Transparent" style:family="graphic" style:parent-style-name="Note">
                <style:graphic-properties svg:stroke-opacity="75%" {{outline}}/>
              </style:style>
            </office:automatic-styles>
            """;
        string Cell(string role) => "<table:table-cell>" +
            Note($"<text:p>{role}</text:p>", $"""{draw} draw:style-name="{role}" """) +
            "</table:table-cell>";
        using var source = SpreadsheetStyleTests.Package(styles, automatic, $"""
            <table:table table:name="Notes"><table:table-column table:number-columns-repeated="3"/>
              <table:table-row>{Cell("Inherit")}{Cell("Override")}{Cell("Transparent")}</table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var target = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warnings = sink.Diagnostics.Where(diagnostic => diagnostic.Message == ownerLoss).ToArray();
        if (inheritedJoin is null) { Assert.Empty(warnings); }
        else { Assert.Equal("A1", Assert.Single(warnings).Cell); }
        Assert.Equal(3, sink.Diagnostics.Count(diagnostic => diagnostic.Message.Contains("stroke-opacity", StringComparison.Ordinal)));
        await SpreadsheetFormulaTests.Validate(target);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        Assert.Equal(new[] { inheritedJoin, "round", null },
            Shapes(zip).Descendants(V + "shape").Select(shape => (string?)shape.Element(V + "stroke")?.Attribute("joinstyle")));
        Assert.Equal(new[] { "Inherit", "Override", "Transparent" }, Notes(zip).Descendants(S + "t").Select(node => node.Value));

        source.Position = 0;
        using var refused = new MemoryStream();
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, refused, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("stroke-opacity", Assert.Single(strict.Diagnostics).Message);
        Assert.Equal(0, refused.Length);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcCopiesOpaqueNamedOutlineColorWithoutClaimingLiveOwner()
    {
        const string draw = """xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" """;
        const string stroke = """svg:stroke-width="1.6mm" draw:marker-start="" """;
        const string detached = "The inherited annotation outline color is retained on this note. Edits to the named graphic style do not update the XLSX note.";
        var styles = $$"""
            <office:styles {{draw}}>
              <style:style style:name="Default" style:family="graphic"/>
              <style:style style:name="Note" style:family="graphic" style:parent-style-name="Default">
                <style:graphic-properties draw:stroke="solid" svg:stroke-color="#5d2094"/>
              </style:style>
            </office:styles>
            """;
        var cases = new (string Name, string Stroke, string Opacity, string Join, string Extra, string? Rgb)[]
        {
            ("Miter", "solid", "100%", "miter", "", "#5d2094"),
            ("Round", "solid", "100%", "round", "", "#5d2094"),
            ("Override", "solid", "100%", "round", """svg:stroke-color="#15844d" """, "#15844d"),
            ("Disabled", "none", "100%", "round", "", null),
            ("Transparent", "solid", "0%", "round", "", null),
            ("Tint", "solid", "50%", "round", "", null),
            ("Bevel", "solid", "100%", "bevel", "", null),
            ("Shadow", "solid", "100%", "miter", """draw:shadow="visible" draw:shadow-color="#663344" """, null)
        };
        var local = string.Concat(cases.Select(item => $$"""
            <style:style style:name="{{item.Name}}" style:family="graphic" style:parent-style-name="Note">
              <style:graphic-properties svg:stroke-opacity="{{item.Opacity}}" {{stroke}} draw:stroke="{{item.Stroke}}"
                draw:stroke-linejoin="{{item.Join}}" {{item.Extra}}/>
            </style:style>
            """));
        var notes = string.Concat(cases.Select(item => "<table:table-cell>" +
            Note($"<text:p>{item.Name}</text:p>", $"""{draw} draw:style-name="{item.Name}" """) +
            "</table:table-cell>"));
        using var source = SpreadsheetStyleTests.Package(styles, $"<office:automatic-styles {draw}>{local}</office:automatic-styles>",
            $"""
            <table:table table:name="Notes"><table:table-column table:number-columns-repeated="{cases.Length}"/>
              <table:table-row>{notes}</table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var target = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(new[] { "A1", "B1" }, sink.Diagnostics.Where(diagnostic => diagnostic.Message == detached).Select(diagnostic => diagnostic.Cell));
        Assert.Equal(new[] { "F1", "G1", "H1" }, sink.Diagnostics.Where(diagnostic =>
            diagnostic.Message.Contains("A nonblack solid annotation outline", StringComparison.Ordinal)).Select(diagnostic => diagnostic.Cell));
        Assert.Equal(cases.Length, sink.Diagnostics.Count(diagnostic => diagnostic.Message.Contains("stroke-opacity", StringComparison.Ordinal)));
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(target);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var shapes = Shapes(zip).Descendants(V + "shape").ToArray();
        Assert.Equal(cases.Select(item => item.Rgb), shapes.Select(shape => (string?)shape.Attribute("strokecolor")));
        Assert.Equal(cases.Select(item => item.Rgb is null ? null : item.Join),
            shapes.Select(shape => (string?)shape.Element(V + "stroke")?.Attribute("joinstyle")));
        Assert.Equal(cases.Select(item => item.Rgb is null ? null : "1.6mm"), shapes.Select(shape => (string?)shape.Attribute("strokeweight")));
        Assert.Equal("f", (string?)shapes[3].Attribute("stroked"));
        Assert.Equal(cases.Select(item => item.Name), Notes(zip).Descendants(S + "t").Select(node => node.Value));

        source.Position = 0;
        using var refused = new MemoryStream();
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, refused, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("stroke-opacity", Assert.Single(strict.Diagnostics).Message);
        Assert.Equal(0, refused.Length);
    }

    [Theory]
    [InlineData("direct", true)]
    [InlineData("parent", true)]
    [InlineData("family", true)]
    [InlineData("reset", false)]
    [InlineData("unbound", false)]
    [InlineData("unused", false)]
    public async Task OnlyActivePositivePaddingOnBoundNotesRequiresLossPermission(string source, bool diagnosed)
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        const string padding = "fo:padding-bottom=\"0.15in\"";
        var defaults = source is "family" or "unbound"
            ? $"<style:default-style style:family=\"graphic\"><style:graphic-properties {padding}/></style:default-style>" : "";
        var parent = source is "parent" or "reset" or "unused"
            ? $"<style:style style:name=\"Parent\" style:family=\"graphic\"><style:graphic-properties {padding}/></style:style>" : "";
        var link = source is "parent" or "reset" ? "style:parent-style-name=\"Parent\"" : "";
        var local = source switch { "direct" => padding, "reset" => "fo:padding=\"0in\"", _ => "" };
        var automatic = $"<office:automatic-styles><style:style style:name=\"Caption\" style:family=\"graphic\" {link}><style:graphic-properties {local}/></style:style></office:automatic-styles>";
        var note = Note("<dc:creator>Ada</dc:creator><text:p>Editable note</text:p>", source == "unbound" ? "" : draw + " draw:style-name=\"Caption\"");
        using var input = SpreadsheetStyleTests.Package("<office:styles>" + defaults + parent + "</office:styles>", automatic,
            "<table:table table:name=\"Notes\"><table:table-column/><table:table-row><table:table-cell>" + note + "</table:table-cell></table:table-row></table:table>");
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var strict = new MemoryStream();
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        if (diagnosed)
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                input, strict, new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            var error = Assert.Single(strictSink.Diagnostics);
            Assert.Equal("Annotation text padding has no qualified Excel mapping; the native note uses its default insets.", error.Message);
            Assert.Equal("content.xml", error.Part); Assert.Equal("A1", error.Cell);
            input.Position = 0;
            var lossySink = new SpreadsheetConversionTests.DiagnosticSink(); using var lossy = new MemoryStream();
            await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, lossySink, CancellationToken.None);
            Assert.Equal(error with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(lossySink.Diagnostics));
            await CheckNote(lossy);
        }
        else
        {
            await SpreadsheetConverter.ConvertAsync(input, strict, new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None);
            Assert.Empty(strictSink.Diagnostics);
            await CheckNote(strict);
        }
        Assert.Equal(0, budget.Current);

        static async Task CheckNote(MemoryStream output)
        {
            await SpreadsheetFormulaTests.Validate(output);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            Assert.Equal("A1", (string?)Assert.Single(Notes(zip).Descendants(S + "comment")).Attribute("ref"));
            Assert.Equal("Editable note", Assert.Single(Notes(zip).Descendants(S + "t")).Value);
            Assert.Equal("Ada", Assert.Single(Notes(zip).Descendants(S + "author")).Value);
            Assert.Null(Assert.Single(Shapes(zip).Descendants(V + "textbox")).Attribute("inset"));
        }
    }

    [Fact]
    public async Task NoteVerticalAlignmentUsesResolvedGraphicStyleAndKeepsTopAsDefault()
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        var styles = $"""
            <style:style {draw} style:name="Top" style:family="graphic">
              <style:graphic-properties draw:textarea-vertical-align="top"/>
            </style:style>
            <style:style style:name="Inherited" style:family="graphic" style:parent-style-name="Center"/>
            <style:style {draw} style:name="Bottom" style:family="graphic" style:parent-style-name="Center">
              <style:graphic-properties draw:textarea-vertical-align="bottom"/>
            </style:style>
            """;
        var notes = new[] { null, "Top", "Inherited", "Bottom" }.Select((style, index) =>
            Note($"<dc:creator>Author</dc:creator><text:p>Note {index}</text:p>",
                style is null ? "" : $"{draw} office:display=\"true\" draw:style-name=\"{style}\""));
        var cells = string.Join("</table:table-cell><table:table-cell>", notes);
        using var source = SpreadsheetStyleTests.Package($"""
            <office:styles>
              <style:style {draw} style:name="Center" style:family="graphic">
                <style:graphic-properties draw:textarea-vertical-align="middle" draw:auto-grow-height="true"/>
              </style:style>
            </office:styles>
            """, "<office:automatic-styles>" + styles + "</office:automatic-styles>",
            "<table:table table:name=\"Notes\"><table:table-column table:number-columns-repeated=\"4\"/><table:table-row><table:table-cell>"
                + cells + "</table:table-cell></table:table-row></table:table>");
        await Check(source, zip =>
        {
            var shapes = Shapes(zip).Descendants(V + "shape").ToArray();
            Assert.Equal(["Top", "Top", "Center", "Bottom"], shapes.Select(s => s.Descendants(X + "TextVAlign").Single().Value));
            Assert.Empty(shapes[0].Descendants(X + "Visible"));
            Assert.Single(shapes[2].Descendants(X + "Visible"));
            Assert.Equal(["0", "1", "2", "3"], shapes.Select(s => s.Descendants(X + "Column").Single().Value));
            var comments = Notes(zip);
            Assert.Equal("Author", Assert.Single(comments.Descendants(S + "author")).Value);
            Assert.Equal(["Note 0", "Note 1", "Note 2", "Note 3"], comments.Descendants(S + "t").Select(t => t.Value));
        });
    }

    [Theory]
    [InlineData("middle", "false", "Center", "A fixed annotation height")]
    [InlineData("justify", "true", "Justify", "Vertical justification in annotations")]
    public async Task UnqualifiedNoteVerticalLayoutRequiresPermissionWhileKeepingTheNativeAlignment(
        string vertical, string grow, string native, string message)
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        var styles = $"""
            <style:style {draw} style:name="Note" style:family="graphic">
              <style:graphic-properties draw:textarea-vertical-align="{vertical}" draw:auto-grow-height="{grow}"/>
            </style:style>
            """;
        using var source = Source(Note("<text:p>Visible note</text:p>", $"{draw} draw:style-name=\"Note\" office:display=\"true\""), styles, "", "");
        using var rejected = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, rejected, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var diagnostic = Assert.Single(strict.Diagnostics);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, diagnostic.Code);
        Assert.Equal(ConversionDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.StartsWith(message, diagnostic.Message);
        Assert.Equal("content.xml", diagnostic.Part);
        Assert.Equal("Notes", diagnostic.Sheet);
        Assert.Equal("A1", diagnostic.Cell);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        using var target = new MemoryStream();
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(lossy.Diagnostics));
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(target);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        Assert.Equal(native, Assert.Single(Shapes(zip).Descendants(X + "TextVAlign")).Value);
        Assert.Single(Shapes(zip).Descendants(X + "Visible"));
        Assert.Equal("Visible note", Assert.Single(Notes(zip).Descendants(S + "t")).Value);
    }

    [Theory]
    [InlineData(true, "true", true)]
    [InlineData(true, "", true)]
    [InlineData(false, "", true)]
    [InlineData(true, "false", false)]
    [InlineData(true, "unused", false)]
    public async Task EffectiveNoteWidthGrowthRequiresPermissionWhileKeepingTheSavedBox(
        bool named, string local, bool diagnosed)
    {
        const string draw = """xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" """;
        var defaults = local is "" or "false"
            ? """<style:default-style style:family="graphic"><style:graphic-properties draw:auto-grow-width="true"/></style:default-style>""" : "";
        var unused = local == "unused"
            ? """<style:style style:name="Unused" style:family="graphic"><style:graphic-properties draw:auto-grow-width="true"/></style:style>""" : "";
        var growth = local is "true" or "false" ? $"""draw:auto-grow-width="{local}" """ : "";
        var binding = named ? $"""{draw} draw:style-name="Caption" """ : "";
        var note = Note("<dc:creator>Ada</dc:creator><text:p>Editable note</text:p>", $"""{binding} office:display="true" svg:width="144pt" svg:height="79pt" """);
        using var source = SpreadsheetStyleTests.Package($"<office:styles {draw}>{defaults}{unused}</office:styles>",
            $"""<office:automatic-styles {draw}><style:style style:name="Caption" style:family="graphic"><style:graphic-properties {growth}/></style:style></office:automatic-styles>""",
            "<table:table table:name=\"Notes\"><table:table-column/><table:table-row><table:table-cell>" + note + "</table:table-cell></table:table-row></table:table>");
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var strict = new MemoryStream();
        var errorSink = new SpreadsheetConversionTests.DiagnosticSink();
        if (diagnosed)
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                source, strict, new(UnsupportedContentHandling.Strict), budget, errorSink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            var error = Assert.Single(errorSink.Diagnostics);
            Assert.Equal("Automatic annotation width has no qualified Excel mapping. The saved width is retained, and text edits may grow the note vertically.", error.Message);
            Assert.Equal(ConversionDiagnosticSeverity.Error, error.Severity);
            Assert.Equal("content.xml", error.Part); Assert.Equal("A1", error.Cell);

            source.Position = 0;
            using var lossy = new MemoryStream();
            var warningSink = new SpreadsheetConversionTests.DiagnosticSink();
            await SpreadsheetConverter.ConvertAsync(source, lossy, new(UnsupportedContentHandling.AllowLossy), budget, warningSink, CancellationToken.None);
            Assert.Equal(error with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(warningSink.Diagnostics));
            await SpreadsheetFormulaTests.Validate(lossy);
            using var zip = new ZipArchive(lossy, ZipArchiveMode.Read, true);
            var shape = Assert.Single(Shapes(zip).Descendants(V + "shape"));
            Assert.Contains("width:144pt;height:79pt;visibility:visible", (string?)shape.Attribute("style"), StringComparison.Ordinal);
            var comments = Notes(zip);
            Assert.Equal("A1", (string?)Assert.Single(comments.Descendants(S + "comment")).Attribute("ref"));
            Assert.Equal("Ada", Assert.Single(comments.Descendants(S + "author")).Value);
            Assert.Equal("Editable note", Assert.Single(comments.Descendants(S + "t")).Value);
        }
        else
        {
            await SpreadsheetConverter.ConvertAsync(source, strict, new(UnsupportedContentHandling.Strict), budget, errorSink, CancellationToken.None);
            Assert.Empty(errorSink.Diagnostics);
        }
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task DiscardedNotePaintDoesNotAddAnotherLossWarning()
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        const string style = $"""
            <style:style {draw} style:name="Disabled" style:family="graphic">
              <style:graphic-properties draw:fill="none"/>
            </style:style>
            """;
        using var source = Source(Note("<text:p>Retained</text:p>", "")
            + Note("<text:p>Discarded</text:p>", draw + " draw:style-name=\"Disabled\""), style, "", "");
        using var target = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Contains("Multiple annotations on one cell", Assert.Single(lossy.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        Assert.Equal("Retained", Assert.Single(Notes(zip).Descendants(S + "t")).Value);
    }

    [Fact]
    public async Task ComplexNoteFillKeepsItsSingleStylePropertyDiagnostic()
    {
        const string draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
        const string style = $"""
            <style:style {draw} style:name="Gradient" style:family="graphic">
              <style:graphic-properties draw:fill="gradient" draw:opacity="35%"/>
            </style:style>
            """;
        using var source = Source(Note("<text:p>Note</text:p>", draw + " draw:style-name=\"Gradient\""), style, "", "");
        using var target = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Contains("This source style property has no preservation mapping.", diagnostic.Message, StringComparison.Ordinal);
        Assert.Null(diagnostic.Cell);
    }

    [Fact]
    public async Task EmptyRepeatedNoteCellsExpandWithoutManufacturingCellValues()
    {
        using var input = Source(Note("<dc:creator>Ada</dc:creator><text:p/>", ""), "", "table:number-rows-repeated=\"2\"", "table:number-columns-repeated=\"3\"");
        await Check(input, zip =>
        {
            Assert.Equal(new[] { "A1", "B1", "C1", "A2", "B2", "C2" }, Notes(zip).Descendants(S + "comment").Select(e => (string?)e.Attribute("ref")));
            Assert.Single(Notes(zip).Descendants(S + "author")); var shapes = Shapes(zip).Descendants(V + "shape").ToArray();
            Assert.Equal(6, shapes.Length); Assert.Equal(6, shapes.Select(e => (string?)e.Attribute("id")).Distinct().Count()); Assert.Empty(shapes.Descendants(X + "Visible"));
            Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
        });
    }

    [Fact]
    public async Task InlineNotesDoNotBecomeCellCharactersOrInheritCellSpanFont()
    {
        using var input = Source("<text:p>before<text:span text:style-name=\"B\">" + Note("<text:p>note</text:p>", "") + "after</text:span></text:p>",
            "<style:style style:name=\"B\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style>", "", "");
        await Check(input, zip =>
        {
            Assert.Equal("beforeafter", string.Concat(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "t").Select(e => e.Value)));
            Assert.Equal("note", Notes(zip).Descendants(S + "t").Single().Value);
            Assert.Equal("0", (string?)Notes(zip).Descendants(S + "b").Single().Attribute("val"));
        });
    }

    [Fact]
    public async Task ParagraphAndTextStylesOverlayWithOneSharedNoteAlignment()
    {
        using var input = Source(Note("<text:p text:style-name=\"P\">base <text:span text:style-name=\"I\">italic</text:span></text:p>", ""),
            "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:text-align=\"right\"/><style:text-properties fo:font-size=\"14pt\" fo:font-weight=\"bold\"/></style:style><style:style style:name=\"I\" style:family=\"text\"><style:text-properties fo:font-style=\"italic\"/></style:style>", "", "");
        await Check(input, zip =>
        {
            Assert.Equal("Right", Shapes(zip).Descendants(X + "TextHAlign").Single().Value);
            Assert.All(Notes(zip).Descendants(S + "sz"), e => Assert.Equal("14", (string?)e.Attribute("val")));
            Assert.Equal("1", (string?)Notes(zip).Descendants(S + "i").Last().Attribute("val"));
        });
    }

    [Theory]
    [InlineData("2147483648pt")]
    [InlineData("1000000000000000000000000000000000000000000pt")]
    public async Task ValidLengthsBeyondTheSupportedGeometryRangeReportAFormatLimit(string length)
    {
        using var input = Source(Note("<text:p>note</text:p>", "svg:width=\"" + length + "\""), "", "", "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedInput);
    }

    [Theory]
    [InlineData("1in")]
    [InlineData("72pt")]
    [InlineData("6pc")]
    [InlineData("2.54cm")]
    [InlineData("25.4mm")]
    public async Task EquivalentPhysicalNoteUnitsProduceExactPointCoordinates(string value)
    {
        using var input = Source(Note("<text:p>note</text:p>", "svg:x=\"" + value + "\" svg:width=\"" + value + "\""), "", "", "");
        await Check(input, zip =>
        {
            var css = (string?)Shapes(zip).Descendants(V + "shape").Single().Attribute("style") ?? "";
            var values = css.Split(';').Select(e => e.Split(':')).ToDictionary(e => e[0], e => e[1]);
            Assert.Equal(72m, decimal.Parse(values["margin-left"].AsSpan(0, values["margin-left"].Length - 2), System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(72m, decimal.Parse(values["width"].AsSpan(0, values["width"].Length - 2), System.Globalization.CultureInfo.InvariantCulture));
        });
    }

    [Theory]
    [InlineData("office:display=\"yes\"")]
    [InlineData("svg:width=\"-1in\"")]
    [InlineData("svg:height=\"brokenpt\"")]
    public async Task MalformedAnnotationPropertiesFail(string attributes)
    { using var input = Source(Note("<text:p>note</text:p>", attributes), "", "", ""); await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("<dc:creator>A</dc:creator><dc:creator>B</dc:creator>")]
    [InlineData("<dc:creator><text:span>A</text:span></dc:creator>")]
    [InlineData("<text:p><text:s text:c=\"0\"/></text:p>")]
    [InlineData("<text:p><text:tab>bad</text:tab></text:p>")]
    public async Task MalformedAnnotationContentFails(string body)
    { using var input = Source(Note(body, ""), "", "", ""); await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("<dc:date>2026-01-02T03:04:05Z</dc:date><text:p>note</text:p>", "", "note")]
    [InlineData("<text:p><text:a xmlns:xlink=\"http://www.w3.org/1999/xlink\" xlink:href=\"https://example.invalid/\">note</text:a></text:p>", "", "note")]
    [InlineData("<text:list><text:list-item><text:p>note</text:p></text:list-item></text:list>", "", "note")]
    [InlineData("<text:p>note</text:p>", "svg:width=\"50%\"", "note")]
    [InlineData("<text:p>note</text:p>", "draw:transform=\"rotate(1)\" xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"", "note")]
    public async Task UnsupportedMetadataAndBehaviorRequirePermissionWhileKeepingBody(string body, string attributes, string expected)
    {
        using var input = Source(Note(body, attributes), "", "", ""); await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expected, string.Concat(Notes(zip).Descendants(S + "t").Select(e => e.Value)));
    }

    [Fact]
    public async Task AdditionalNotesOnOneCellRequirePermissionBeforeOmittingTheSecond()
    {
        using var input = Source(Note("<text:p>first</text:p>", "") + Note("<text:p>second</text:p>", ""), "", "", "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal("first", Notes(zip).Descendants(S + "t").Single().Value);
    }

    [Theory]
    [InlineData(32767, true)]
    [InlineData(32768, false)]
    public async Task NoteTextUsesTheNativeTextBound(int count, bool supported)
    {
        using var input = Source(Note("<text:p>" + new string('a', count) + "</text:p>", ""), "", "", "");
        if (supported) { await Check(input, zip => Assert.Equal(count, Notes(zip).Descendants(S + "t").Single().Value.Length)); }
        else { await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedInput); }
    }

    [Theory]
    [InlineData("")]
    [InlineData("𠀋")]
    [InlineData("_x0041_")]
    public async Task NoteAuthorKeepsItsDecodedCharacterBoundary(string ending)
    {
        var prefix = new string('A', 65535 - (ending == "𠀋" ? 1 : ending.Length));
        var author = prefix + ending;
        using var source = Source(Note("<dc:creator>" + author + "</dc:creator><text:p>note body</text:p>", ""),
            "", "", """office:value-type="float" table:formula="of:=7+5" office:value="12" """);
        await Check(source, zip =>
        {
            var notes = Notes(zip);
            Assert.Equal(ending == "_x0041_" ? prefix + "_x005F_x0041_" : author,
                notes.Descendants(S + "author").Single().Value);
            Assert.Equal("note body", notes.Descendants(S + "t").Single().Value);
            Assert.Equal("7+5", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").Single().Value);
        });
    }

    [Theory]
    [InlineData("", UnsupportedContentHandling.Strict)]
    [InlineData("𠀋", UnsupportedContentHandling.Strict)]
    [InlineData("", UnsupportedContentHandling.AllowLossy)]
    [InlineData("𠀋", UnsupportedContentHandling.AllowLossy)]
    public async Task OverlongNoteAuthorFailsBeforeReadingTheNoteBody(string ending, UnsupportedContentHandling policy)
    {
        var author = new string('A', 65536 - (ending.Length == 0 ? 0 : 1)) + ending;
        using var input = Source(Note("<dc:creator>" + author + "</dc:creator><text:p><text:s text:c=\"0\"/></text:p>", ""),
            "", "", "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(ConversionDiagnosticSeverity.Error, error.Diagnostic.Severity);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Equal("Notes", error.Diagnostic.Sheet);
        Assert.Equal("A1", error.Diagnostic.Cell);
        Assert.Same(error.Diagnostic, Assert.Single(sink.Diagnostics));
        Assert.Equal(0, budget.Current);
    }

    internal static async Task Check(MemoryStream input, Action<ZipArchive> inspect)
    {
        using var output = await SpreadsheetFormulaTests.Convert(input); var bytes = output.ToArray();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); }
        finally { File.Delete(path); }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); inspect(zip);
    }
}

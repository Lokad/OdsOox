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
            Assert.Single(shape.Descendants(X + "Visible")); Assert.Equal("0", shape.Descendants(X + "Column").Single().Value);
            Assert.Equal("cell only", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "t").Single().Value);
        });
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

    internal static async Task Check(MemoryStream input, Action<ZipArchive> inspect)
    {
        using var output = await SpreadsheetFormulaTests.Convert(input); var bytes = output.ToArray();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); }
        finally { File.Delete(path); }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); inspect(zip);
    }
}

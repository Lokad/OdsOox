using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentInsertionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentFormattingHistoryTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private const string Prior = """
        <style:style style:name="Prior" style:family="text"><style:text-properties fo:color="#000090" fo:font-weight="bold"/></style:style>
        """;
    private const string Current = """
        <style:style style:name="Current" style:family="text"><style:text-properties fo:color="#A00040" fo:font-weight="bold"/></style:style>
        """;
    private const string Marked = """
        <text:span text:style-name="Current">tracked</text:span>
        """;

    [Fact]
    public async Task HistoricalRunKeepsItsFullPropertiesAndExactTextBoundary()
    {
        using var input = Package("<text:p>Before " + Start("f") + "<text:bookmark text:name=\"kept\"/>"
            + Marked + End("f") + " after</text:p>", Definition("f", "Ada"), Prior);
        var xml = Document(await Read(input, UnsupportedContentHandling.Strict));
        Assert.Equal("Before tracked after", string.Concat(xml.Descendants(W + "t").Select(node => node.Value)));
        var change = Assert.Single(xml.Descendants(W + "rPrChange"));
        Assert.Equal("Ada", (string?)change.Attribute(W + "author"));
        Assert.Equal("2026-11-16T12:00:00Z", (string?)change.Attribute(W + "date"));
        Assert.Equal("tracked", change.Parent?.Parent?.Element(W + "t")?.Value);
        Assert.Equal("A00040", Color(change.Parent));
        Assert.Equal("000090", Color(change.Element(W + "rPr")));
        Assert.Equal("1", (string?)change.Element(W + "rPr")?.Element(W + "b")?.Attribute(W + "val"));
        Assert.Empty(xml.Descendants(W + "ins"));
        Assert.Single(xml.Descendants(W + "bookmarkStart"));
    }

    [Theory]
    [InlineData("000090")]
    [InlineData("246145")]
    public async Task AnEarlierInsertionRetainsTheLaterFormattingReviewAndPriorColor(string priorColor)
    {
        var prior = Prior.Replace("000090", priorColor, StringComparison.Ordinal);
        using var input = Package("<text:p>Before " + Start("f") + Marked + End("f") + " after</text:p>",
            WithEarlierInsertion(Definition("f", "Ada")), prior);
        using var zip = new ZipArchive(new MemoryStream(await Read(input, UnsupportedContentHandling.Strict)));
        var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var change = Assert.Single(xml.Descendants(W + "rPrChange"));
        var insertion = Assert.Single(xml.Descendants(W + "ins"));
        Assert.Same(insertion, change.Parent?.Parent?.Parent);
        Assert.Equal("tracked", insertion.Element(W + "r")?.Element(W + "t")?.Value);
        Assert.Equal("Fin", (string?)insertion.Attribute(W + "author"));
        Assert.Equal("2026-11-16T11:00:00Z", (string?)insertion.Attribute(W + "date"));
        Assert.Equal("Ada", (string?)change.Attribute(W + "author"));
        Assert.Equal("2026-11-16T12:00:00Z", (string?)change.Attribute(W + "date"));
        Assert.NotEqual((string?)insertion.Attribute(W + "id"), (string?)change.Attribute(W + "id"));
        Assert.Equal("A00040", Color(change.Parent));
        var snapshot = Assert.IsType<XElement>(change.Element(W + "rPr"));
        var binding = Assert.Single(snapshot.Elements());
        Assert.Equal(W + "rStyle", binding.Name);
        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
        var style = Assert.Single(styles.Descendants(W + "style"),
            item => (string?)item.Attribute(W + "styleId") == (string?)binding.Attribute(W + "val"));
        Assert.Equal(priorColor, Color(style.Element(W + "rPr")));
        Assert.Equal("1", Bold(style.Element(W + "rPr")));
    }

    [Fact]
    public async Task DeletingTheInteriorOfAFormattingReviewKeepsItsEarlierStyleAcrossAllThreeFragments()
    {
        const string point = """<text:change text:change-id="d"/>""";
        var changes = Definition("left", "Ada") + WithLaterDeletion(Definition("d", "Ada")) + Definition("right", "Ada")
            + Definition("separate", "Ben");
        var paragraph = "<text:p>Before " + Formatted("left", "Left ") + point + Formatted("right", "Right")
            + " and " + Formatted("separate", "Independent") + "</text:p>";
        using var input = Package(paragraph, changes, Prior);
        using var zip = new ZipArchive(new MemoryStream(await Read(input, UnsupportedContentHandling.Strict)));
        var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var reviews = xml.Descendants(W + "rPrChange").ToArray();
        Assert.Equal(["Left ", "Middle ", "Right", "Independent"], reviews.Select(
            review => review.Parent?.Parent?.Elements().Last().Value));
        var deletion = Assert.Single(xml.Descendants(W + "del"));
        Assert.Same(deletion, reviews[1].Parent?.Parent?.Parent);
        Assert.Equal("Carol", (string?)deletion.Attribute(W + "author"));
        Assert.Equal("2026-11-16T13:00:00Z", (string?)deletion.Attribute(W + "date"));
        Assert.Equal("Middle ", deletion.Element(W + "r")?.Element(W + "delText")?.Value);
        Assert.Empty(xml.Descendants(W + "ins"));
        Assert.Equal(5, reviews.Append(deletion).Select(review => (string?)review.Attribute(W + "id")).Distinct().Count());
        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
        foreach (var review in reviews[..3])
        {
            Assert.Equal("Ada", (string?)review.Attribute(W + "author"));
            Assert.Equal("A00040", Color(review.Parent));
            var binding = Assert.Single(Assert.IsType<XElement>(review.Element(W + "rPr")).Elements());
            Assert.Equal(W + "rStyle", binding.Name);
            var prior = Assert.Single(styles.Descendants(W + "style"),
                style => (string?)style.Attribute(W + "styleId") == (string?)binding.Attribute(W + "val"));
            Assert.Equal("000090", Color(prior.Element(W + "rPr")));
            Assert.Equal("1", Bold(prior.Element(W + "rPr")));
        }
        Assert.Equal("Ben", (string?)reviews[3].Attribute(W + "author"));
        Assert.Equal("000090", Color(reviews[3].Element(W + "rPr")));
    }

    [Theory]
    [InlineData("gap")]
    [InlineData("other-author")]
    [InlineData("reused-range")]
    public async Task AnUnboundPriorFormattingReviewKeepsTheDeletionWithALossDiagnostic(string boundary)
    {
        const string point = """<text:change text:change-id="d"/>""";
        var changes = Definition("left", "Ada") + WithLaterDeletion(Definition("d", "Ada"))
            + Definition("right", boundary == "other-author" ? "Ben" : "Ada");
        var gap = boundary == "gap" ? " ordinary text " : "";
        var repeated = boundary == "reused-range" ? " separate " + Formatted("left", "Repeated") : "";
        using var input = Package("<text:p>" + Formatted("left", "Left ") + gap + point
            + Formatted("right", "Right") + repeated + "</text:p>", changes, Prior);
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Read(input, UnsupportedContentHandling.Strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("Earlier formatting on this deletion has no qualified adjacent review ranges and is omitted.", strict.Diagnostic.Message);
        input.Position = 0;
        var xml = Document(await Read(input, UnsupportedContentHandling.AllowLossy));
        var deletion = Assert.Single(xml.Descendants(W + "del"));
        Assert.Equal("Middle ", Assert.Single(deletion.Descendants(W + "delText")).Value);
        Assert.Empty(deletion.Descendants(W + "rPrChange"));
        Assert.All(xml.Descendants(W + "rPrChange"), review => Assert.Equal("000090", Color(review.Element(W + "rPr"))));
    }

    private static string Formatted(string id, string text)
        => Start(id) + $"""<text:span text:style-name="Current">{text}</text:span>""" + End(id);

    private static string WithLaterDeletion(string changes) => changes.Replace("</text:changed-region>",
        """
        <text:deletion><office:change-info xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:creator>Carol</dc:creator><dc:date>2026-11-16T13:00:00Z</dc:date></office:change-info><text:p><text:span text:style-name="Current">Middle </text:span></text:p></text:deletion></text:changed-region>
        """, StringComparison.Ordinal);

    [Fact]
    public async Task AFormatInsertionStackWithoutEarlierPropertiesRetainsItsRefusal()
    {
        var changes = Definition("f", "Ada").Replace(" loext:style-name=\"Prior\"", "", StringComparison.Ordinal);
        using var input = Package("<text:p>" + Start("f") + Marked + End("f") + "</text:p>",
            WithEarlierInsertion(changes), Prior);
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Read(input, UnsupportedContentHandling.Strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        input.Position = 0;
        var lossy = await Assert.ThrowsAsync<ConversionException>(() => Read(input, UnsupportedContentHandling.AllowLossy));
        Assert.Equal(ConversionFailure.InvalidInput, lossy.Failure);
        Assert.Equal("A changed region has multiple change definitions.", lossy.Diagnostic.Message);
    }

    private static string WithEarlierInsertion(string changes) => changes.Replace("</text:changed-region>",
        """
        <text:insertion><office:change-info xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:creator>Fin</dc:creator><dc:date>2026-11-16T11:00:00Z</dc:date></office:change-info></text:insertion></text:changed-region>
        """, StringComparison.Ordinal);

    [Fact]
    public async Task AuthoredTabAndBreakCanCarryPriorCharacterProperties()
    {
        using var input = Package("<text:p>" + Start("f") + "a<text:tab/>b<text:line-break/>c" + End("f") + "</text:p>",
            Definition("f", "Ada"), Prior);
        var xml = Document(await Read(input, UnsupportedContentHandling.Strict));
        foreach (var token in new[] { "tab", "br" })
        {
            var run = Assert.Single(xml.Descendants(W + token)).Parent;
            var previous = run?.Element(W + "rPr")?.Element(W + "rPrChange")?.Element(W + "rPr");
            Assert.Equal("000090", Color(previous));
        }
    }

    [Fact]
    public async Task AHistoricalAsianOverrideSplitsTheRunWithoutChangingCurrentWeight()
    {
        var prior = Prior.Replace("fo:font-weight=\"bold\"", "fo:font-weight=\"normal\" style:font-weight-asian=\"bold\"", StringComparison.Ordinal);
        using var input = Package("<text:p>" + Start("f") + "a東z" + End("f") + "</text:p>", Definition("f", "Ada"), prior);
        var xml = Document(await Read(input, UnsupportedContentHandling.Strict));
        var runs = xml.Descendants(W + "r").Where(run => run.Element(W + "t") is not null).ToArray();
        Assert.Equal(["a", "東", "z"], runs.Select(run => run.Element(W + "t")?.Value));
        Assert.Equal(["0", "1", "0"], runs.Select(run => Bold(run.Element(W + "rPr")?.Element(W + "rPrChange")?.Element(W + "rPr"))));
        Assert.All(runs, run => Assert.Equal("0", Bold(run.Element(W + "rPr"))));
    }

    [Fact]
    public async Task RepeatedCellsUseFreshNativeFormattingIdentities()
    {
        var row = "<table:table-row table:number-rows-repeated=\"2\"><table:table-cell><text:p>"
            + Start("f") + Marked + End("f") + "</text:p></table:table-cell></table:table-row>";
        using var input = Package("<table:table><table:table-column/>" + row + "</table:table>", Definition("f", "Ada"), Prior);
        var xml = Document(await Read(input, UnsupportedContentHandling.Strict));
        var changes = xml.Descendants(W + "rPrChange").ToArray();
        Assert.Equal(2, changes.Length);
        Assert.Equal(2, changes.Select(change => (string?)change.Attribute(W + "id")).Distinct().Count());
        Assert.All(changes, change => Assert.Equal("tracked", change.Parent?.Parent?.Element(W + "t")?.Value));
    }

    [Theory]
    [InlineData("point")]
    [InlineData("cross-paragraph")]
    [InlineData("insertion-overlap")]
    [InlineData("note")]
    public async Task UnsupportedBoundariesOmitTheWholeFormattingChangeWithADiagnostic(string boundary)
    {
        var before = Start("f");
        var inside = Marked;
        var after = End("f");
        var definition = Definition("f", "Ada");
        switch (boundary)
        {
            case "point": before = "<text:change text:change-id=\"f\"/>"; after = ""; break;
            case "cross-paragraph": inside += "</text:p><text:p>tail"; break;
            case "insertion-overlap":
                definition += DocumentInsertionTests.Definition("i", "Bob", "2026-11-16T12:00:00Z");
                inside = Start("i") + inside + End("i");
                break;
            case "note": inside += TextDocumentNoteTests.Note("footnote", "1", "<text:p>note body</text:p>", ""); break;
        }
        using var input = Package("<text:p>" + before + inside + after + "</text:p>", definition, Prior);
        var strict = await Assert.ThrowsAsync<ConversionException>(() => Read(input, UnsupportedContentHandling.Strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        input.Position = 0;
        var xml = Document(await Read(input, UnsupportedContentHandling.AllowLossy));
        Assert.Empty(xml.Descendants(W + "rPrChange"));
        Assert.Contains("tracked", string.Concat(xml.Descendants(W + "t").Select(node => node.Value)));
        if (boundary == "insertion-overlap") { Assert.Single(xml.Descendants(W + "ins")); }
    }

    [Fact]
    public async Task AReferencedPriorCharacterStyleMustExist()
    {
        using var input = Package("<text:p>" + Start("f") + Marked + End("f") + "</text:p>", Definition("f", "Ada"), "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Read(input, UnsupportedContentHandling.AllowLossy));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
    }

    private static string Definition(string id, string author)
        => DocumentInsertionTests.Definition(id, author, "2026-11-16T12:00:00Z")
            .Replace("<text:insertion>", "<text:format-change xmlns:loext=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\" loext:style-name=\"Prior\">", StringComparison.Ordinal)
            .Replace("</text:insertion>", "</text:format-change>", StringComparison.Ordinal);

    private static MemoryStream Package(string body, string changes, string prior)
        => TextDocumentConversionTests.Package("<text:tracked-changes>" + changes + "</text:tracked-changes>" + body, prior + Current, "");

    private static Task<byte[]> Read(Stream input, UnsupportedContentHandling handling)
        => DocumentInsertionBoundaryTests.Convert(input, handling, new SpreadsheetConversionTests.DiagnosticSink());

    private static XDocument Document(byte[] data)
    {
        using var zip = new ZipArchive(new MemoryStream(data));
        return TextDocumentConversionTests.Read(zip, "word/document.xml");
    }

    private static string? Color(XElement? properties) => (string?)properties?.Element(W + "color")?.Attribute(W + "val");
    private static string? Bold(XElement? properties) => (string?)properties?.Element(W + "b")?.Attribute(W + "val");
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentRubyTests
{
    [Theory]
    [InlineData("left", "left")]
    [InlineData("center", "center")]
    [InlineData("right", "right")]
    [InlineData("distribute-letter", "distributeLetter")]
    [InlineData("distribute-space", "distributeSpace")]
    public async Task RubyKeepsSeparateEditableRunsAndAuthoredAppearance(string align, string nativeAlign)
    {
        const string body = """
            <text:p>Prior <text:ruby text:style-name="R"><text:ruby-base>Wide<text:span text:style-name="Emph">Base</text:span></text:ruby-base><text:ruby-text text:style-name="R">Reading</text:ruby-text></text:ruby> Following</text:p>
            """;
        var styles = $"""
            <style:style style:name="R" style:family="ruby"><style:ruby-properties style:ruby-position="above" style:ruby-align="{align}"/></style:style>
            <style:style style:name="R" style:family="text"><style:text-properties fo:font-size="8pt" fo:color="#0044AA" fo:language="fr" fo:country="FR"/></style:style>
            <style:style style:name="Emph" style:family="text"><style:text-properties fo:font-weight="bold"/></style:style>
            """;
        using var source = Package(body, styles, "");
        var bytes = await ConvertBytes(source);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = Read(zip, "word/document.xml");
        var ruby = Assert.Single(document.Descendants(W + "ruby"));
        Assert.Equal([W + "rubyPr", W + "rt", W + "rubyBase"], ruby.Elements().Select(element => element.Name));
        var properties = ruby.Element(W + "rubyPr");
        Assert.Equal(nativeAlign, Value(properties, "rubyAlign"));
        Assert.Equal("16", Value(properties, "hps"));
        Assert.Equal("24", Value(properties, "hpsRaise"));
        Assert.Equal("24", Value(properties, "hpsBaseText"));
        Assert.Equal("fr-FR", Value(properties, "lid"));
        var guide = Assert.Single(ruby.Elements(W + "rt").Elements(W + "r"));
        Assert.Equal("Reading", Text(guide));
        Assert.Equal("0044AA", Value(guide.Element(W + "rPr"), "color"));
        var runs = ruby.Elements(W + "rubyBase").Elements(W + "r").ToArray();
        Assert.Equal(["Wide", "Base"], runs.Select(Text));
        Assert.Equal("1", Value(runs[1].Element(W + "rPr"), "b"));
        Assert.Equal(["Prior ", " Following"], document.Descendants(W + "p").Elements(W + "r").Elements(W + "t").Select(t => t.Value));
    }

    [Fact]
    public async Task BelowBaseRubyRequiresLossPermissionAndKeepsBothTexts()
    {
        const string body = """
            <text:p><text:ruby text:style-name="R"><text:ruby-base>Base</text:ruby-base><text:ruby-text>Reading</text:ruby-text></text:ruby><text:line-break/>Next line</text:p>
            """;
        const string styles = """
            <style:style style:name="R" style:family="ruby"><style:ruby-properties style:ruby-position="below" style:ruby-align="center"/></style:style>
            """;
        using var source = Package(body, styles, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        source.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("placed above the base", Assert.Single(sink.Diagnostics).Message);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var paragraph = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        var ruby = Assert.Single(paragraph.Descendants(W + "ruby"));
        Assert.Equal("24", Value(ruby.Element(W + "rubyPr"), "hpsRaise"));
        Assert.Equal("center", Value(ruby.Element(W + "rubyPr"), "rubyAlign"));
        Assert.Equal("Base", Text(ruby.Element(W + "rubyBase")!));
        Assert.Equal("Reading", Text(ruby.Element(W + "rt")!));
        Assert.Single(paragraph.Descendants(W + "br"));
        Assert.Equal("Next line", Assert.Single(paragraph.Elements(W + "r").Elements(W + "t")).Value);
    }

    [Fact]
    public async Task RubyStyleInheritsAlignmentAndCanOverridePosition()
    {
        const string named = """
            <office:styles><style:style style:name="Parent" style:family="ruby"><style:ruby-properties style:ruby-align="right" style:ruby-position="below"/></style:style></office:styles>
            """;
        const string automatic = """
            <style:style style:name="Child" style:family="ruby" style:parent-style-name="Parent"><style:ruby-properties style:ruby-position="above"/></style:style>
            """;
        using var input = Package(DefaultRuby.Replace("<text:ruby>", "<text:ruby text:style-name=\"Child\">", StringComparison.Ordinal), automatic, named);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var properties = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "rubyPr"));
        Assert.Equal("right", Value(properties, "rubyAlign"));
        Assert.Equal("24", Value(properties, "hpsRaise"));
        Assert.Equal("12", Value(properties, "hps"));
    }

    [Theory]
    [InlineData("孔", "ㄎㄨㄥˇ", false, "rightVertical")]
    [InlineData("孔", "ㄎㄨㄥ", false, "rightVertical")]
    [InlineData("孔", "ㄎㄨㄥˇ", true, "center")]
    [InlineData("孔子", "ㄎㄨㄥˇ", false, "center")]
    [InlineData("孔", "reading", false, "center")]
    public async Task WriterInterCharacterGuidePreservesTheQualifiedNativeSide(string text, string guide, bool reset, string alignment)
    {
        const string styles = """
            <office:styles><style:style style:name="Parent" style:family="ruby"><style:ruby-properties
             xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"
             style:ruby-align="center" style:ruby-position="below" loext:ruby-position="inter-character"/></style:style></office:styles>
            """;
        var automatic = "<style:style style:name=\"Child\" style:family=\"ruby\" style:parent-style-name=\"Parent\">"
            + (reset ? "<style:ruby-properties style:ruby-position=\"above\"/>" : "") + "</style:style>";
        using var source = Package("<text:p>Lead <text:ruby text:style-name=\"Child\"><text:ruby-base>" + text
            + "</text:ruby-base><text:ruby-text>" + guide + "</text:ruby-text></text:ruby> Tail</text:p>", automatic, styles);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var strict = new MemoryStream(); using var budget = new TrackingBudget(12 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(source, strict,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal(0, strict.Length);
        Assert.Equal(0, budget.Current);
        Assert.Contains("different spacing for inter-character ruby guides", Assert.Single(sink.Diagnostics).Message);
        Assert.Equal("styles.xml", sink.Diagnostics[0].Part);
        source.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(alignment == "center" && !reset ? 2 : 1, sink.Diagnostics.Count);
        Assert.Contains("different spacing for inter-character ruby guides", sink.Diagnostics[0].Message);
        if (sink.Diagnostics.Count == 2) { Assert.Contains("no qualified native right-side layout", sink.Diagnostics[1].Message); }
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var ruby = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "ruby"));
        Assert.Equal(alignment, Value(ruby.Element(W + "rubyPr"), "rubyAlign"));
        Assert.Equal(text, Text(ruby.Element(W + "rubyBase")!));
        Assert.Equal(guide, Text(ruby.Element(W + "rt")!));
    }

    [Fact]
    public async Task RubyKeepsTheOrdinaryWhitespaceAcrossBothBoundaries()
    {
        const string body = """
            <text:p>A<text:ruby><text:ruby-base>  B<text:s text:c="2"/>C </text:ruby-base><text:ruby-text>Guide</text:ruby-text></text:ruby>D</text:p>
            """;
        using var input = Package(body, "", "");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var paragraph = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        Assert.Equal(" B  C", Text(Assert.Single(paragraph.Descendants(W + "rubyBase"))));
        Assert.Equal(["A", " D"], paragraph.Elements(W + "r").Elements(W + "t").Select(t => t.Value));
    }

    [Theory]
    [InlineData("A<text:tab/>B", "A\tB")]
    [InlineData("A<text:tab/><text:tab/>B", "A\t\tB")]
    [InlineData("A<text:tab/>B<text:tab/>C", "A\tB\tC")]
    [InlineData("<text:tab/>Base", "\tBase")]
    [InlineData("Base<text:tab/>", "Base\t")]
    [InlineData("<text:tab/>A<text:tab/>B<text:tab/>", "\tA\tB\t")]
    public async Task RubyBaseWithTabsRetainsEditableGuideAndTabRuns(string sourceBase, string expected)
    {
        using var source = Package(DefaultRuby.Replace(">Base<", ">" + sourceBase + "<", StringComparison.Ordinal), "", "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("places tabs and guides differently", Assert.Single(sink.Diagnostics).Message);

        source.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("retains the editable base, tabs and guide", Assert.Single(sink.Diagnostics).Message);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var ruby = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "ruby"));
        Assert.Equal(expected, Text(Assert.Single(ruby.Elements(W + "rubyBase"))));
        Assert.Equal("Reading", Text(Assert.Single(ruby.Elements(W + "rt"))));
    }

    [Theory]
    [InlineData("A<text:tab/>B<text:line-break/>C", "A\tB\nC", false)]
    [InlineData("<text:tab/>AB<text:line-break/>C", "\tAB\nC", true)]
    public async Task RubyBaseWithATabAndAnUnmappedLineBreakRetainsBothInOrdinaryFlow(string sourceBase, string expected, bool leadingTab)
    {
        using var source = Package(DefaultRuby.Replace(">Base<", ">" + sourceBase + "<", StringComparison.Ordinal), "", "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("non-character inline content", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var paragraph = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        Assert.Empty(paragraph.Descendants(W + "ruby"));
        Assert.Equal(expected, Text(paragraph));
        var inline = paragraph.Elements(W + "r").Elements().Where(e => e.Name != W + "rPr");
        XName[] expectedElements = leadingTab ? [W + "tab", W + "t", W + "br", W + "t"] : [W + "t", W + "tab", W + "t", W + "br", W + "t"];
        Assert.Equal(expectedElements, inline.Select(e => e.Name));
    }

    [Theory]
    [InlineData("<text:tab/><text:tab/>", "\t\t")]
    [InlineData("<text:tab/><text:s/><text:tab/>", "\t \t")]
    public async Task RubyBaseWithTabsAndNoCharactersRetainsOrdinaryBaseAndDiagnosesGuideOmission(string sourceBase, string expected)
    {
        using var source = Package(DefaultRuby.Replace(">Base<", ">" + sourceBase + "<", StringComparison.Ordinal), "", "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("without base text", Assert.Single(sink.Diagnostics).Message);

        source.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("without base text", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var paragraph = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "p"));
        Assert.Empty(paragraph.Descendants(W + "ruby"));
        Assert.Equal(expected, Text(paragraph));
        Assert.Equal(2, paragraph.Descendants(W + "tab").Count());
    }

    [Fact]
    public async Task LossyRubyKeepsTheComplexBaseInOrdinaryInlineFlow()
    {
        const string body = """
            <text:p>Prior <text:ruby><text:ruby-base>Base <text:a xlink:href="https://example.org/" xlink:type="simple">linked</text:a> <text:ruby><text:ruby-base>nested</text:ruby-base><text:ruby-text>NestedGuide</text:ruby-text></text:ruby> <text:bookmark text:name="bookmark"/>after</text:ruby-base><text:ruby-text>OuterGuide</text:ruby-text></text:ruby> Following</text:p>
            """;
        using var source = Package(body, "", "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        source.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, warning => Assert.Equal("content.xml", warning.Part));
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(TargetValidation.Validate(path)));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = Read(zip, "word/document.xml");
        var paragraph = Assert.Single(document.Descendants(W + "p"));
        Assert.Equal("Prior Base linked nested after Following", Text(paragraph));
        Assert.Equal("linked", Text(Assert.Single(paragraph.Elements(W + "hyperlink"))));
        Assert.Single(paragraph.Elements(W + "bookmarkStart"));
        Assert.Single(paragraph.Elements(W + "bookmarkEnd"));
        Assert.Empty(paragraph.Descendants(W + "ruby"));
    }

    [Theory]
    [InlineData("<text:ruby/>")]
    [InlineData("<text:ruby><text:ruby-text>Before</text:ruby-text><text:ruby-base>Base</text:ruby-base></text:ruby>")]
    [InlineData("<text:ruby><text:ruby-base>Base</text:ruby-base><text:ruby-text><text:span/>Guide</text:ruby-text></text:ruby>")]
    public async Task MalformedRubyFailsEvenWithLossPermission(string ruby)
    {
        using var source = Package("<text:p>" + ruby + "</text:p>", "", "");
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, new()));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
    }

    [Fact]
    public async Task RubyGuideAdmissionFailureRefundsTheBorrowedBudget()
    {
        using var input = Package(DefaultRuby.Replace("Reading", new string('A', 1024 * 1024), StringComparison.Ordinal), "", "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.ResourceLimit, failure.Failure);
        Assert.Equal(0, budget.Current);
        Assert.True(input.CanRead);
        Assert.True(output.CanWrite);
        using var subsequent = Package(DefaultRuby, "", "");
        using var converted = new MemoryStream();
        await TextDocumentConverter.ConvertAsync(subsequent, converted, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(converted, ZipArchiveMode.Read, true);
        Assert.Single(Read(zip, "word/document.xml").Descendants(W + "ruby"));
    }

    private const string DefaultRuby = """
        <text:p><text:ruby><text:ruby-base>Base</text:ruby-base><text:ruby-text>Reading</text:ruby-text></text:ruby></text:p>
        """;

    private static string? Value(XElement? properties, string name) => (string?)properties?.Element(W + name)?.Attribute(W + "val");
}

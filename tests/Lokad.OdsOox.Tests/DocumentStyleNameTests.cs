using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentStyleNameTests
{
    [Fact]
    public async Task RepairedNamesKeepParagraphCharacterAndEditingBindings()
    {
        const string named = """
            <office:styles>
              <style:style style:name="First" style:family="paragraph" style:display-name=" Entry,Name " style:next-style-name="Second"/>
              <style:style style:name="Second" style:family="paragraph" style:parent-style-name="First"/>
              <style:style style:name="Existing" style:family="paragraph" style:display-name="Entry，Name (S0)"/>
              <style:style style:name="Inline" style:family="text" style:display-name="Mark&#x9;up&#xD;&#xA;note"/>
            </office:styles>
            """;
        using var input = Package("<text:p text:style-name=\"First\"><text:span text:style-name=\"Inline\">Styled text</text:span></text:p>", "", named);
        var (bytes, sink) = await ConvertWithRenamedStyles(input, 2);
        Assert.All(sink.Diagnostics, value => Assert.Equal("styles.xml", value.Part));
        await TextDocumentHeadingTests.Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var styles = StylesById(zip);
            Assert.Equal("Entry，Name (S0-1)", Value(styles["S0"], "name"));
            Assert.Equal("Entry，Name (S0)", Value(styles["S2"], "name"));
            Assert.Equal("Mark up\nnote (S3)", Value(styles["S3"], "name"));
            Assert.Equal("S0", Value(styles["S1"], "basedOn"));
            Assert.Equal("S1", Value(styles["S0"], "next"));
            var document = Read(zip, "word/document.xml");
            Assert.Equal("S0", (string?)Assert.Single(document.Descendants(W + "pStyle")).Attribute(W + "val"));
            Assert.Equal("S3", (string?)Assert.Single(document.Descendants(W + "rStyle")).Attribute(W + "val"));
            Assert.Equal("Styled text", Text(document.Root ?? throw new InvalidDataException()));
        });
    }

    [Fact]
    public async Task AnEmptyDisplayNameUsesTheSourceIdentity()
    {
        using var input = Package("<text:p text:style-name=\"Named\">kept</text:p>", "", Style(""));
        var (bytes, _) = await ConvertWithRenamedStyles(input, 1);
        await TextDocumentHeadingTests.Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal("Named (S0)", Value(StylesById(zip)["S0"], "name"));
        });
    }

    [Theory]
    [InlineData(253)]
    [InlineData(254)]
    public async Task NameLengthKeepsCompleteSurrogatesAndFitsGeneratedVariants(int length)
    {
        var name = new string('x', length - 2) + "😀";
        using var input = Package("<text:p text:style-name=\"Named\">kept</text:p>", "", Style(name));
        var bytes = length == 253 ? await ConvertBytes(input) : (await ConvertWithRenamedStyles(input, 1)).Bytes;
        await TextDocumentHeadingTests.Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var styles = StylesById(zip);
            var primary = length == 253 ? name : new string('x', 248) + " (S0)";
            Assert.Equal(primary, Value(styles["S0"], "name"));
            Assert.EndsWith(" (contextual spacing)", Value(styles["CS0"], "name"), StringComparison.Ordinal);
            Assert.True(Value(styles["CS0"], "name").Length <= 253);
            Assert.Equal("S0", Value(styles["CS0"], "basedOn"));
            var p = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "pPr"));
            Assert.Equal("CS0", Value(p, "pStyle"));
        });
    }

    [Fact]
    public async Task GeneratedTableStyleNamesKeepTheExactCaptions()
    {
        const string cells = "<table:table-column/><table:table-row><table:table-cell><text:p>kept</text:p></table:table-cell></table:table-row></table:table>";
        using var input = Package("<table:table table:name=\"Table, names\">" + cells
            + "<table:table table:name=\"Table， names (T0)\">" + cells, "", "");
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var styles = StylesById(zip);
            Assert.Equal("Table， names (T0-1)", Value(styles["T0"], "name"));
            Assert.Equal("Table， names (T0)", Value(styles["T1"], "name"));
            var tables = Read(zip, "word/document.xml").Descendants(W + "tblPr");
            Assert.Equal(new[] { ("T0", "Table, names"), ("T1", "Table， names (T0)") },
                tables.Select(value => (Value(value, "tblStyle"), Value(value, "tblCaption"))));
        });
    }

    [Theory]
    [InlineData(false, "S0", "S1")]
    [InlineData(true, "S1", "S0")]
    public async Task DuplicateParagraphNamesKeepTheCanonicalKeyAndDistinctBindings(bool aliasFirst, string canonicalId, string aliasId)
    {
        const string caption = """
            <style:style style:name="Caption" style:family="paragraph">
              <style:paragraph-properties fo:line-height="24pt" fo:margin-top="6pt"/>
            </style:style>
            """;
        const string alias = """
            <style:style style:name="Alias" style:display-name="Caption" style:family="paragraph" style:next-style-name="Caption">
              <style:paragraph-properties fo:line-height="30pt"/>
            </style:style>
            """;
        const string automatic = """
            <style:style style:name="Margin" style:family="paragraph" style:parent-style-name="Caption">
              <style:paragraph-properties fo:margin-top="8pt"/>
            </style:style>
            """;
        using var input = Package("""
            <text:p text:style-name="Caption">caption</text:p>
            <text:p text:style-name="Margin">with top margin</text:p>
            <text:p text:style-name="Alias">colliding alias</text:p>
            """, automatic, "<office:styles>" + (aliasFirst ? alias + caption : caption + alias) + "</office:styles>");
        var (bytes, sink) = await ConvertWithRenamedStyles(input, 1);
        Assert.Equal("styles.xml", Assert.Single(sink.Diagnostics).Part);
        await TextDocumentHeadingTests.Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var styles = StylesById(zip);
            Assert.Equal("Caption", Value(styles[canonicalId], "name"));
            Assert.Equal("Caption (" + aliasId + ")", Value(styles[aliasId], "name"));
            Assert.Equal("Margin", Value(styles["S2"], "name"));
            Assert.Equal(canonicalId, Value(styles["S2"], "basedOn"));
            Assert.Equal(canonicalId, Value(styles[aliasId], "next"));
            Assert.Equal("120", Spacing(canonicalId, "before"));
            Assert.Equal("480", Spacing(canonicalId, "line"));
            Assert.Equal("exact", Spacing(canonicalId, "lineRule"));
            Assert.Equal("600", Spacing(aliasId, "line"));
            Assert.Equal("160", Spacing("S2", "before"));
            Assert.Null(Spacing("S2", "line"));
            var document = Read(zip, "word/document.xml");
            Assert.Equal([canonicalId, "S2", aliasId], document.Descendants(W + "pStyle").Select(p => (string?)p.Attribute(W + "val")));
            Assert.Equal(["caption", "with top margin", "colliding alias"], document.Descendants(W + "p").Select(Text));

            string? Spacing(string id, string attribute) => (string?)styles[id].Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + attribute);
        });
    }

    [Fact]
    public async Task RepeatedAliasesKeepTheFirstNameAndRespectOtherOccupiedNames()
    {
        using var input = Package("<text:p text:style-name=\"Third\">third</text:p>",
            """<style:style style:name="Automatic" style:family="paragraph" style:display-name="Shared (S1)"/>""",
            """
            <office:styles>
              <style:style style:name="First" style:family="paragraph" style:display-name="Shared"/>
              <style:style style:name="Second" style:family="paragraph" style:display-name="Shared"/>
              <style:style style:name="Third" style:family="paragraph" style:display-name="Shared"/>
              <style:style style:name="Character" style:family="text" style:display-name="Shared"/>
            </office:styles>
            """);
        var (bytes, _) = await ConvertWithRenamedStyles(input, 1);
        await TextDocumentHeadingTests.Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var styles = StylesById(zip);
            Assert.Equal(["Shared", "Shared (S1-1)", "Shared (S2)", "Shared", "Shared (S1)"],
                Enumerable.Range(0, 5).Select(index => Value(styles["S" + index], "name")));
            Assert.Equal("S2", (string?)Assert.Single(Read(zip, "word/document.xml").Descendants(W + "pStyle")).Attribute(W + "val"));
        });
    }

    private static string Style(string display) => $"<office:styles><style:style style:name=\"Named\" style:family=\"paragraph\" style:display-name=\"{display}\">"
        + "<style:paragraph-properties style:contextual-spacing=\"true\"/></style:style></office:styles>";

    private static Dictionary<string, XElement> StylesById(ZipArchive zip) => Read(zip, "word/styles.xml").Descendants(W + "style")
        .ToDictionary(value => (string?)value.Attribute(W + "styleId") ?? "");

    private static string Value(XElement value, string element) => (string?)value.Element(W + element)?.Attribute(W + "val") ?? "";

    private static async Task<(byte[] Bytes, SpreadsheetConversionTests.DiagnosticSink Sink)> ConvertWithRenamedStyles(MemoryStream input, int count)
    {
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("declared text style name", failure.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(count, sink.Diagnostics.Count);
        Assert.Equal(0, budget.Current);
        return (output.ToArray(), sink);
    }
}

using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class ParagraphGlyphAlignmentTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public async Task NamedAndAutomaticDeclarationsKeepTheirOwnGlyphAlignment()
    {
        using var input = TextDocumentConversionTests.Package("""
            <text:p text:style-name="Parent">parent</text:p>
            <text:p text:style-name="Child">child</text:p>
            <text:p text:style-name="Local">local</text:p>
            <text:p text:style-name="Equal">equal</text:p>
            <text:p text:style-name="Baseline">baseline</text:p>
            <text:p>default</text:p>
            """, """
            <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Child">
              <style:paragraph-properties style:vertical-align="middle"/>
            </style:style>
            <style:style style:name="Equal" style:family="paragraph" style:parent-style-name="Child">
              <style:paragraph-properties style:vertical-align="top"/>
            </style:style>
            """, """
            <office:styles>
              <style:style style:name="Parent" style:family="paragraph">
                <style:paragraph-properties fo:text-align="center" style:vertical-align="top"/>
              </style:style>
              <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Parent"/>
              <style:style style:name="Baseline" style:family="paragraph">
                <style:paragraph-properties style:vertical-align="baseline"/>
              </style:style>
            </office:styles>
            """);
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml").Descendants(W + "style")
            .ToDictionary(s => Value(s, "name")!, s => s);
        Assert.Equal("top", Alignment(styles["Parent"]));
        Assert.Equal("center", Value(styles["Parent"].Element(W + "pPr")!, "jc"));
        Assert.Null(Alignment(styles["Child"]));
        Assert.Equal("center", Alignment(styles["Local"]));
        Assert.Equal("top", Alignment(styles["Equal"]));
        Assert.Equal("baseline", Alignment(styles["Baseline"]));
        Assert.Equal(Id(styles["Parent"]), Value(styles["Child"], "basedOn"));
        Assert.Equal(Id(styles["Child"]), Value(styles["Local"], "basedOn"));
        Assert.Equal(Id(styles["Child"]), Value(styles["Equal"], "basedOn"));
        var body = TextDocumentConversionTests.Read(zip, "word/document.xml");
        Assert.Equal(new[] { Id(styles["Parent"]), Id(styles["Child"]), Id(styles["Local"]), Id(styles["Equal"]), Id(styles["Baseline"]), null },
            body.Descendants(W + "p").Select(p => p.Element(W + "pPr") is { } properties ? Value(properties, "pStyle") : null));
        Assert.Empty(body.Descendants(W + "textAlignment"));

        static string? Id(XElement style) => (string?)style.Attribute(W + "styleId");
        static string? Alignment(XElement style) => style.Element(W + "pPr") is { } properties ? Value(properties, "textAlignment") : null;
    }

    [Theory]
    [InlineData("bottom", "different font metrics")]
    [InlineData("auto", "later parent-style edits")]
    public async Task UnsupportedOverridesRetainTheInheritedAlignment(string declaration, string expectedMessage)
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"Local\">mixed fonts</text:p>",
            """
            <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Parent">
              <style:paragraph-properties style:vertical-align="DECLARATION"/>
            </style:style>
            """.Replace("DECLARATION", declaration, StringComparison.Ordinal), """
            <office:styles><style:style style:name="Parent" style:family="paragraph">
              <style:paragraph-properties style:vertical-align="top"/>
            </style:style></office:styles>
            """);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => conversion);
                Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            }
            else
            {
                await conversion;
                output.Position = 0;
                using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
                Assert.Equal("top", (string?)Assert.Single(styles.Descendants(W + "textAlignment")).Attribute(W + "val"));
                Assert.Empty(TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "textAlignment"));
            }
            Assert.Contains(expectedMessage, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task EquivalentLocalAlignmentSurvivesAContextualCommonStyleBinding()
    {
        using var input = TextDocumentConversionTests.Package("""
            <text:p text:style-name="Local">local mixed fonts</text:p>
            <text:p text:style-name="Inherit">inherited mixed fonts</text:p>
            """, """
            <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Child">
              <style:paragraph-properties style:vertical-align="top" style:contextual-spacing="true"/>
            </style:style>
            <style:style style:name="Inherit" style:family="paragraph" style:parent-style-name="Child">
              <style:paragraph-properties style:contextual-spacing="true"/>
            </style:style>
            """, """
            <office:styles>
              <style:style style:name="Parent" style:family="paragraph">
                <style:paragraph-properties style:vertical-align="top"/>
              </style:style>
              <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Parent"/>
            </office:styles>
            """);
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var properties = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "pPr").ToArray();
        Assert.Equal(2, properties.Length);
        Assert.NotNull(Value(properties[0], "pStyle"));
        Assert.Equal(Value(properties[0], "pStyle"), Value(properties[1], "pStyle"));
        Assert.Equal("top", Value(properties[0], "textAlignment"));
        Assert.Null(Value(properties[1], "textAlignment"));
    }

    private static string? Value(XElement element, string property) => (string?)element.Element(W + property)?.Attribute(W + "val");
}

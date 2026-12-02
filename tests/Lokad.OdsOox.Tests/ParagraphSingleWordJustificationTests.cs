using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class ParagraphSingleWordJustificationTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("false", true)]
    [InlineData("0", false)]
    public async Task CenteredWriterNamedStyleWithExpansionOffMatchesOmission(string value, bool expansionFirst)
    {
        const string center = """fo:text-align="center" """;
        var expansion = $"""style:justify-single-word="{value}" """;
        using var baseline = Package(center, false, true);
        using var source = Package(expansionFirst ? expansion + center : center + expansion, false, true);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), output.ToArray());
        Assert.Equal(0, budget.Current);

        output.Position = 0;
        using var native = new ZipArchive(output, ZipArchiveMode.Read, true);
        var named = Assert.Single(TextDocumentConversionTests.Read(native, "word/styles.xml").Descendants(W + "style"),
            style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Styled");
        Assert.Equal("center", (string?)named.Element(W + "pPr")?.Element(W + "jc")?.Attribute(W + "val"));
        var styleBinding = Assert.Single(TextDocumentConversionTests.Read(native, "word/document.xml").Descendants(W + "pStyle"));
        Assert.Equal((string?)named.Attribute(W + "styleId"), (string?)styleBinding.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("""style:justify-single-word="true" fo:text-align="center" """, false, true, "justify-single-word", null)]
    [InlineData("""style:justify-single-word="invalid" fo:text-align="center" """, false, true, "justify-single-word", null)]
    [InlineData("""style:justify-single-word="false" fo:text-align="start" """, false, true, "justify-single-word", null)]
    [InlineData("""style:justify-single-word="false" """, false, true, "justify-single-word", null)]
    [InlineData("""style:justify-single-word="false" fo:text-align="center" fo:text-align-last="justify" """, false, true,
        "justify-single-word", "text-align-last")]
    [InlineData("""style:justify-single-word="false" fo:text-align="center" """, true, true, "justify-single-word", null)]
    [InlineData("""style:justify-single-word="false" fo:text-align="center" """, false, false, "justify-single-word", null)]
    [InlineData("""style:justify-single-word="false" fo:text-align="center" loext:paragraph-composer="false" """, false, true,
        "paragraph-composer", null)]
    public async Task OtherDeclarationsKeepTheirOriginalWarningOrder(string attributes, bool automatic, bool writer,
        string firstWarning, string? secondWarning)
    {
        using var source = Package(attributes, automatic, writer);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            source.Position = 0;
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(source, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => conversion);
                Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
                Assert.Contains(firstWarning, error.Diagnostic.Message, StringComparison.Ordinal);
            }
            else { await conversion; }
            var diagnostics = sink.Diagnostics;
            Assert.Equal(automatic ? "content.xml" : "styles.xml", diagnostics[0].Part);
            Assert.Contains(firstWarning, diagnostics[0].Message, StringComparison.Ordinal);
            if (policy == UnsupportedContentHandling.AllowLossy && secondWarning is not null)
            {
                Assert.Equal(2, diagnostics.Count);
                Assert.Contains(secondWarning, diagnostics[1].Message, StringComparison.Ordinal);
            }
            else { Assert.Single(diagnostics); }
            Assert.Equal(0, budget.Current);
        }
    }

    private static MemoryStream Package(string attributes, bool automatic, bool writer)
    {
        const string content = """<text:p text:style-name="Styled">Retained text</text:p>""";
        var style = $"""
            <style:style style:name="Styled" style:family="paragraph">
              <style:paragraph-properties xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"
                {attributes}/>
            </style:style>
            """;
        var source = TextDocumentConversionTests.Package(content, automatic ? style : "",
            automatic ? "" : $"<office:styles>{style}</office:styles>");
        if (writer) { MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        return source;
    }
}

using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.DocumentOutputAssertions;

namespace Lokad.OdsOox.Tests;

public sealed class AutomaticTextColorTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("true", "auto")] [InlineData("false", "AA0000")]
    [InlineData("1", "auto")] [InlineData("0", "AA0000")]
    [InlineData(" &#x9;true&#xA; ", "auto")]
    public async Task ExplicitPolicyOverridesTheBoundRgbWithoutDestroyingItsResetValue(string source, string expected)
    {
        using var input = Source("style:use-window-font-color=\"" + source + "\" fo:color=\"#AA0000\"");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "keep", color = expected } }))));
    }

    [Theory]
    [InlineData("")] [InlineData("yes")] [InlineData("TRUE")] [InlineData("2")]
    [InlineData("&#xA0;true")] [InlineData("false true")]
    public async Task MalformedKnownFlagsFailUnderBothPolicies(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("style:use-window-font-color=\"" + value + "\""); using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("content.xml", error.Diagnostic.Part); Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("true")] [InlineData("false")]
    public async Task AttributeOrderAndNamespaceAliasesHaveIdenticalOutputBytes(string value)
    {
        using var first = Source("style:use-window-font-color=\"" + value + "\" fo:color=\"#AA0000\"");
        using var second = Source("xmlns:p=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" fo:color=\"#AA0000\" p:use-window-font-color=\"" + value + "\"");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(first), await TextDocumentConversionTests.ConvertBytes(second));
    }

    [Theory]
    [InlineData("true", "auto")] [InlineData("false", "336699")]
    public async Task DefaultPolicyReachesOtherwiseUnstyledParagraphs(string value, string expected)
    {
        using var input = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", "<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties style:use-window-font-color=\"" + value + "\" fo:color=\"#336699\"/></style:default-style></office:styles>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "keep", color = expected } }))));
    }

    [Fact]
    public async Task AMissingPolicyRetainsTheExistingLiteralColor()
    {
        using var input = Source("fo:color=\"#AA0000\"");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "keep", color = "AA0000" } }))));
    }

    [Fact]
    public async Task ExplicitFalseWithoutABoundRgbUsesTheDocumentedBlackDefault()
    {
        using var input = Source("style:use-window-font-color=\"false\"");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "keep", color = "000000" } }))));
    }

    [Fact]
    public async Task InactiveRgbStillHasToBeWellFormed()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("style:use-window-font-color=\"true\" fo:color=\"invalid\""); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task AnUnmappedNamespaceCannotSelectAutomaticColor()
    {
        using var input = Source("xmlns:x=\"urn:other\" x:use-window-font-color=\"true\" fo:color=\"#AA0000\""); using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); using var control = Source("fo:color=\"#AA0000\"");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(control), output.ToArray());
        input.Position = 0; using var strict = new MemoryStream(); Assert.Equal(ConversionFailure.UnsupportedContent,
            (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(input, strict, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None))).Failure);
    }

    [Fact]
    public async Task BodyAndHeaderAutomaticStylePoliciesStayPartLocal()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"A\">body</text:p>",
            "<style:style style:name=\"A\" style:family=\"paragraph\" style:parent-style-name=\"P\"><style:text-properties style:use-window-font-color=\"false\" fo:color=\"#112233\"/></style:style>",
            "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"/></office:styles>"
            + "<office:automatic-styles><style:style style:name=\"A\" style:family=\"paragraph\"><style:text-properties style:use-window-font-color=\"true\" fo:color=\"#FF0000\"/></style:style>"
            + "<style:page-layout style:name=\"Layout\"><style:page-layout-properties fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"1in\"/></style:page-layout></office:automatic-styles>"
            + "<office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"A\">header</text:p></style:header></style:master-page></office:master-styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(bytes, path => Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "body", color = "112233" } }))));
        using var zip = new ZipArchive(new MemoryStream(bytes)); Assert.Equal("auto", (string?)TextDocumentConversionTests.Read(zip, "word/header1.xml").Descendants(W + "color").Single().Attribute(W + "val"));
    }

    [Fact]
    public async Task NumberingLabelsReuseTheSameAutomaticColorWriter()
    {
        using var input = TextDocumentConversionTests.Package("<text:list text:style-name=\"L\"><text:list-item><text:p>item</text:p></text:list-item></text:list>", "",
            "<office:styles><text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"><style:text-properties style:use-window-font-color=\"true\"/></text:list-level-style-number></text:list-style></office:styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(bytes, _ => { }); using var zip = new ZipArchive(new MemoryStream(bytes));
        var colors = TextDocumentConversionTests.Read(zip, "word/numbering.xml").Descendants(W + "color").ToArray(); Assert.NotEmpty(colors); Assert.All(colors, color => Assert.Equal("auto", (string?)color.Attribute(W + "val")));
    }

    [Fact]
    public async Task NoteTextUsesTheSameAutomaticPolicy()
    {
        using var input = TextDocumentConversionTests.Package("<text:p>before<text:note text:note-class=\"footnote\" text:id=\"n\"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name=\"P\">note</text:p></text:note-body></text:note>after</text:p>",
            "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties style:use-window-font-color=\"true\"/></style:style>", "");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(bytes, _ => { }); using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = TextDocumentConversionTests.Read(zip, "word/footnotes.xml").Descendants(W + "r").Single(r => string.Concat(r.Elements(W + "t").Select(t => t.Value)) == "note");
        Assert.Equal("auto", (string?)run.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val"));
    }

    [Fact]
    public async Task Odf14UsesTheSameColorPolicyProfile()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("automatic-text-color.odt.xml"); using var input = OdfVersionTests.Versioned(fixture.Input);
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task AdmissionsAndCancellationRefundTheBorrowedRoot()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("automatic-text-color.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static MemoryStream Source(string attributes) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>",
        "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties " + attributes + "/></style:style>", "");
}

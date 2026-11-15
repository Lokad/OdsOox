using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TextBackgroundTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("#000000", "000000")] [InlineData("#ffffff", "FFFFFF")]
    [InlineData("#aB12f0", "AB12F0")] [InlineData("transparent", "transparent")]
    public async Task SolidRgbAndExplicitTransparencyMapIndependentlyForTextAndParagraphs(string source, string expected)
    {
        foreach (var paragraph in new[] { false, true })
        {
            using var input = Source("fo:background-color=\"" + source + "\"", paragraph);
            await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
            {
                Assert.Empty(paragraph ? ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 0, background = expected } }))
                    : RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "keep", background = expected } })));
            });
        }
    }

    [Theory]
    [InlineData("")] [InlineData("#fff")] [InlineData("red")] [InlineData("#12345678")]
    [InlineData("Transparent")] [InlineData(" transparent ")] [InlineData("#12ZZ00")] [InlineData("&#xA0;#123456")]
    public async Task MalformedKnownColorsFailUnderBothPoliciesAndRefundOwnership(string value)
    {
        foreach (var paragraph in new[] { false, true })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source("fo:background-color=\"" + value + "\"", paragraph); using var output = new MemoryStream();
                using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
                var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
                Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("content.xml", error.Diagnostic.Part); Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DefaultStyleBackgroundsReachOtherwiseUnstyledContent(bool paragraph)
    {
        var group = paragraph ? "paragraph" : "text";
        using var input = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", "<office:styles><style:default-style style:family=\"paragraph\"><style:" + group + "-properties fo:background-color=\"#ABCDEF\"/></style:default-style></office:styles>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
            Assert.Empty(paragraph ? ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 0, background = "ABCDEF" } }))
                : RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "keep", background = "ABCDEF" } }))));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NamespaceAliasesAndRgbCaseDoNotChangeOutputBytes(bool paragraph)
    {
        using var original = Source("fo:background-color=\"#AABBCC\"", paragraph);
        using var alias = Source("xmlns:p=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" p:background-color=\"#aabbcc\"", paragraph);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(original), await TextDocumentConversionTests.ConvertBytes(alias));
    }

    [Fact]
    public async Task MissingBackgroundDeclarationsDoNotInventShading()
    {
        using var input = Source("", false); using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        foreach (var part in new[] { "word/document.xml", "word/styles.xml" }) { Assert.Empty(TextDocumentConversionTests.Read(zip, part).Descendants(W + "shd")); }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ForeignAttributesCannotReplaceTheOdfColor(bool paragraph)
    {
        using var input = Source("xmlns:x=\"urn:other\" x:background-color=\"#FF0000\" fo:background-color=\"#112233\"", paragraph);
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); using var control = Source("fo:background-color=\"#112233\"", paragraph);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(control), output.ToArray()); input.Position = 0; using var strict = new MemoryStream();
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(input, strict, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None))).Failure);
    }

    [Fact]
    public async Task BodyAndHeaderAutomaticStylesKeepTheirOwnBackgrounds()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"A\">body</text:p>",
            "<style:style style:name=\"A\" style:family=\"paragraph\" style:parent-style-name=\"P\"><style:paragraph-properties fo:background-color=\"#112233\"/><style:text-properties fo:background-color=\"#445566\"/></style:style>",
            "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"/></office:styles>"
            + "<office:automatic-styles><style:style style:name=\"A\" style:family=\"paragraph\"><style:paragraph-properties fo:background-color=\"#778899\"/><style:text-properties fo:background-color=\"#AABBCC\"/></style:style>"
            + "<style:page-layout style:name=\"Layout\"><style:page-layout-properties fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"1in\"/></style:page-layout></office:automatic-styles>"
            + "<office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"A\">header</text:p></style:header></style:master-page></office:master-styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(bytes, path => Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "body", background = "445566" } }))));
        using var zip = new ZipArchive(new MemoryStream(bytes)); var header = TextDocumentConversionTests.Read(zip, "word/header1.xml");
        Assert.Equal("778899", (string?)header.Descendants(W + "pPr").Elements(W + "shd").Single().Attribute(W + "fill"));
        Assert.Equal("AABBCC", (string?)header.Descendants(W + "rPr").Elements(W + "shd").Single().Attribute(W + "fill"));
    }

    [Fact]
    public async Task CellTextDefaultsAndExplicitRunResetsRemainSeparateFromCellFill()
    {
        using var input = TextDocumentConversionTests.Package("<table:table table:name=\"T\"><table:table-column table:style-name=\"Column\"/><table:table-row><table:table-cell table:style-name=\"Cell\"><text:p>base<text:span text:style-name=\"Off\">clear</text:span></text:p></table:table-cell></table:table-row></table:table>", "",
            "<office:styles><style:style style:name=\"Column\" style:family=\"table-column\"><style:table-column-properties style:column-width=\"2in\"/></style:style>"
            + "<style:style style:name=\"Cell\" style:family=\"table-cell\"><style:table-cell-properties fo:background-color=\"#99FF99\"/><style:text-properties fo:background-color=\"#FFFFCC\"/></style:style>"
            + "<style:style style:name=\"Off\" style:family=\"text\"><style:text-properties fo:background-color=\"transparent\"/></style:style></office:styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(bytes, path => Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "base", background = "FFFFCC" }, new { text = "clear", background = "transparent" } }))));
        using var zip = new ZipArchive(new MemoryStream(bytes)); Assert.Equal("99FF99", (string?)TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "tcPr").Elements(W + "shd").Single().Attribute(W + "fill"));
    }

    [Fact]
    public async Task NoteBodyParagraphAndTextBackgroundsKeepTheirIndependentLayers()
    {
        using var input = TextDocumentConversionTests.Package("<text:p>before<text:note text:note-class=\"footnote\" text:id=\"n\"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name=\"P\">note</text:p></text:note-body></text:note>after</text:p>",
            "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:background-color=\"#ABCDEF\"/><style:text-properties fo:background-color=\"#123456\"/></style:style>", "");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(bytes, _ => { }); using var zip = new ZipArchive(new MemoryStream(bytes));
        var note = TextDocumentConversionTests.Read(zip, "word/footnotes.xml").Descendants(W + "p").Single(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value)) == "note");
        Assert.Equal("ABCDEF", (string?)note.Element(W + "pPr")?.Element(W + "shd")?.Attribute(W + "fill"));
        var run = note.Descendants(W + "r").Single(r => string.Concat(r.Elements(W + "t").Select(t => t.Value)) == "note");
        Assert.Equal("123456", (string?)run.Element(W + "rPr")?.Element(W + "shd")?.Attribute(W + "fill"));
    }

    [Fact]
    public async Task NumberingLabelsUseTheSameRgbBackgroundWriter()
    {
        using var input = TextDocumentConversionTests.Package("<text:list text:style-name=\"L\"><text:list-item><text:p>item</text:p></text:list-item></text:list>", "",
            "<office:styles><text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"><style:text-properties fo:background-color=\"#ABCDEF\"/></text:list-level-style-number></text:list-style></office:styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(bytes, _ => { }); using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.All(TextDocumentConversionTests.Read(zip, "word/numbering.xml").Descendants(W + "rPr").Elements(W + "shd"), shade => Assert.Equal("ABCDEF", (string?)shade.Attribute(W + "fill")));
        Assert.NotEmpty(TextDocumentConversionTests.Read(zip, "word/numbering.xml").Descendants(W + "shd"));
    }

    [Fact]
    public async Task BackgroundImagesStillRequireLossPermissionAndDoNotHideTheSolidColor()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>",
            "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:background-color=\"#112233\"><style:background-image xlink:href=\"Pictures/unread.png\"/></style:paragraph-properties></style:style>", "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); await Inspect(output.ToArray(), path => Assert.Empty(ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 0, background = "112233" } }))));
        input.Position = 0; using var strict = new MemoryStream();
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(input, strict, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None))).Failure);
    }

    [Fact]
    public async Task AdmissionRefusalAndCancellationRefundAndPermitReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("text-backgrounds.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task PendingStyleWritesRetainOwnershipUntilCancellationCompletes()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("text-backgrounds.odt.xml"); using var input = new MemoryStream(fixture.Input); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/styles.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var task = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(task, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30)); if (task.IsCompleted) { await task; }
        var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(task.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task); Assert.Equal(0, budget.Current); input.Position = 0;
        using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, replay.ToArray()); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task Odf14UsesTheSameBackgroundProfile()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("text-backgrounds.odt.xml"); using var input = OdfVersionTests.Versioned(fixture.Input);
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    private static MemoryStream Source(string attributes, bool paragraph) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>",
        "<style:style style:name=\"P\" style:family=\"paragraph\"><style:" + (paragraph ? "paragraph" : "text") + "-properties " + attributes + "/></style:style>", "");

    internal static async Task Inspect(byte[] bytes, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); inspect(path); }
        finally { File.Delete(path); }
    }
}

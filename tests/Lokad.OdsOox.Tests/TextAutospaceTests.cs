using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TextAutospaceTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("none", false)]
    [InlineData("ideograph-alpha", true)]
    public async Task BothNativeScriptBoundaryFlagsRetainTheSourcePolicy(string mode, bool enabled)
    {
        using var input = Package(mode); var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, path => Assert.Empty(ParagraphFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { index = 0, autoSpaceDE = enabled, autoSpaceDN = enabled } }))));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("ideograph-alpha")]
    public async Task XmlTokenWhitespaceAndNamespaceAliasesPreserveNativeBytes(string mode)
    {
        using var plain = Package(mode); using var spaced = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "",
            "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties xmlns:layout=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" layout:text-autospace=\" &#x9;" + mode + "&#xA; \"/></style:style></office:styles>");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(plain), await TextDocumentConversionTests.ConvertBytes(spaced));
    }

    [Theory]
    [InlineData("")]
    [InlineData("true")]
    [InlineData("1")]
    [InlineData("None")]
    [InlineData("ideograph-numeric")]
    [InlineData("none ideograph-alpha")]
    [InlineData("\u00a0none\u00a0")]
    public async Task InvalidKnownModesFailUnderBothPoliciesAndRefundAdmission(string mode)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package(mode); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task MissingSourcePolicyAddsNoFlagsAndTheNativeReaderUsesTrueDefaults()
    {
        using var input = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", ""); var output = await TextDocumentConversionTests.ConvertBytes(input);
        using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Empty(TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "autoSpaceDE"));
        Assert.Empty(TextDocumentConversionTests.Read(zip, "word/styles.xml").Descendants(W + "autoSpaceDN"));
        await Inspect(output, path => Assert.Empty(ParagraphFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { index = 0, autoSpaceDE = true, autoSpaceDN = true } }))));
    }

    [Fact]
    public async Task InheritedCellListNoteAndHeaderParagraphsUseTheSharedPolicy()
    {
        const string off = "<style:paragraph-properties style:text-autospace=\"none\"/>";
        using var input = TextDocumentConversionTests.Package(
            "<text:p text:style-name=\"P\">body<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name=\"Off\">note</text:p></text:note-body></text:note></text:p>"
            + "<table:table><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table>"
            + "<text:list text:style-name=\"L\"><text:list-item><text:p text:style-name=\"Off\">list</text:p></text:list-item></text:list>",
            "<text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"/></text:list-style>",
            "<office:styles><style:default-style style:family=\"table-cell\">" + off + "</style:default-style><style:style style:name=\"Off\" style:family=\"paragraph\">" + off
            + "</style:style><style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"/></office:styles>"
            + "<office:automatic-styles><style:page-layout style:name=\"Layout\"><style:page-layout-properties fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"1in\"/></style:page-layout></office:automatic-styles>"
            + "<office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"Off\">header</text:p></style:header></style:master-page></office:master-styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(bytes, _ => { }); using var zip = new ZipArchive(new MemoryStream(bytes));
        foreach (var (part, text) in new[] { ("word/document.xml", "cell"), ("word/document.xml", "list"), ("word/footnotes.xml", "note"), ("word/header1.xml", "header") })
        {
            var paragraph = TextDocumentConversionTests.Read(zip, part).Descendants(W + "p").Single(p => TextDocumentConversionTests.Text(p) == text);
            Assert.Equal("0", (string?)paragraph.Element(W + "pPr")?.Element(W + "autoSpaceDE")?.Attribute(W + "val"));
            Assert.Equal("0", (string?)paragraph.Element(W + "pPr")?.Element(W + "autoSpaceDN")?.Attribute(W + "val"));
        }
    }

    [Fact]
    public async Task RefusalCancellationAndReplayRefundTheSharedAllowance()
    { using var input = Package("ideograph-alpha"); await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), TextDocumentConversionTests.Convert, 16 * 1024 * 1024); }

    [Fact]
    public async Task AForeignNamespaceRequiresLossPermissionAndDoesNotSetThePolicy()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "",
                "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties xmlns:other=\"urn:other\" other:text-autospace=\"none\"/></style:style></office:styles>");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict) { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            else
            {
                await conversion; Assert.Single(sink.Diagnostics); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                Assert.Empty(TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "autoSpaceDE"));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task PartLocalAutomaticPoliciesDoNotCrossBetweenBodyAndHeader()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"A\">body</text:p>",
            "<style:style style:name=\"A\" style:family=\"paragraph\" style:parent-style-name=\"P\"><style:paragraph-properties style:text-autospace=\"none\"/></style:style>",
            "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"/></office:styles>"
            + "<office:automatic-styles><style:style style:name=\"A\" style:family=\"paragraph\"><style:paragraph-properties style:text-autospace=\"ideograph-alpha\"/></style:style>"
            + "<style:page-layout style:name=\"Layout\"><style:page-layout-properties fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"1in\"/></style:page-layout></office:automatic-styles>"
            + "<office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"A\">header</text:p></style:header></style:master-page></office:master-styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(bytes, _ => { }); using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal("0", (string?)TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "autoSpaceDE").Single().Attribute(W + "val"));
        Assert.Equal("1", (string?)TextDocumentConversionTests.Read(zip, "word/header1.xml").Descendants(W + "autoSpaceDN").Single().Attribute(W + "val"));
    }

    [Fact]
    public async Task PendingStyleWritesKeepAdmissionThroughCancellationAndPermitReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("text-autospace.odt.xml"); using var input = new MemoryStream(fixture.Input); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/styles.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(conversion, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30)); if (conversion.IsCompleted) { await conversion; }
        var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current);
        input.Position = 0; using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, replay.ToArray()); Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Package(string mode) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "",
        "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties style:text-autospace=\"" + mode + "\"/></style:style></office:styles>");
    internal static async Task Inspect(byte[] bytes, Action<string> check)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); }
        finally { File.Delete(path); }
    }
}

public sealed class TextAutospaceIntentFixture() : SemanticFeatureFixture("text-autospace.odt.xml", "features/text-autospace-expectations.json", ["text-autospace"]) { }

public sealed class TextAutospaceIntentTests(TextAutospaceIntentFixture fixture) : IClassFixture<TextAutospaceIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public async Task DefaultsParentsEmptyChildrenAndAutomaticResetsMeetIndependentIntent()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "text-autospace"))); }

    [Theory]
    [InlineData("autoSpaceDE", "1")]
    [InlineData("autoSpaceDN", "1")]
    [InlineData("both", "1")]
    [InlineData("autoSpaceDE", "omit")]
    public async Task SchemaValidChangesToEitherBoundaryPolicyFailIntent(string property, string value)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var doc = TextDocumentConversionTests.Read(zip, "word/document.xml"); var paragraph = doc.Descendants(W + "p").ElementAt(1);
                if (property == "both")
                { foreach (var name in new[] { "autoSpaceDE", "autoSpaceDN" }) { paragraph.Element(W + "pPr")?.Element(W + name)?.SetAttributeValue(W + "val", value); } }
                else { paragraph.Element(W + "pPr")?.Element(W + property)?.SetAttributeValue(W + "val", value == "omit" ? null : value); }
                Replace(zip, "word/document.xml", doc);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "text-autospace"));
        });
    }

    [Fact]
    public async Task ARedirectedLiveMainPartCannotBeHiddenByCanonicalParagraphs()
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput()); output.Position = 0;
        NativeDocumentMutation.Redirect(output, "document.xml", "active-document.xml", "officeDocument");
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var doc = TextDocumentConversionTests.Read(zip, "word/active-document.xml");
            doc.Descendants(W + "p").ElementAt(1).Element(W + "pPr")?.Element(W + "autoSpaceDN")?.SetAttributeValue(W + "val", "1");
            Replace(zip, "word/active-document.xml", doc);
        }
        await TextAutospaceTests.Inspect(output.ToArray(), path => Assert.Contains("Paragraph numeric/East Asian spacing differs.",
            ContentExpectations.Check(path, Path.Combine(AppContext.BaseDirectory, "fixtures/features/text-autospace-expectations.json"), "text-autospace")));
    }

    [Fact]
    public async Task StyleInheritanceFollowsTheActiveRelationshipWithOldStylesIntact()
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput()); output.Position = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var doc = TextDocumentConversionTests.Read(zip, "word/document.xml"); doc.Descendants(W + "p").ElementAt(1).Element(W + "pPr")?.Element(W + "autoSpaceDE")?.Remove(); Replace(zip, "word/document.xml", doc);
        }
        NativeDocumentMutation.Redirect(output, "styles.xml", "active-styles.xml", "styles");
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/text-autospace-expectations.json");
        await TextAutospaceTests.Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "text-autospace")));
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var styles = TextDocumentConversionTests.Read(zip, "word/active-styles.xml");
            styles.Descendants(W + "style").Single(n => (string?)n.Element(W + "name")?.Attribute(W + "val") == "Off").Descendants(W + "autoSpaceDE").Single().SetAttributeValue(W + "val", "1");
            Replace(zip, "word/active-styles.xml", styles);
        }
        await TextAutospaceTests.Inspect(output.ToArray(), path => Assert.Contains("Paragraph Latin/East Asian spacing differs.", ContentExpectations.Check(path, expected, "text-autospace")));
    }

    private static void Replace(ZipArchive zip, string part, XDocument doc)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream); }
}

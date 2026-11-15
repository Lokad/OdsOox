using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ParagraphDirectionTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace S = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/paragraph-direction-expectations.json");

    [Fact]
    public async Task DefaultsCommonParentsAutomaticOverridesAndPageResetsMeetIndependentIntent()
    { var fixture = await FeatureFixtureSource.CreateAsync("paragraph-direction.odt.xml"); await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "paragraph-direction"))); }

    [Theory]
    [InlineData("lr-tb", "0")]
    [InlineData("lr", "0")]
    [InlineData("rl-tb", "1")]
    [InlineData("rl", "1")]
    [InlineData("page", "0")]
    public async Task HorizontalModesAndTheSupportedContainingLayoutHaveExplicitNativeFlags(string mode, string expected)
    {
        using var input = Package(mode, ""); var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Equal(expected, (string?)Assert.Single(Read(zip, "word/document.xml").Descendants(W + "bidi")).Attribute(W + "val")); Assert.Empty(Read(zip, "word/document.xml").Descendants(W + "rtl"));
    }

    [Theory]
    [InlineData("lr-tb", "lr")]
    [InlineData("rl-tb", "rl")]
    [InlineData("rl-tb", " \trl-tb\r\n")]
    public async Task AliasesAndTokenWhitespaceKeepIdenticalNativeBytes(string first, string second)
    { using var a = Package(first, ""); using var b = Package(second, ""); Assert.Equal(await TextDocumentConversionTests.ConvertBytes(a), await TextDocumentConversionTests.ConvertBytes(b)); }

    [Theory]
    [InlineData("left", "end")]
    [InlineData("right", "start")]
    [InlineData("start", "start")]
    [InlineData("end", "end")]
    [InlineData("center", "center")]
    public async Task PhysicalAndLogicalAlignmentsStayDistinctInRtlParagraphs(string source, string native)
    {
        using var input = Package("rl-tb", " fo:text-align=\"" + source + "\""); var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, path => Assert.Empty(ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 0, bidi = true, alignment = source } }))));
        using var zip = new ZipArchive(new MemoryStream(output)); Assert.Equal(native, (string?)Assert.Single(Read(zip, "word/document.xml").Descendants(W + "jc")).Attribute(W + "val"));
    }

    [Fact]
    public async Task AlignmentInAnAutomaticStyleUsesItsInheritedDirection()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"Automatic\">keep</text:p>", "<style:style style:name=\"Automatic\" style:family=\"paragraph\" style:parent-style-name=\"Right\"><style:paragraph-properties fo:text-align=\"left\"/></style:style>", "<office:styles><style:style style:name=\"Right\" style:family=\"paragraph\"><style:paragraph-properties style:writing-mode=\"rl-tb\"/></style:style></office:styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, path => Assert.Empty(ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 0, bidi = true, alignment = "left" } }))));
    }

    [Theory]
    [InlineData("tb-rl")]
    [InlineData("tb")]
    [InlineData("tb-lr")]
    [InlineData("sideways-rl")]
    [InlineData("sideways-lr")]
    public async Task OtherWritingModesRequireDiagnosedLossWithoutDroppingText(string mode)
    {
        using var input = Package(mode, ""); var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Empty(Read(zip, "word/document.xml").Descendants(W + "bidi")); Assert.Equal("keep", TextDocumentConversionTests.Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("RTL")]
    [InlineData("1")]
    [InlineData("rtl")]
    [InlineData("lr tb")]
    public async Task MalformedModesFailUnderBothPolicies(string mode)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        { using var input = Package(mode, ""); var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.InvalidInput, error.Failure); }
    }

    [Theory]
    [InlineData(0, "1")]
    [InlineData(1, "0")]
    public async Task SchemaValidFlagMutationsFailIndependentDirectionIntent(int index, string value)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("paragraph-direction.odt.xml"); using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => xml.Descendants(W + "p").ElementAt(index).Element(W + "pPr")?.Element(W + "bidi")?.SetAttributeValue(W + "val", value));
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph writing direction differs.", ContentExpectations.CheckNative(path, Expectations, "paragraph-direction")));
    }

    [Fact]
    public async Task SchemaValidAlignmentMutationFailsWithTheDirectionFlagUntouched()
    {
        using var input = Package("rl-tb", " fo:text-align=\"left\""); using var output = Copy(await TextDocumentConversionTests.ConvertBytes(input));
        Change(output, "word/document.xml", xml => xml.Descendants(W + "jc").Single().SetAttributeValue(W + "val", "start"));
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph alignment differs.", ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 0, bidi = true, alignment = "left" } }))));
    }

    [Fact]
    public async Task DirectionInheritanceFollowsTheActiveStylePartWithCanonicalPartsIntact()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("paragraph-direction.odt.xml"); using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => xml.Descendants(W + "p").ElementAt(1).Element(W + "pPr")?.Element(W + "bidi")?.Remove());
        NativeDocumentMutation.Redirect(output, "styles.xml", "active-styles.xml", "styles"); await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "paragraph-direction")));
        Change(output, "word/active-styles.xml", xml => xml.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Right").Descendants(W + "bidi").Single().SetAttributeValue(W + "val", "0"));
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph writing direction differs.", ContentExpectations.CheckNative(path, Expectations, "paragraph-direction")));
    }

    [Fact]
    public async Task ARedirectedMainPartCannotBeReplacedByCanonicalParagraphs()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("paragraph-direction.odt.xml"); using var output = Copy(fixture.Output); NativeDocumentMutation.Redirect(output, "document.xml", "active-document.xml", "officeDocument");
        Change(output, "word/active-document.xml", xml => xml.Descendants(W + "p").ElementAt(1).Element(W + "pPr")?.Element(W + "bidi")?.SetAttributeValue(W + "val", "0"));
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph writing direction differs.", ContentExpectations.CheckNative(path, Expectations, "paragraph-direction")));
    }

    [Fact]
    public async Task OmittedNativeFlagsHaveTheLtrDefault()
    {
        using var input = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", ""); var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, path => Assert.Empty(ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 0, bidi = false } }))));
    }

    [Fact]
    public async Task TableInheritanceStoriesNotesAndListsUseTheSameParagraphDirection()
    {
        const string rtl = "<style:paragraph-properties style:writing-mode=\"rl-tb\"/>";
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">body<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name=\"Right\">note</text:p></text:note-body></text:note></text:p><table:table><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table><text:list text:style-name=\"L\"><text:list-item><text:p text:style-name=\"Right\">list</text:p></text:list-item></text:list>", "<text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"/></text:list-style>", "<office:styles><style:default-style style:family=\"table-cell\">" + rtl + "</style:default-style><style:style style:name=\"Right\" style:family=\"paragraph\">" + rtl + "</style:style><style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"/></office:styles><office:automatic-styles><style:page-layout style:name=\"Layout\"/></office:automatic-styles><office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"Right\">header</text:p></style:header></style:master-page></office:master-styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        foreach (var (part, texts) in new[] { ("word/document.xml", new[] { "cell", "list" }), ("word/header1.xml", new[] { "header" }), ("word/footnotes.xml", new[] { "note" }) })
        { foreach (var text in texts) { var paragraph = Assert.Single(Read(zip, part).Descendants(W + "p"), p => TextDocumentConversionTests.Text(p) == text); Assert.Equal("1", (string?)paragraph.Element(W + "pPr")?.Element(W + "bidi")?.Attribute(W + "val")); } }
    }

    [Fact]
    public async Task ExplicitLayoutAndAutomaticDirectionExclusionsRemainDiagnosed()
    {
        foreach (var page in new[] { false, true })
        {
            using var input = Package("page", "");
            if (page) { Change(input, "styles.xml", xml => xml.Root?.Add(new XElement(XName.Get("automatic-styles", "urn:oasis:names:tc:opendocument:xmlns:office:1.0"), new XElement(S + "page-layout", new XAttribute(S + "name", "L"), new XElement(S + "page-layout-properties", new XAttribute(S + "writing-mode", "rl-tb")))))); }
            else { Change(input, "styles.xml", xml => xml.Descendants(S + "paragraph-properties").Single().SetAttributeValue(S + "writing-mode-automatic", "true")); }
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        }
    }

    [Fact]
    public async Task PendingStyleOutputRetainsAdmissionThroughCancellationAndReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("paragraph-direction.odt.xml"); using var input = Copy(fixture.Input); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/styles.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try { await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); }
        finally { output.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { } }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); input.Position = 0; using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public async Task AdmissionAndCancellationAcrossDirectionResolutionRefundTheRoot()
    { var fixture = await FeatureFixtureSource.CreateAsync("paragraph-direction.odt.xml"); await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024); }

    private static MemoryStream Package(string mode, string attributes) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "", "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties style:writing-mode=\"" + mode + "\"" + attributes + "/></style:style></office:styles>");
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static MemoryStream Copy(byte[] bytes) { var stream = new MemoryStream(); stream.Write(bytes); stream.Position = 0; return stream; }
    private static void Change(MemoryStream stream, string part, Action<XDocument> change) { using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true)) { var xml = Read(zip, part); change(xml); Write(zip, part, xml); } stream.Position = 0; }
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    private static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    { using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); } finally { Assert.Equal(0, budget.Current); } }
    private static async Task Inspect(byte[] bytes, Action<string> check)
    { var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx"); try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); } finally { File.Delete(path); } }
}

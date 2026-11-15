using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ParagraphPaginationTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/paragraph-pagination-expectations.json");

    [Fact]
    public async Task AuthoredEnabledDisabledInheritedAndResetParagraphsMeetIndependentIntent()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("paragraph-pagination.odt.xml");
        await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "paragraph-pagination")));
    }

    [Theory]
    [InlineData("0", "0", "0")]
    [InlineData("1", "1", "0")]
    [InlineData("0", "1", "0")]
    [InlineData("1", "0", "0")]
    [InlineData("2", "2", "1")]
    [InlineData("2", null, "1")]
    [InlineData(null, "2", "1")]
    public async Task PairedConstraintsMapAfterTheImplicitTwoLineDefault(string? orphans, string? widows, string expected)
    {
        using var input = Package(orphans, widows); var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Equal(expected, (string?)Read(zip, "word/document.xml").Descendants(W + "widowControl").Single().Attribute(W + "val"));
    }

    [Theory]
    [InlineData("+0002", "0002", "2", "2")]
    [InlineData("-0", "+000", "0", "0")]
    [InlineData("+001", "0001", "1", "1")]
    public async Task EquivalentNonNegativeIntegerSpellingsKeepIdenticalBytes(string left, string right, string first, string last)
    { using var a = Package(left, right); using var b = Package(first, last); Assert.Equal(await TextDocumentConversionTests.ConvertBytes(a), await TextDocumentConversionTests.ConvertBytes(b)); }

    [Theory]
    [InlineData("0", "2")]
    [InlineData("2", "0")]
    [InlineData("1", "2")]
    [InlineData("2", "1")]
    [InlineData(null, "0")]
    [InlineData("0", null)]
    public async Task IndependentOneSidedConstraintsRequireDiagnosedLoss(string? orphans, string? widows)
    {
        using var input = Package(orphans, widows);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("no single native flag", StringComparison.Ordinal)); await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output)); Assert.Empty(Read(zip, "word/document.xml").Descendants(W + "widowControl")); Assert.Equal("keep", TextDocumentConversionTests.Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
    }

    [Theory]
    [InlineData("3", "2")]
    [InlineData("2", "7")]
    [InlineData("99999999999999999999999999999999999999999999999999999999999999999", "2")]
    public async Task LargerValidCountsRemainUnsupportedWithoutOverflowOrClamping(string orphans, string widows)
    {
        using var input = Package(orphans, widows);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal("styles.xml", error.Diagnostic.Part);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Single(sink.Diagnostics); Assert.Contains("above two", sink.Diagnostics[0].Message, StringComparison.Ordinal); await Inspect(output, _ => { });
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("2.0")]
    [InlineData("2 0")]
    [InlineData("two")]
    [InlineData("2e0")]
    public async Task MalformedOrNegativeCountsFailForEitherPropertyUnderEitherPolicy(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            foreach (var first in new[] { true, false })
            {
                using var input = Package(first ? value : "2", first ? "2" : value);
                var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            }
        }
    }

    [Fact]
    public async Task OtherParagraphLayoutDoesNotDisappearBehindTheMappedCounts()
    {
        using var input = Package("2", "2"); Change(input, "styles.xml", xml => xml.Descendants(Style + "paragraph-properties").Single().SetAttributeValue(Fo + "line-height", "115%"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics); await Inspect(output, _ => { });
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(1, "1")]
    public async Task AValidMutationOfEitherFlagPolarityFailsTheIndependentIntent(int index, string value)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("paragraph-pagination.odt.xml"); using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => xml.Descendants(W + "p").ElementAt(index).Descendants(W + "widowControl").Single().SetAttributeValue(W + "val", value));
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph widow control differs.", ContentExpectations.CheckNative(path, Expectations, "paragraph-pagination")));
    }

    [Fact]
    public async Task InheritedFlagsResolveThroughTheActiveRenamedStylePart()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("paragraph-pagination.odt.xml"); using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => xml.Descendants(W + "p").ElementAt(1).Descendants(W + "widowControl").Single().Remove());
        Relocate(output, "styles.xml", "active-styles.xml", "styles"); await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "paragraph-pagination")));
        Change(output, "word/active-styles.xml", xml => xml.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Off").Descendants(W + "widowControl").Single().SetAttributeValue(W + "val", "1"));
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph widow control differs.", ContentExpectations.CheckNative(path, Expectations, "paragraph-pagination")));
    }

    [Fact]
    public async Task ARedirectedMainPartCannotBeReplacedByIntactCanonicalParagraphs()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("paragraph-pagination.odt.xml"); using var output = Copy(fixture.Output);
        Relocate(output, "document.xml", "active-document.xml", "officeDocument");
        Change(output, "word/active-document.xml", xml => xml.Descendants(W + "p").ElementAt(1).Descendants(W + "widowControl").Single().SetAttributeValue(W + "val", "1"));
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph widow control differs.", ContentExpectations.CheckNative(path, Expectations, "paragraph-pagination")));
    }

    [Fact]
    public async Task OmittedNativeControlUsesTheNativeEnabledDefault()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("paragraph-pagination.odt.xml"); using var output = Copy(fixture.Output);
        foreach (var part in new[] { "word/document.xml", "word/styles.xml" })
        { Change(output, part, xml => { foreach (var flag in xml.Descendants(W + "widowControl").Where(flag => (string?)flag.Attribute(W + "val") == "1").ToArray()) { flag.Remove(); } }); }
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "paragraph-pagination")));
    }

    [Fact]
    public async Task CellsHeadersNotesAndListParagraphsUseTheSameInheritedControls()
    {
        const string off = "<style:paragraph-properties fo:orphans=\"0\" fo:widows=\"0\"/>";
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">body<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name=\"Off\">note</text:p></text:note-body></text:note></text:p><table:table><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table><text:list text:style-name=\"L\"><text:list-item><text:p text:style-name=\"Off\">list</text:p></text:list-item></text:list>", "<text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"/></text:list-style>", "<office:styles><style:default-style style:family=\"table-cell\">" + off + "</style:default-style><style:style style:name=\"Off\" style:family=\"paragraph\">" + off + "</style:style><style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"/></office:styles><office:automatic-styles><style:page-layout style:name=\"Layout\"/></office:automatic-styles><office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"Off\">header</text:p></style:header></style:master-page></office:master-styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        foreach (var (part, texts) in new[] { ("word/document.xml", new[] { "cell", "list" }), ("word/header1.xml", new[] { "header" }), ("word/footnotes.xml", new[] { "note" }) })
        {
            foreach (var text in texts)
            {
                var paragraph = Assert.Single(Read(zip, part).Descendants(W + "p"), p => TextDocumentConversionTests.Text(p) == text);
                Assert.Equal("0", (string?)paragraph.Element(W + "pPr")?.Element(W + "widowControl")?.Attribute(W + "val"));
            }
        }
    }

    [Fact]
    public async Task PendingStylesRemainAdmittedThroughCancellationAndReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("paragraph-pagination.odt.xml"); using var input = Copy(fixture.Input); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/styles.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try { await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); }
        finally { output.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { } }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); input.Position = 0; using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public async Task AdmissionAndCancellationAcrossParagraphResolutionRefundTheRoot()
    { var fixture = await FeatureFixtureSource.CreateAsync("paragraph-pagination.odt.xml"); await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024); }

    private static MemoryStream Package(string? orphans, string? widows) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "", "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties" + (orphans is null ? "" : " fo:orphans=\"" + orphans + "\"") + (widows is null ? "" : " fo:widows=\"" + widows + "\"") + "/></style:style></office:styles>");
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static MemoryStream Copy(byte[] bytes) { var stream = new MemoryStream(); stream.Write(bytes); stream.Position = 0; return stream; }
    private static void Change(MemoryStream stream, string part, Action<XDocument> change) { using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true)) { var xml = Read(zip, part); change(xml); Write(zip, part, xml); } stream.Position = 0; }
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    private static void Relocate(MemoryStream output, string original, string active, string kind)
    {
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            Write(zip, "word/" + active, Read(zip, "word/" + original));
            if (kind == "officeDocument") { Write(zip, "word/_rels/" + active + ".rels", Read(zip, "word/_rels/" + original + ".rels")); }
            var types = Read(zip, "[Content_Types].xml"); var declaration = new XElement(types.Root?.Elements().Single(node => (string?)node.Attribute("PartName") == "/word/" + original) ?? throw new InvalidDataException()); declaration.SetAttributeValue("PartName", "/word/" + active); types.Root?.Add(declaration); Write(zip, "[Content_Types].xml", types);
        }
        Change(output, kind == "officeDocument" ? "_rels/.rels" : "word/_rels/document.xml.rels", xml => xml.Descendants().Single(node => ((string?)node.Attribute("Type"))?.EndsWith("/" + kind, StringComparison.Ordinal) == true).SetAttributeValue("Target", kind == "officeDocument" ? "word/" + active : active));
    }
    private static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    { using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); } finally { Assert.Equal(0, budget.Current); } }
    private static async Task Inspect(byte[] bytes, Action<string> check)
    { var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx"); try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); } finally { File.Delete(path); } }
}

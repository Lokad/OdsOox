using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class AsianFormattingTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/asian-formatting-expectations.json");
    private const string Metrics = "fo:font-size=\"12pt\" fo:font-weight=\"normal\" fo:font-style=\"normal\" style:font-size-asian=\"9pt\" style:font-weight-asian=\"bold\" style:font-style-asian=\"italic\" style:font-size-complex=\"14pt\"";

    [Fact]
    public async Task IndependentAuthoredTextSpansPreserveAsianMetricsAndNestedResets()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("asian-formatting.odt.xml");
        await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "asian-formatting")));
    }

    [Fact]
    public async Task NumericWeightAliasesAndEquivalentFamilyQuotingKeepIdenticalOutput()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("asian-formatting.odt.xml"); using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml =>
        {
            foreach (var attribute in xml.Descendants(Style + "text-properties").Attributes(Style + "font-weight-asian")) { attribute.Value = attribute.Value == "bold" ? "700" : "400"; }
            xml.Descendants(Style + "text-properties").First().SetAttributeValue(Style + "font-family-asian", "'Arial'");
        });
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task AbsoluteAsianSizeIsRetainedWithoutChangingLatinOnlyText()
    {
        // The exact formerly excluded input: the Asian metric belongs to the style,
        // while its current Latin characters must keep their ordinary size.
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>",
            "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties style:font-family-asian=\"Arial\" style:font-size-asian=\"10.5pt\"/></style:style>", "");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        var run = Run(Read(zip, "word/document.xml"), "keep"); Assert.Equal("24", Val(run, "sz"));
        Assert.Equal("Arial", (string?)run.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "eastAsia"));
        var projected = Read(zip, "word/styles.xml").Descendants(W + "style").Single(node => (string?)node.Element(W + "name")?.Attribute(W + "val") == "P (East Asian)");
        Assert.Equal("21", (string?)projected.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("ᄀ", true)]
    [InlineData("ᇿ", true)]
    [InlineData("ሀ", false)]
    [InlineData("一", true)]
    [InlineData("꓏", true)]
    [InlineData("가", true)]
    [InlineData("ｶ", true)]
    [InlineData("𠀀", true)]
    [InlineData("\U0002A6DF", true)]
    [InlineData("\U0002A6E0", false)]
    [InlineData("\U0002F800", true)]
    [InlineData("\U0002FA1F", true)]
    public async Task AuthoredOdfRangeAndSupplementaryBoundariesSelectTheExpectedMetrics(string text, bool asian)
    {
        using var input = Package("<text:p>" + text + "</text:p>", ""); var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        var run = Read(zip, "word/document.xml").Descendants(W + "r").Single();
        Assert.Equal(text, TextDocumentConversionTests.Text(run)); Assert.Equal(asian ? "18" : "24", Val(run, "sz"));
        Assert.Equal("28", Val(run, "szCs"));
    }

    [Fact]
    public async Task WeakScalarsUseThePrecedingScriptAcrossStyleAndExplicitSpaceBoundaries()
    {
        using var input = Package("<text:p>漢<text:s/><text:span text:style-name=\"Empty\">&#160;</text:span>字<text:tab/><text:s/>A</text:p>",
            "<style:style style:name=\"Empty\" style:family=\"text\"/>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output)); var runs = Read(zip, "word/document.xml").Descendants(W + "r").ToArray();
        Assert.Equal("漢 \u00a0字\t A", string.Concat(runs.Select(TextDocumentConversionTests.Text)));
        Assert.All(runs.Where(run => TextDocumentConversionTests.Text(run).Contains('\u00a0') || TextDocumentConversionTests.Text(run).Contains('漢') || TextDocumentConversionTests.Text(run).Contains('字')), run => Assert.Equal("18", Val(run, "sz")));
        Assert.All(runs.Where(run => run.Element(W + "tab") is not null || TextDocumentConversionTests.Text(run).Contains('A')), run => Assert.Equal("24", Val(run, "sz")));
    }

    [Fact]
    public async Task FieldCachesAndLanguageIntentSurvivePhysicalRunSplitting()
    {
        using var input = Package("<text:p>before<text:date style:data-style-name=\"Date\">A漢B</text:date>after</text:p>", "<number:date-style xmlns:number=\"urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0\" style:name=\"Date\" number:language=\"en\" number:country=\"US\"><number:year/></number:date-style>");
        Change(input, "styles.xml", xml => xml.Descendants(Style + "text-properties").First().SetAttributeValue(XName.Get("language", "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0"), "en"));
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        var expectations = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await File.WriteAllTextAsync(expectations, """
                {"documents":{"field":{"paragraphs":["beforeA漢Bafter"],"languages":[{"text":"A漢B","latin":"en-US"}],"runFormatting":[{"text":"漢","size":18,"bold":true,"italic":true},{"text":"A","size":24}]}}}
                """);
            await Inspect(output, path => Assert.Empty(ContentExpectations.CheckNative(path, expectations, "field")));
            using var mutated = Copy(output);
            Change(mutated, "word/document.xml", xml => Run(xml, "漢").Element(W + "rPr")?.Element(W + "lang")?.SetAttributeValue(W + "val", "fr-FR"));
            await Inspect(mutated.ToArray(), path => Assert.Contains("Run language differs: latin", ContentExpectations.CheckNative(path, expectations, "field")));
        }
        finally { File.Delete(expectations); }
    }

    [Fact]
    public async Task ACustomAsianNoteMarkUsesItsCitationMetricsInBothStories()
    {
        using var input = Package("<text:p>body<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation text:label=\"漢\">漢</text:note-citation><text:note-body><text:p>note</text:p></text:note-body></text:note></text:p>", "");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        foreach (var part in new[] { "word/document.xml", "word/footnotes.xml" }) { Assert.Equal("18", Val(Run(Read(zip, part), "漢"), "sz")); }
    }

    [Fact]
    public async Task APureAsianListLabelUsesTheLiveNumberingMetrics()
    {
        using var input = Label(false); var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Equal("18", (string?)LabelProperties(zip)?.Element(W + "sz")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedNativeLabelsWithDifferentMetricsRequireDiagnosedLoss(bool note)
    {
        using var input = note ? Package("<text:p>body<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation text:label=\"A漢\">A漢</text:note-citation><text:note-body><text:p>note</text:p></text:note-body></text:note></text:p>", "") : Label(true);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("within one native label", StringComparison.Ordinal)); await Inspect(output, _ => { });
    }

    [Theory]
    [InlineData("font-size-asian", "-1pt")]
    [InlineData("font-weight-asian", "heavy")]
    [InlineData("font-style-asian", "slanted")]
    public async Task InvalidKnownAsianValuesFailUnderEitherPolicy(string property, string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = StyledProperty(property, value);
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Theory]
    [InlineData("font-size-asian", "1%")]
    [InlineData("font-size-rel-asian", "2pt")]
    [InlineData("script-type", "latin")]
    public async Task OtherUnmappedScriptRulesStillRequireLossPermission(string property, string value)
    {
        using var input = StyledProperty(property, value);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); await Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.NotEmpty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("漢字", "sz", "22", "size")]
    [InlineData("漢字", "b", "0", "bold")]
    [InlineData("漢字", "i", "0", "italic")]
    [InlineData("Latin", "sz", "26", "size")]
    [InlineData("Latin", "b", "1", "bold")]
    [InlineData("Latin", "i", "1", "italic")]
    public async Task SchemaValidChangesToEitherScriptFailTheAuthoredTextIntent(string text, string name, string value, string property)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("asian-formatting.odt.xml"); using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => Run(xml, text).Element(W + "rPr")?.Element(W + name)?.SetAttributeValue(W + "val", value));
        await Inspect(output.ToArray(), path => Assert.Contains("Run formatting differs: " + property, ContentExpectations.CheckNative(path, Expectations, "asian-formatting")));
    }

    [Fact]
    public async Task AsianCharacterStylesRemainLiveWhenDirectFormattingIsInherited()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("asian-formatting.odt.xml"); using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => Run(xml, "漢字").Element(W + "rPr")?.Element(W + "sz")?.Remove());
        RelocateStyles(output); await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "asian-formatting")));
        Change(output, "word/active-styles.xml", xml => xml.Descendants(W + "style").Single(style => (string?)style.Attribute(W + "styleId") == "ADefault").Descendants(W + "sz").Single().SetAttributeValue(W + "val", "22"));
        await Inspect(output.ToArray(), path => Assert.Contains("Run formatting differs: size", ContentExpectations.CheckNative(path, Expectations, "asian-formatting")));
    }

    [Fact]
    public async Task ATextSelectionCanSplitAcrossEquivalentRunsAndStillDetectOneChangedPiece()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("asian-formatting.odt.xml"); using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml =>
        {
            var run = Run(xml, "漢字"); var second = new XElement(run); run.Element(W + "t")?.SetValue("漢"); second.Element(W + "t")?.SetValue("字"); run.AddAfterSelf(second);
        });
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "asian-formatting")));
        Change(output, "word/document.xml", xml => Run(xml, "字").Element(W + "rPr")?.Element(W + "sz")?.SetAttributeValue(W + "val", "22"));
        await Inspect(output.ToArray(), path => Assert.Contains("Run formatting differs: size", ContentExpectations.CheckNative(path, Expectations, "asian-formatting")));
    }

    [Fact]
    public async Task RepeatedTextRequiresAnExplicitParagraphSelector()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("asian-formatting.odt.xml"); var expected = JsonNode.Parse(await File.ReadAllTextAsync(Expectations)) ?? throw new InvalidDataException();
        var items = expected["documents"]?["asian-formatting"]?["runFormatting"]?.AsArray() ?? throw new InvalidDataException();
        items.Single(item => item?["text"]?.GetValue<string>() == "漢")?.AsObject().Remove("paragraph");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try { await File.WriteAllTextAsync(path, expected.ToJsonString()); await Inspect(fixture.Output, package => Assert.Contains("An intended formatting run is missing or ambiguous.", ContentExpectations.CheckNative(package, path, "asian-formatting"))); }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task CellDefaultsHeadersAndNoteBodiesUseTheSameScriptSelection()
    {
        using var input = TextDocumentConversionTests.Package("<table:table><table:table-column/><table:table-row><table:table-cell><text:p>A漢B</text:p></table:table-cell></table:table-row></table:table><text:p text:style-name=\"P\"><text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name=\"P\">note字</text:p></text:note-body></text:note></text:p>", "", "<office:styles><style:default-style style:family=\"table-cell\"><style:text-properties " + Metrics + "/></style:default-style><style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"><style:text-properties " + Metrics + "/></style:style></office:styles><office:automatic-styles><style:page-layout style:name=\"Layout\"/></office:automatic-styles><office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"P\">header文</text:p></style:header></style:master-page></office:master-styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Equal("18", Val(Run(Read(zip, "word/document.xml"), "漢"), "sz")); Assert.Equal("18", Val(Run(Read(zip, "word/footnotes.xml"), "字"), "sz"));
        Assert.Equal("18", Val(Run(Read(zip, "word/header1.xml"), "文"), "sz"));
    }

    [Fact]
    public async Task SupplementaryScalarsCrossBufferBoundariesWithoutHistoryGrowthOrBrokenPairs()
    {
        var text = new string('A', 4095) + "𠀀" + new string('漢', 8193) + "A";
        using var small = Package("<text:p>A漢</text:p>", ""); using var large = Package("<text:p>" + text + "</text:p>", "");
        using var first = new TrackingBudget(32 * 1024 * 1024); using var second = new TrackingBudget(32 * 1024 * 1024); using var smallOutput = new MemoryStream(); using var largeOutput = new MemoryStream();
        await TextDocumentConversionTests.Convert(small, smallOutput, first, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        await TextDocumentConversionTests.Convert(large, largeOutput, second, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.InRange(second.Peak - first.Peak, -65536, 65536); Assert.Equal(0, second.Current);
        await Inspect(largeOutput.ToArray(), _ => { }); using var zip = new ZipArchive(new MemoryStream(largeOutput.ToArray()));
        Assert.Equal(text, TextDocumentConversionTests.Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        Assert.All(Read(zip, "word/document.xml").Descendants(W + "r").Where(run => TextDocumentConversionTests.Text(run).Contains('漢') || TextDocumentConversionTests.Text(run).Contains("𠀀", StringComparison.Ordinal)), run => Assert.Equal("18", Val(run, "sz")));
    }

    [Fact]
    public async Task SuspendedSplitWritesRetainAdmissionThroughCancellationAndReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("asian-formatting.odt.xml"); using var input = Copy(fixture.Input); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/document.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try { await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); }
        finally { output.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { } }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); input.Position = 0; using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public async Task AdmissionAndCancellationAcrossScriptSplittingRefundTheBorrowedRoot()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("asian-formatting.odt.xml"); await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static MemoryStream Package(string body, string automatic) => TextDocumentConversionTests.Package(body, automatic, "<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties " + Metrics + "/></style:default-style></office:styles>");
    private static MemoryStream StyledProperty(string name, string value) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">漢</text:p>", "", "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties style:" + name + "=\"" + value + "\"/></style:style></office:styles>");
    private static MemoryStream Label(bool mixed) => Package("<text:list text:style-name=\"L\"><text:list-item><text:p>item</text:p></text:list-item></text:list>", "<text:list-style style:name=\"L\"><text:list-level-style-bullet text:level=\"1\" text:bullet-char=\"文\"" + (mixed ? " style:num-prefix=\"A\"" : "") + "><style:text-properties " + Metrics + "/></text:list-level-style-bullet></text:list-style>");
    private static XElement? LabelProperties(ZipArchive zip)
    {
        var id = (string?)Read(zip, "word/document.xml").Descendants(W + "numId").Single().Attribute(W + "val"); var numbering = Read(zip, "word/numbering.xml");
        var instance = numbering.Descendants(W + "num").Single(node => (string?)node.Attribute(W + "numId") == id); var pattern = (string?)instance.Element(W + "abstractNumId")?.Attribute(W + "val");
        return numbering.Descendants(W + "abstractNum").Single(node => (string?)node.Attribute(W + "abstractNumId") == pattern).Elements(W + "lvl").Single(node => (string?)node.Attribute(W + "ilvl") == "0").Element(W + "rPr");
    }
    private static string? Val(XElement run, string name) => (string?)run.Element(W + "rPr")?.Element(W + name)?.Attribute(W + "val");
    private static XElement Run(XDocument xml, string text) => xml.Descendants(W + "r").Single(run => TextDocumentConversionTests.Text(run) == text);
    private static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    { using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); } finally { Assert.Equal(0, budget.Current); } }
    private static MemoryStream Copy(byte[] bytes) { var output = new MemoryStream(); output.Write(bytes); output.Position = 0; return output; }
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    private static void Change(MemoryStream input, string part, Action<XDocument> change) { using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true)) { var xml = Read(zip, part); change(xml); Write(zip, part, xml); } input.Position = 0; }
    private static void RelocateStyles(MemoryStream output)
    {
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            Write(zip, "word/active-styles.xml", Read(zip, "word/styles.xml")); var types = Read(zip, "[Content_Types].xml"); var type = new XElement(types.Root?.Elements().Single(node => (string?)node.Attribute("PartName") == "/word/styles.xml") ?? throw new InvalidDataException());
            type.SetAttributeValue("PartName", "/word/active-styles.xml"); types.Root?.Add(type); Write(zip, "[Content_Types].xml", types);
        }
        Change(output, "word/_rels/document.xml.rels", xml => xml.Descendants().Single(node => ((string?)node.Attribute("Type"))?.EndsWith("/styles", StringComparison.Ordinal) == true).SetAttributeValue("Target", "active-styles.xml"));
    }
    private static async Task Inspect(byte[] bytes, Action<string> inspect)
    { var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx"); try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); inspect(path); } finally { File.Delete(path); } }
}

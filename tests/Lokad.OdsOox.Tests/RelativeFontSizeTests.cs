using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class RelativeFontSizeTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace Style = OdtStyle;
    private static readonly XNamespace Fo = OdtFo;
    private const string OdtStyle = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private const string OdtFo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/relative-font-size-expectations.json");

    [Fact]
    public async Task AuthoredParentSizesAndNestedRestorationMeetIndependentIntent()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("relative-font-sizes.odt.xml");
        await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "relative-font-sizes")));
    }

    [Fact]
    public async Task EquivalentExplicitSizesProduceIdenticalNativeBytes()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("relative-font-sizes.odt.xml"); using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml =>
        {
            foreach (var (name, latin, asian, complex) in new[] { ("Percent", "18pt", "12pt", "7pt"), ("Delta", "13pt", "8pt", "17pt"), ("Chain", "9pt", "6pt", "3.5pt"), ("Small", "6pt", "5pt", "7pt") })
            {
                var props = xml.Descendants(Style + "style").Single(node => (string?)node.Attribute(Style + "name") == name).Element(Style + "text-properties") ?? throw new InvalidDataException();
                foreach (var attribute in props.Attributes().Where(attribute => attribute.Name.LocalName.StartsWith("font-size-rel", StringComparison.Ordinal)).ToArray()) { attribute.Remove(); }
                props.SetAttributeValue(Fo + "font-size", latin); props.SetAttributeValue(Style + "font-size-asian", asian); props.SetAttributeValue(Style + "font-size-complex", complex);
            }
        });
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Theory]
    [InlineData("12.25pt", "50%", false, "12")]
    [InlineData("12.25pt", "200%", false, "49")]
    [InlineData("12.1pt", "150%", false, "36")]
    [InlineData("1pt", "100%", false, "2")]
    [InlineData("1638pt", "100%", false, "3276")]
    [InlineData("12pt", "1pc", true, "48")]
    [InlineData("12pt", "-0.5pt", true, "23")]
    public async Task AllThreeChannelsResolveBeforeNativeHalfPointRounding(string basis, string value, bool offset, string expected)
    {
        using var input = Parent(basis, value, offset); var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output)); var runs = Read(zip, "word/document.xml").Descendants(W + "r").ToArray();
        Assert.All(runs, run => { Assert.Equal(expected, Val(run, "sz")); Assert.Equal(expected, Val(run, "szCs")); });
    }

    [Fact]
    public async Task AFormerlyExcludedAsianOffsetUsesTheDeclaredTwelvePointFallback()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">漢</text:p>", "", "<office:styles>" + Definition("P", "paragraph", null, "style:font-size-rel-asian=\"2pt\"") + "</office:styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Equal("28", Val(Read(zip, "word/document.xml").Descendants(W + "r").Single(), "sz"));
    }

    [Fact]
    public async Task ParentlessCommonStylesUseTheirOwnFamilyDefaultRatherThanTheSurroundingText()
    {
        var defaults = "<style:default-style style:family=\"paragraph\"><style:text-properties " + Sizes("font-size", "10pt", false) + "/></style:default-style>"
            + "<style:default-style style:family=\"text\"><style:text-properties " + Sizes("font-size", "8pt", false) + "/></style:default-style>";
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">paragraph<text:span text:style-name=\"C\">span漢</text:span>after</text:p>", "", "<office:styles>" + defaults + Definition("P", "paragraph", null, Sizes("font-size", "150%", false)) + Definition("C", "text", null, Sizes("font-size", "150%", false)) + "</office:styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        foreach (var run in Read(zip, "word/document.xml").Descendants(W + "r"))
        { Assert.Equal(TextDocumentConversionTests.Text(run) == "span漢" ? "24" : "30", Val(run, "sz")); }
    }

    [Theory]
    [InlineData("-1%", false)]
    [InlineData("1e2%", false)]
    [InlineData("word%", false)]
    [InlineData("-pt", true)]
    [InlineData("+pt", true)]
    [InlineData("NaNpt", true)]
    public async Task MalformedSizeExpressionsFailUnderEitherLossPolicy(string value, bool offset)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Parent("12pt", value, offset); var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        }
    }

    [Theory]
    [InlineData("0%", false)]
    [InlineData("1%", false)]
    [InlineData("20000%", false)]
    [InlineData("79228162514264337593543950335%", false)]
    [InlineData("-12pt", true)]
    [InlineData("2000pt", true)]
    public async Task ValidDerivedSizesOutsideTheNativeProfileRequireDiagnosedLoss(string value, bool offset)
    {
        using var input = Parent("12pt", value, offset);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(3, sink.Diagnostics.Count); Assert.All(sink.Diagnostics, diagnostic => Assert.Equal("styles.xml", diagnostic.Part)); await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output)); Assert.All(Read(zip, "word/document.xml").Descendants(W + "r"), run => Assert.Equal("24", Val(run, "sz")));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AutomaticAndDefaultStylesDoNotAcquireACommonStyleParent(bool automatic, bool offset)
    {
        var properties = Sizes(offset ? "font-size-rel" : "font-size", offset ? "2pt" : "150%", offset);
        using var input = TextDocumentConversionTests.Package("<text:p" + (automatic ? " text:style-name=\"P\"" : "") + ">A漢</text:p>", automatic ? Definition("P", "paragraph", null, properties) : "", automatic ? "" : "<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties " + properties + "/></style:default-style></office:styles>");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Equal(3, sink.Diagnostics.Count); await Inspect(output, _ => { });
    }

    [Fact]
    public async Task ConcurrentNonzeroOffsetAndSizeRequireAnExplicitLossDecisionRegardlessOfAttributeOrder()
    {
        byte[]? baseline = null;
        foreach (var properties in new[] { "fo:font-size=\"20pt\" style:font-size-rel=\"2pt\"", "style:font-size-rel=\"2pt\" fo:font-size=\"20pt\"" })
        {
            using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "", "<office:styles>" + Definition("P", "paragraph", null, properties) + "</office:styles>");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics);
            using var zip = new ZipArchive(new MemoryStream(output)); Assert.Equal("40", Val(Read(zip, "word/document.xml").Descendants(W + "r").Single(), "sz"));
            if (baseline is null) { baseline = output; } else { Assert.Equal(baseline, output); }
        }
    }

    [Fact]
    public async Task AZeroOffsetWithAnExplicitSizeIsEquivalentToThatSizeAlone()
    {
        using var left = Parent("12pt", "20pt", false); using var right = Copy(left.ToArray());
        Change(right, "styles.xml", xml => xml.Descendants(Style + "style").Single(node => (string?)node.Attribute(Style + "name") == "P").Element(Style + "text-properties")?.SetAttributeValue(Style + "font-size-rel", "0pt"));
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(left), await TextDocumentConversionTests.ConvertBytes(right));
    }

    [Fact]
    public async Task OffsetsComposeWithTheirResolvedParentAndAbsoluteChildrenResetTheExpression()
    {
        var common = Definition("Base", "paragraph", null, "fo:font-size=\"12.25pt\"") + Definition("Percent", "paragraph", "Base", "fo:font-size=\"150%\"")
            + Definition("Offset", "paragraph", "Percent", "style:font-size-rel=\"1pt\"") + Definition("Reset", "paragraph", "Offset", "fo:font-size=\"10pt\"");
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"Offset\">Offset</text:p><text:p text:style-name=\"Reset\">Reset</text:p>", "", "<office:styles>" + common + "</office:styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output)); var runs = Read(zip, "word/document.xml").Descendants(W + "r").ToArray();
        Assert.Equal("39", Val(runs[0], "sz")); Assert.Equal("20", Val(runs[1], "sz"));
    }

    [Fact]
    public async Task CommonCellStylesResolveTheirOwnParentBeforeRowColumnAndParagraphComposition()
    {
        using var input = TextDocumentConversionTests.Package("<table:table><table:table-column/><table:table-row><table:table-cell table:style-name=\"Cell\"><text:p>A漢</text:p></table:table-cell></table:table-row></table:table>", "", "<office:styles>" + Definition("Base", "table-cell", null, Sizes("font-size", "10pt", false)) + Definition("Cell", "table-cell", "Base", Sizes("font-size", "150%", false)) + "</office:styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output)); Assert.All(Read(zip, "word/document.xml").Descendants(W + "r"), run => { Assert.Equal("30", Val(run, "sz")); Assert.Equal("30", Val(run, "szCs")); });
    }

    [Fact]
    public async Task ResolvedStylesServeHeaderNoteFieldAndNativeNumberingPaths()
    {
        var common = Definition("Base", "paragraph", null, Sizes("font-size", "10pt", false)) + Definition("P", "paragraph", "Base", Sizes("font-size", "150%", false))
            + Definition("TextBase", "text", null, Sizes("font-size", "8pt", false)) + Definition("C", "text", "TextBase", Sizes("font-size", "50%", false));
        common = common.Replace("style:name=\"P\"", "style:name=\"P\" style:master-page-name=\"Page\"", StringComparison.Ordinal);
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\"><text:page-number>2</text:page-number><text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name=\"P\">note漢</text:p></text:note-body></text:note></text:p><text:list text:style-name=\"L\"><text:list-item><text:p>item</text:p></text:list-item></text:list>", "", "<office:styles>" + common + "<text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\" text:style-name=\"C\"/></text:list-style></office:styles><office:automatic-styles><style:page-layout style:name=\"Layout\"/></office:automatic-styles><office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"P\">header漢</text:p></style:header></style:master-page></office:master-styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        foreach (var part in new[] { "word/header1.xml", "word/footnotes.xml" }) { Assert.All(Read(zip, part).Descendants(W + "r").Where(run => run.Element(W + "t") is not null), run => Assert.Equal("30", Val(run, "sz"))); }
        Assert.Contains(Read(zip, "word/document.xml").Descendants(W + "r"), run => TextDocumentConversionTests.Text(run) == "2" && Val(run, "sz") == "30");
        Assert.All(Read(zip, "word/numbering.xml").Descendants(W + "lvl"), level => Assert.Equal("8", (string?)level.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val")));
    }

    [Fact]
    public async Task ResolvedNativeStyleInheritanceRemainsLiveInTheIndependentIntent()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("relative-font-sizes.odt.xml"); using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => xml.Descendants(W + "r").Single(run => TextDocumentConversionTests.Text(run) == "Percent").Element(W + "rPr")?.Element(W + "sz")?.Remove());
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "relative-font-sizes")));
        Change(output, "word/styles.xml", xml => xml.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Percent").Element(W + "rPr")?.Element(W + "sz")?.SetAttributeValue(W + "val", "38"));
        await Inspect(output.ToArray(), path => Assert.Contains("Run formatting differs: size", ContentExpectations.CheckNative(path, Expectations, "relative-font-sizes")));
    }

    [Fact]
    public async Task DeepRelativeInheritanceUsesAnIterativeAdmittedPath()
    {
        var styles = new StringBuilder(Definition("P0", "paragraph", null, "fo:font-size=\"12pt\""));
        for (var index = 1; index <= 1024; index++) { styles.Append(Definition("P" + index, "paragraph", "P" + (index - 1), "fo:font-size=\"100%\"")); }
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P1024\">keep</text:p>", "", "<office:styles>" + styles + "</office:styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); using var zip = new ZipArchive(new MemoryStream(output)); Assert.Equal("24", Val(Read(zip, "word/document.xml").Descendants(W + "r").Single(), "sz"));
    }

    [Fact]
    public async Task SuspendedStyleSerializationRemainsOwnedThroughCancellationAndReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("relative-font-sizes.odt.xml"); using var input = Copy(fixture.Input); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/styles.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try { await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); }
        finally { output.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { } }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); input.Position = 0; using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public async Task AdmissionAndCancellationAcrossSourceResolutionRefundTheBorrowedRoot()
    { var fixture = await FeatureFixtureSource.CreateAsync("relative-font-sizes.odt.xml"); await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024); }

    private static MemoryStream Parent(string basis, string value, bool offset) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">A漢العربية</text:p>", "", "<office:styles>" + Definition("Base", "paragraph", null, Sizes("font-size", basis, false)) + Definition("P", "paragraph", "Base", Sizes(offset ? "font-size-rel" : "font-size", value, offset)) + "</office:styles>");
    private static string Sizes(string property, string value, bool style) => (style ? "style:" : "fo:") + property + "=\"" + value + "\" style:" + property + "-asian=\"" + value + "\" style:" + property + "-complex=\"" + value + "\"";
    private static string Definition(string name, string family, string? parent, string properties) => "<style:style style:name=\"" + name + "\" style:family=\"" + family + "\"" + (parent is null ? "" : " style:parent-style-name=\"" + parent + "\"") + "><style:text-properties " + properties + "/></style:style>";
    private static string? Val(XElement run, string name) => (string?)run.Element(W + "rPr")?.Element(W + name)?.Attribute(W + "val");
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static MemoryStream Copy(byte[] bytes) { var stream = new MemoryStream(); stream.Write(bytes); stream.Position = 0; return stream; }
    private static void Change(MemoryStream stream, string part, Action<XDocument> change) { using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true)) { var xml = Read(zip, part); change(xml); zip.GetEntry(part)?.Delete(); using var target = zip.CreateEntry(part).Open(); xml.Save(target); } stream.Position = 0; }
    private static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    { using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); } finally { Assert.Equal(0, budget.Current); } }
    private static async Task Inspect(byte[] bytes, Action<string> check)
    { var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx"); try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); } finally { File.Delete(path); } }
}

using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TextPositionTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    internal const string Defaults = "<style:default-style style:family=\"paragraph\"><style:text-properties fo:font-size=\"20pt\" style:font-size-asian=\"20pt\" style:font-size-complex=\"20pt\"/></style:default-style>";

    [Theory]
    [InlineData("super", "superscript")]
    [InlineData("sub", "subscript")]
    public async Task AutomaticPlacementRetainsNativeDirectionAndUnscaledBaseSize(string value, string alignment)
    {
        using var input = Source(value);
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "x", size = 40, baselinePosition = 0, verticalAlignment = alignment } }))));
    }

    [Theory]
    [InlineData("25% 50%", 10, 20)]
    [InlineData("-25% 50%", -10, 20)]
    [InlineData("0% 100%", 0, 40)]
    [InlineData("0% 50%", 0, 20)]
    [InlineData("25%", 10, 23)]
    [InlineData("super 50%", 13, 20)]
    [InlineData("sub 150%", -3, 60)]
    [InlineData("0.625% 100%", 0, 40)]
    [InlineData("1.25% 100%", 1, 40)]
    [InlineData("-1.25% 100%", -1, 40)]
    [InlineData("7920% 100%", 3168, 40)]
    [InlineData("-7920% 100%", -3168, 40)]
    [InlineData("0% 5%", 0, 2)]
    [InlineData("0% 8190%", 0, 3276)]
    public async Task ExplicitOffsetsAndHeightsResolveOnceToNativeHalfPoints(string value, int position, int size)
    {
        using var input = Source(value);
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "x", size, baselinePosition = position, verticalAlignment = "baseline" } }))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Super")]
    [InlineData("baseline")]
    [InlineData("50pt")]
    [InlineData("super sub")]
    [InlineData("25% 50% extra")]
    [InlineData("25% 50")]
    [InlineData("25% foo%")]
    [InlineData("1e2%")]
    [InlineData("NaN%")]
    [InlineData("\u00a0super\u00a0")]
    public async Task MalformedPositionGroupsFailUnderBothLossPolicies(string value)
    { using var input = Source(value); await Failure(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("20000% 100%")]
    [InlineData("-20000% 100%")]
    [InlineData("25% 0%")]
    [InlineData("sub -50%")]
    [InlineData("super 20000%")]
    [InlineData("25% 1%")]
    [InlineData("9999999999999999999999999999999999999999999999%")]
    public async Task ValidButUnrepresentablePositionOrSizeDomainsAreHardFormatLimits(string value)
    { using var input = Source(value); await Failure(input, ConversionFailure.UnsupportedInput); }

    [Theory]
    [InlineData("super")]
    [InlineData("25% 50%")]
    public async Task XmlWhitespaceAndPrefixAliasesHaveIdenticalBytes(string value)
    {
        using var plain = Source(value);
        using var alias = Package(Defaults + "<style:style style:name=\"P\" style:family=\"text\"><style:text-properties xmlns:p=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" p:text-position=\" &#x9;" + value.Replace(" ", " &#xA; ", StringComparison.Ordinal) + "&#xA; \"/></style:style>", "", "<text:p><text:span text:style-name=\"P\">x</text:span></text:p>");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(plain), await TextDocumentConversionTests.ConvertBytes(alias));
    }

    [Fact]
    public async Task RelativeCharacterStylesBindAtEachUseInsteadOfChoosingADefinitionFont()
    {
        using var input = Package(Defaults + "<style:style style:name=\"P\" style:family=\"text\"><style:text-properties style:text-position=\"25% 50%\"/></style:style>"
            + "<style:style style:name=\"Large\" style:family=\"paragraph\"><style:text-properties fo:font-size=\"32pt\"/></style:style>", "",
            "<text:p><text:span text:style-name=\"P\">small</text:span></text:p><text:p text:style-name=\"Large\"><text:span text:style-name=\"P\">large</text:span></text:p>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "small", size = 20, baselinePosition = 10 }, new { text = "large", size = 32, baselinePosition = 16 } }))));
    }

    [Theory]
    [InlineData("&#x200D;", "\u200D", 6)]
    [InlineData("&#xA0;", "\u00A0", 6)]
    [InlineData("&#x301;", "\u0301", 10)]
    public async Task ScriptHistoryAndOdfClassificationApplyBeforePositionStarts(string entity, string text, int offset)
    {
        const string named = "<style:default-style style:family=\"paragraph\"><style:text-properties fo:font-size=\"20pt\" style:font-size-complex=\"12pt\"/></style:default-style>"
            + "<style:style style:name=\"P\" style:family=\"text\"><style:text-properties style:text-position=\"25% 50%\"/></style:style>";
        using var input = Package(named, "", "<text:p>א<text:span text:style-name=\"P\">" + entity + "</text:span>B</text:p>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text, complexSize = 12, baselinePosition = offset } }))));
    }

    [Fact]
    public async Task ParagraphDefaultsAndCellOverridesUseTheSamePositionGroup()
    {
        using var input = Package(Defaults + "<style:style style:name=\"Column\" style:family=\"table-column\"><style:table-column-properties style:column-width=\"2in\"/></style:style>"
            + "<style:style style:name=\"Cell\" style:family=\"table-cell\"><style:text-properties style:text-position=\"25% 50%\"/></style:style>"
            + "<style:style style:name=\"Reset\" style:family=\"paragraph\"><style:text-properties style:text-position=\"0% 100%\"/></style:style>", "",
            "<table:table table:name=\"T\"><table:table-column table:style-name=\"Column\"/><table:table-row><table:table-cell table:style-name=\"Cell\"><text:p>raised</text:p><text:p text:style-name=\"Reset\">normal</text:p></table:table-cell></table:table-row></table:table>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "raised", size = 20, baselinePosition = 10 }, new { text = "normal", size = 40, baselinePosition = 0 } }))));
    }

    [Fact]
    public async Task AutomaticPositionsStayInTheDeclaringBodyOrHeaderPart()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"A\">body</text:p>",
            "<style:style style:name=\"A\" style:family=\"paragraph\" style:parent-style-name=\"P\"><style:text-properties style:text-position=\"-25% 50%\"/></style:style>",
            "<office:styles>" + Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"/></office:styles>"
            + "<office:automatic-styles><style:style style:name=\"A\" style:family=\"paragraph\"><style:text-properties style:text-position=\"sub\"/></style:style>"
            + "<style:page-layout style:name=\"Layout\"><style:page-layout-properties fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"1in\"/></style:page-layout></office:automatic-styles>"
            + "<office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"A\">header</text:p></style:header></style:master-page></office:master-styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "body", size = 20, baselinePosition = -10, verticalAlignment = "baseline" } }))));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var header = TextDocumentConversionTests.Read(zip, "word/header1.xml");
        Assert.NotEmpty(header.Descendants(W + "vertAlign"));
        Assert.All(header.Descendants(W + "vertAlign"), value => Assert.Equal("subscript", (string?)value.Attribute(W + "val")));
        Assert.Equal("40", (string?)header.Descendants(W + "r").Single().Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
    }

    [Fact]
    public async Task ExplicitZeroClearsAnInheritedParagraphOffset()
    {
        using var input = Package(Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties style:text-position=\"25% 50%\"/></style:style>"
            + "<style:style style:name=\"R\" style:family=\"text\"><style:text-properties style:text-position=\"0% 100%\"/></style:style>", "", "<text:p text:style-name=\"P\">u<text:span text:style-name=\"R\">n</text:span>v</text:p>");
        using var bytes = new MemoryStream();
        bytes.Write(await TextDocumentConversionTests.ConvertBytes(input));
        bytes.Position = 0;
        var intent = JsonSerializer.SerializeToElement(new[] { new { text = "n", size = 40, baselinePosition = 0 } });
        await Inspect(bytes.ToArray(), path => Assert.Empty(RunFormattingExpectations.Check(path, intent)));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            foreach (var part in new[] { "word/document.xml", "word/styles.xml" })
            {
                var xml = TextDocumentConversionTests.Read(zip, part);
                xml.Descendants(W + "position").Where(value => (string?)value.Attribute(W + "val") == "0").Remove();
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                xml.Save(stream);
            }
        }
        await Inspect(bytes.ToArray(), path => Assert.Contains("Run formatting differs: baselinePosition", RunFormattingExpectations.Check(path, intent)));
    }

    [Fact]
    public async Task BoundNumberingAndExplicitNoteCitationStylesRetainPosition()
    {
        using var input = Package(Defaults + "<style:style style:name=\"C\" style:family=\"text\"><style:text-properties style:text-position=\"25% 50%\"/></style:style>"
            + "<text:notes-configuration text:note-class=\"footnote\" text:citation-style-name=\"C\" text:citation-body-style-name=\"C\"/>"
            + "<text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"><style:text-properties fo:font-size=\"20pt\" style:text-position=\"25% 50%\"/></text:list-level-style-number></text:list-style>", "",
            "<text:list text:style-name=\"L\"><text:list-item><text:p>item</text:p></text:list-item></text:list><text:p>Call<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p>body</text:p></text:note-body></text:note></text:p>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, _ => { });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var labels = TextDocumentConversionTests.Read(zip, "word/numbering.xml").Descendants(W + "rPr").ToArray();
        Assert.NotEmpty(labels);
        Assert.All(labels, properties =>
        {
            Assert.Equal("10", (string?)properties.Element(W + "position")?.Attribute(W + "val"));
            Assert.Equal("20", (string?)properties.Element(W + "sz")?.Attribute(W + "val"));
        });
        foreach (var (part, marker) in new[] { ("word/document.xml", "footnoteReference"), ("word/footnotes.xml", "footnoteRef") })
        {
            var run = TextDocumentConversionTests.Read(zip, part).Descendants(W + marker).Single().Parent;
            Assert.Equal("10", (string?)run?.Element(W + "rPr")?.Element(W + "position")?.Attribute(W + "val"));
            Assert.Equal("20", (string?)run?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
        }
    }

    [Theory]
    [InlineData("0% 100%", "baseline", "0", "40")]
    [InlineData("25% 50%", "baseline", "10", "20")]
    [InlineData("sub", "subscript", "0", "40")]
    public async Task ImplicitNoteMarkersRetainTheSurroundingPositionGroup(string parentPosition, string alignment, string position, string size)
    {
        using var input = Package(Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties style:text-position=\"" + parentPosition + "\"/></style:style>", "",
            "<text:p text:style-name=\"P\">Call<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p>body</text:p></text:note-body></text:note></text:p>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, _ => { });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "footnoteReference").Single().Parent;
        Assert.Equal(alignment, (string?)run?.Element(W + "rPr")?.Element(W + "vertAlign")?.Attribute(W + "val"));
        Assert.Equal(position, (string?)run?.Element(W + "rPr")?.Element(W + "position")?.Attribute(W + "val"));
        Assert.Equal(size, (string?)run?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("漢א", "20pt", true)]
    [InlineData("漢א", "16pt", false)]
    [InlineData("Aא", "12pt", true)]
    public async Task MixedScriptNoteLabelsCompareTheFontBasesActuallyUsed(string label, string complexSize, bool needsLoss)
    {
        var named = Defaults.Replace("style:font-size-asian=\"20pt\"", "style:font-size-asian=\"16pt\"", StringComparison.Ordinal)
            .Replace("style:font-size-complex=\"20pt\"", "style:font-size-complex=\"" + complexSize + "\"", StringComparison.Ordinal)
            + "<style:style style:name=\"P\" style:family=\"text\"><style:text-properties style:text-position=\"25% 50%\"/></style:style>";
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package(named, "", "<text:p><text:span text:style-name=\"P\">Call<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation text:label=\"" + label
                + "\">1</text:note-citation><text:note-body><text:p>body</text:p></text:note-body></text:note></text:span></text:p>");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (needsLoss && policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            else
            {
                await conversion;
                Assert.Equal(needsLoss, sink.Diagnostics.Any(item => item.Code == ConversionDiagnosticCode.UnsupportedContent));
                await Inspect(output.ToArray(), _ => { });
                using var zip = new ZipArchive(new MemoryStream(output.ToArray()));
                var run = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "r").Single(run => string.Concat(run.Descendants(W + "t").Select(text => text.Value)) == label);
                Assert.Equal(needsLoss ? "10" : "8", (string?)run.Element(W + "rPr")?.Element(W + "position")?.Attribute(W + "val"));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("super", true)]
    [InlineData("25% 50%", false)]
    public async Task UnboundLabelsKeepAutomaticPlacementButDiagnoseSizeDependentPlacement(string value, bool automatic)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"><style:text-properties style:text-position=\"" + value + "\"/></text:list-level-style-number></text:list-style>", "", "<text:list text:style-name=\"L\"><text:list-item><text:p>item</text:p></text:list-item></text:list>");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (!automatic && policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            else
            {
                await conversion;
                Assert.Equal(automatic, sink.Diagnostics.Count == 0);
                await Inspect(output.ToArray(), _ => { });
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task ImageAndTextBaselineOffsetsComposeBeforeTheSharedNativeBound()
    {
        var named = "<office:styles>" + Defaults + "<style:style style:name=\"P\" style:family=\"text\"><style:text-properties style:text-position=\"25% 100%\"/></style:style></office:styles>";
        using var input = TextDocumentImageTests.ImagePackage("<text:p><text:span text:style-name=\"P\">" + TextDocumentImageTests.Frame("svg:width=\"30pt\" svg:height=\"18pt\"") + "</text:span></text:p>",
            TextDocumentImageTests.InlineStyle.Replace("style:vertical-pos=\"bottom\"", "style:vertical-pos=\"top\"", StringComparison.Ordinal), named, TextDocumentImageTests.Png, "image/png");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, _ => { });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "drawing").Single().Parent;
        Assert.Equal("-26", (string?)run?.Element(W + "rPr")?.Element(W + "position")?.Attribute(W + "val"));
    }

    [Fact]
    public async Task InlineImageOffsetsAlsoRejectTheFormerTenfoldBaselineRange()
    {
        using var input = TextDocumentImageTests.ImagePackage("<text:p>" + TextDocumentImageTests.Frame("svg:width=\"30pt\" svg:height=\"18pt\" svg:y=\"23in\"") + "</text:p>",
            TextDocumentImageTests.InlineStyle.Replace("style:vertical-pos=\"bottom\"", "style:vertical-pos=\"from-top\"", StringComparison.Ordinal), "", TextDocumentImageTests.Png, "image/png");
        await Failure(input, ConversionFailure.UnsupportedInput);
    }

    [Fact]
    public async Task AdmissionCancellationAndOdf14ReplayUseTheSameSource()
    {
        var source = await FeatureFixtureSource.CreateAsync("text-position.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
        using var input = OdfVersionTests.Versioned(source.Input);
        Assert.Equal(source.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    internal static MemoryStream Source(string value) => Package(Defaults + "<style:style style:name=\"P\" style:family=\"text\"><style:text-properties style:text-position=\"" + value + "\"/></style:style>", "", "<text:p><text:span text:style-name=\"P\">x</text:span></text:p>");
    private static MemoryStream Package(string named, string automatic, string body) => TextDocumentConversionTests.Package(body, automatic, "<office:styles>" + named + "</office:styles>");
    private static async Task Failure(MemoryStream input, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget,
                new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(failure, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }
    internal static async Task Inspect(byte[] bytes, Action<string> check)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); }
        finally { File.Delete(path); }
    }
}

public sealed class TextPositionFixture() : SemanticFeatureFixture("text-position.odt.xml", "features/text-position-expectations.json", ["text-position"]) { }

public sealed class TextPositionIntentTests(TextPositionFixture fixture) : IClassFixture<TextPositionFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    [Fact]
    public async Task AutomaticAndExplicitPositionsHeightsAndScriptBasesMeetIntent()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "text-position"))); }

    [Theory]
    [InlineData(0, "vertAlign", "subscript")]
    [InlineData(2, "position", "5")]
    [InlineData(2, "sz", "40")]
    [InlineData(10, "position", "10")]
    public async Task SchemaValidAlignmentShiftSizeAndScriptBaseChangesFailIntent(int index, string property, string value)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
                var run = index == 10 ? xml.Descendants(W + "p").ElementAt(index).Descendants(W + "r").Single(r => string.Concat(r.Descendants(W + "t").Select(t => t.Value)) == "א")
                    : xml.Descendants(W + "p").ElementAt(index).Descendants(W + "r").Single(r => string.Concat(r.Descendants(W + "t").Select(t => t.Value)) == "x");
                run.Element(W + "rPr")?.Element(W + property)?.SetAttributeValue(W + "val", value);
                Write(zip, "word/document.xml", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "text-position"));
        });
    }

    [Theory]
    [InlineData("officeDocument", "document.xml", "active-document.xml")]
    [InlineData("styles", "styles.xml", "active-styles.xml")]
    public async Task IntactCanonicalPartsCannotHideChangedLivePositionBindings(string kind, string original, string active)
    {
        using var bytes = new MemoryStream();
        bytes.Write(fixture.CopyOutput());
        bytes.Position = 0;
        if (kind == "styles")
        {
            using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            document.Descendants(W + "p").Last().Descendants(W + "r").Single(run => string.Concat(run.Descendants(W + "t").Select(t => t.Value)) == "A").Element(W + "rPr")?.Element(W + "position")?.Remove();
            Write(zip, "word/document.xml", document);
        }
        NativeDocumentMutation.Redirect(bytes, original, active, kind);
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/text-position-expectations.json");
        await TextPositionTests.Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "text-position")));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/" + active);
            var properties = kind == "officeDocument" ? xml.Descendants(W + "p").ElementAt(2).Descendants(W + "r").Single(run => string.Concat(run.Descendants(W + "t").Select(t => t.Value)) == "x").Element(W + "rPr")
                : xml.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Mixed").Element(W + "rPr");
            properties?.Element(W + "position")?.SetAttributeValue(W + "val", "11");
            Write(zip, "word/" + active, xml);
        }
        await TextPositionTests.Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, expected, "text-position")));
    }

    [Fact]
    public async Task PendingPositionWritesKeepAdmissionThroughCancellationAndReplay()
    {
        var source = await FeatureFixtureSource.CreateAsync("text-position.odt.xml");
        using var input = new MemoryStream(source.Input);
        using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/styles.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(conversion, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30));
        if (conversion.IsCompleted) { await conversion; }
        var held = budget.Current;
        Assert.True(held > 0);
        cancellation.Cancel();
        Assert.False(conversion.IsCompleted);
        Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.CopyOutput(), replay.ToArray());
        Assert.Equal(0, budget.Current);
    }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

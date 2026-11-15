using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CharacterSpacingTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("1pt", true)]
    [InlineData("1pt", false)]
    [InlineData("12pt", true)]
    [InlineData("12pt", false)]
    [InlineData("1638pt", true)]
    [InlineData("1638pt", false)]
    public async Task KerningThresholdsPreserveBothStatesAcrossTheSupportedSizeRange(string size, bool enabled)
    {
        using var input = Source("fo:font-size=\"" + size + "\" style:letter-kerning=\"" + (enabled ? "true" : "false") + "\"");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "keep", kerning = enabled } }))));
    }

    [Theory]
    [InlineData("normal", 0)]
    [InlineData("0pt", 0)]
    [InlineData("1in", 1440)]
    [InlineData("-0.5in", -720)]
    [InlineData("2.54cm", 1440)]
    [InlineData("25.4mm", 1440)]
    [InlineData("1pc", 240)]
    [InlineData("0.025pt", 1)]
    [InlineData("-0.025pt", -1)]
    [InlineData("22in", 31680)]
    [InlineData("-22in", -31680)]
    public async Task PhysicalTrackingAndNormalResetsRetainNativeUnits(string spacing, int units)
    {
        using var input = Source("fo:letter-spacing=\"" + spacing + "\"");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "keep", characterSpacing = units } }))));
    }

    [Theory]
    [InlineData("22.001in")]
    [InlineData("-22.001in")]
    [InlineData("999999999999999999999999999999999999999pt")]
    public async Task ValidLengthsOutsideTheNativeTrackingDomainAreHardFormatLimits(string value)
    { using var input = Source("fo:letter-spacing=\"" + value + "\""); await Failure(input, ConversionFailure.UnsupportedInput); }

    [Theory]
    [InlineData("fo:letter-spacing=\"\"")]
    [InlineData("fo:letter-spacing=\"Normal\"")]
    [InlineData("fo:letter-spacing=\"auto\"")]
    [InlineData("fo:letter-spacing=\"10%\"")]
    [InlineData("fo:letter-spacing=\"xxpt\"")]
    [InlineData("fo:letter-spacing=\"1e3pt\"")]
    [InlineData("fo:letter-spacing=\"1.2.3pt\"")]
    [InlineData("style:letter-kerning=\"\"")]
    [InlineData("style:letter-kerning=\"1\"")]
    [InlineData("style:letter-kerning=\"TRUE\"")]
    [InlineData("style:letter-kerning=\"yes\"")]
    public async Task MalformedKnownValuesFailUnderBothLossPolicies(string attributes)
    { using var input = Source(attributes); await Failure(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public async Task XmlWhitespaceAndNamespaceAliasesHaveIdenticalNativeBytes(string kerning)
    {
        using var plain = Source("style:letter-kerning=\"" + kerning + "\" fo:letter-spacing=\"-1pt\"");
        using var alias = Source("xmlns:p=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" p:letter-kerning=\" &#x9;" + kerning + "&#xA; \" fo:letter-spacing=\" &#x9;-1pt&#xA; \"");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(plain), await TextDocumentConversionTests.ConvertBytes(alias));
    }

    [Fact]
    public async Task UnsupportedPixelTrackingRequiresLossAndRetainsInheritedSpacing()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "",
                "<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties fo:letter-spacing=\"1pt\"/></style:default-style>"
                + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties fo:letter-spacing=\"2px\"/></style:style></office:styles>");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            else
            {
                await conversion;
                Assert.Single(sink.Diagnostics);
                await Inspect(output.ToArray(), path => Assert.Empty(RunFormattingExpectations.Check(path,
                    JsonSerializer.SerializeToElement(new[] { new { text = "keep", characterSpacing = 20 } }))));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task MissingDeclarationsDoNotInventCharacterSpacingPolicies()
    {
        using var input = Source("");
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        foreach (var part in new[] { "word/document.xml", "word/styles.xml" })
        {
            var properties = TextDocumentConversionTests.Read(zip, part).Descendants(W + "rPr");
            Assert.Empty(properties.Elements(W + "kern"));
            Assert.Empty(properties.Elements(W + "spacing"));
        }
    }

    [Fact]
    public async Task PartLocalAutomaticStylesRetainIndependentHeaderAndBodyPolicies()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"A\">body</text:p>",
            "<style:style style:name=\"A\" style:family=\"paragraph\" style:parent-style-name=\"P\"><style:text-properties style:letter-kerning=\"false\" fo:letter-spacing=\"2pt\"/></style:style>",
            "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"/></office:styles>"
            + "<office:automatic-styles><style:style style:name=\"A\" style:family=\"paragraph\"><style:text-properties style:letter-kerning=\"true\" fo:letter-spacing=\"-1pt\"/></style:style>"
            + "<style:page-layout style:name=\"Layout\"><style:page-layout-properties fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"1in\"/></style:page-layout></office:automatic-styles>"
            + "<office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"A\">header</text:p></style:header></style:master-page></office:master-styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "body", kerning = false, characterSpacing = 40 } }))));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var header = TextDocumentConversionTests.Read(zip, "word/header1.xml");
        Assert.Equal("2", (string?)header.Descendants(W + "kern").Single().Attribute(W + "val"));
        Assert.Equal("-20", (string?)header.Descendants(W + "rPr").Elements(W + "spacing").Single().Attribute(W + "val"));
    }

    [Fact]
    public async Task CellDefaultsAndParagraphOverridesInheritIndependently()
    {
        using var input = TextDocumentConversionTests.Package(
            "<table:table table:name=\"T\"><table:table-column table:style-name=\"Column\"/><table:table-row><table:table-cell table:style-name=\"Cell\"><text:p text:style-name=\"P\">cell</text:p></table:table-cell></table:table-row></table:table>", "",
            "<office:styles><style:style style:name=\"Column\" style:family=\"table-column\"><style:table-column-properties style:column-width=\"2in\"/></style:style>"
            + "<style:style style:name=\"Cell\" style:family=\"table-cell\"><style:text-properties style:letter-kerning=\"false\" fo:letter-spacing=\"2pt\"/></style:style>"
            + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties style:letter-kerning=\"true\"/></style:style></office:styles>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "cell", kerning = true, characterSpacing = 40 } }))));
    }

    [Fact]
    public async Task NumberingLabelsUseTheSharedRunWriter()
    {
        using var input = TextDocumentConversionTests.Package("<text:list text:style-name=\"L\"><text:list-item><text:p>item</text:p></text:list-item></text:list>", "",
            "<office:styles><text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"><style:text-properties style:letter-kerning=\"false\" fo:letter-spacing=\"3pt\"/></text:list-level-style-number></text:list-style></office:styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, _ => { });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var xml = TextDocumentConversionTests.Read(zip, "word/numbering.xml");
        var thresholds = xml.Descendants(W + "kern").ToArray();
        var spacing = xml.Descendants(W + "rPr").Elements(W + "spacing").ToArray();
        Assert.NotEmpty(thresholds);
        Assert.Equal(thresholds.Length, spacing.Length);
        Assert.All(thresholds, value => Assert.Equal("3277", (string?)value.Attribute(W + "val")));
        Assert.All(spacing, value => Assert.Equal("60", (string?)value.Attribute(W + "val")));
    }

    [Fact]
    public async Task AdmissionRefusalAndCancellationRefundAndPermitReplay()
    {
        var source = await FeatureFixtureSource.CreateAsync("character-spacing.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task Odf14RetainsTheSameCharacterSpacingProfile()
    {
        var source = await FeatureFixtureSource.CreateAsync("character-spacing.odt.xml");
        using var input = OdfVersionTests.Versioned(source.Input);
        Assert.Equal(source.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task PendingStyleWritesRetainOwnershipThroughCancellation()
    {
        var source = await FeatureFixtureSource.CreateAsync("character-spacing.odt.xml");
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
        Assert.Equal(source.Output, replay.ToArray());
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Source(string attributes) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "",
        "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties " + attributes + "/></style:style></office:styles>");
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

public sealed class CharacterSpacingFixture() : SemanticFeatureFixture("character-spacing.odt.xml", "features/character-spacing-expectations.json", ["character-spacing"]) { }

public sealed class CharacterSpacingIntentTests(CharacterSpacingFixture fixture) : IClassFixture<CharacterSpacingFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public async Task SourceDefaultsInheritanceNestedResetsAndScriptSizesMeetIndependentIntent()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "character-spacing"))); }

    [Theory]
    [InlineData(0, "kern", "3277")]
    [InlineData(1, "kern", "2")]
    [InlineData(1, "kern", "0")]
    [InlineData(2, "spacing", "0")]
    [InlineData(4, "spacing", "40")]
    public async Task SchemaValidEffectivePolicyChangesFailIntent(int index, string property, string value)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
                xml.Descendants(W + "p").ElementAt(index).Descendants(W + "r").First().Element(W + "rPr")?.Element(W + property)?.SetAttributeValue(W + "val", value);
                Write(zip, "word/document.xml", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "character-spacing"));
        });
    }

    [Theory]
    [InlineData("officeDocument", "document.xml", "active-document.xml")]
    [InlineData("styles", "styles.xml", "active-styles.xml")]
    public async Task LiveBindingsCannotBeHiddenByIntactCanonicalFormatting(string kind, string original, string active)
    {
        using var bytes = new MemoryStream();
        bytes.Write(fixture.CopyOutput());
        bytes.Position = 0;
        if (kind == "styles")
        {
            using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            document.Descendants(W + "p").ElementAt(2).Descendants(W + "rPr").Elements(W + "spacing").Remove();
            Write(zip, "word/document.xml", document);
        }
        NativeDocumentMutation.Redirect(bytes, original, active, kind);
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/character-spacing-expectations.json");
        await CharacterSpacingTests.Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "character-spacing")));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/" + active);
            var properties = kind == "officeDocument" ? xml.Descendants(W + "p").First().Descendants(W + "rPr").First()
                : xml.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Wide").Element(W + "rPr");
            properties?.Element(W + "spacing")?.SetAttributeValue(W + "val", "10");
            Write(zip, "word/" + active, xml);
        }
        await CharacterSpacingTests.Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, expected, "character-spacing")));
    }

    [Fact]
    public async Task EquivalentSizeThresholdsAreComparedByBehaviorRatherThanSpelling()
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
                xml.Descendants(W + "p").First().Descendants(W + "kern").Single().SetAttributeValue(W + "val", "24");
                Write(zip, "word/document.xml", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "character-spacing"));
        });
    }

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

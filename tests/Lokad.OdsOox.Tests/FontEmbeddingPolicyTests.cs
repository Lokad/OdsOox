using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class FontEmbeddingPolicyFixture : IAsyncLifetime
{
    public byte[] Input { get; private set; } = [];
    public byte[] Output { get; private set; } = [];
    public async Task InitializeAsync() => (Input, Output) = await FeatureFixtureSource.CreateAsync("font-embedding-policy.odt.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class FontEmbeddingPolicyTests(FontEmbeddingPolicyFixture fixture) : IClassFixture<FontEmbeddingPolicyFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/font-embedding-policy-expectations.json");

    [Fact]
    public Task OriginalTextAndEmbeddingPolicyHaveIndependentIntent() => Inspect(fixture.Output, path =>
    {
        Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); Assert.Empty(ContentExpectations.Check(path, Expectations, "policy"));
        using var zip = ZipFile.OpenRead(path); AssertNoFontRelationships(zip);
    });

    [Theory]
    [InlineData("embedding")]
    [InlineData("system")]
    [InlineData("glyph-subset")]
    [InlineData("live-part")]
    public async Task SchemaValidPolicyChangesCannotHideBehindUnchangedText(string mutation)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.Output);
        if (mutation == "live-part") { NativeDocumentMutation.Redirect(stream, "settings.xml", "active-settings.xml", "settings"); }
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var part = mutation == "live-part" ? "word/active-settings.xml" : "word/settings.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            if (mutation == "glyph-subset") { xml.Root?.Add(new XElement(W + "saveSubsetFonts", new XAttribute(W + "val", "1"))); }
            else { xml.Descendants(W + (mutation == "system" ? "embedSystemFonts" : "embedTrueTypeFonts")).Single().SetAttributeValue(W + "val", mutation == "system" ? "1" : "0"); }
            Write(zip, part, xml);
        }
        await Inspect(stream.ToArray(), path =>
        { Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "policy")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    [Fact]
    public async Task ContentLossFailsContentIntentAlone()
    {
        using var stream = new MemoryStream(); stream.Write(fixture.Output);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml"); xml.Descendants(W + "t").First().SetValue("changed"); Write(zip, "word/document.xml", xml);
        }
        await Inspect(stream.ToArray(), path =>
        { Assert.Empty(ContentExpectations.Check(path, Expectations, "policy")); Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    [Fact]
    public async Task EquivalentOnOffSpellingAndImplicitFalseKeepPolicyIntent()
    {
        using var stream = new MemoryStream(); stream.Write(fixture.Output);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/settings.xml");
            xml.Descendants(W + "embedTrueTypeFonts").Single().SetAttributeValue(W + "val", "on");
            xml.Descendants(W + "embedSystemFonts").Single().Remove(); Write(zip, "word/settings.xml", xml);
        }
        await Inspect(stream.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "policy")));
    }

    [Fact]
    public async Task PolicyStorageStaysAdmittedThroughPendingSettingsIoAndCanBeReused()
    {
        using var input = new MemoryStream(fixture.Input, false); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/settings.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0);
            cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current);
        }
        finally { output.Release.TrySetResult(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current);
        input.Position = 0; using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, replay.ToArray()); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothPoliciesRemainIndependentIncludingDisabledEmbedding(bool embed, bool system)
    {
        using var input = Input(Item("EmbedSystemFonts", "boolean", system ? " 1 " : "0") + Item("EmbedFonts", "boolean", embed ? "true" : "false"));
        var bytes = await Convert(input);
        using var expected = JsonDocument.Parse(JsonSerializer.Serialize(new { embedFonts = embed, embedSystemFonts = system, subsetEmbeddedFontGlyphs = false }));
        await Inspect(bytes, path => Assert.Empty(DocumentSettingExpectations.Check(path, expected.RootElement)));
    }

    [Theory]
    [InlineData("EmbedFonts")]
    [InlineData("EmbedSystemFonts")]
    public async Task AnAbsentSiblingPolicyIsNotInvented(string name)
    {
        using var input = Input(Item(name, "boolean", "false")); var bytes = await Convert(input);
        using var zip = new ZipArchive(new MemoryStream(bytes)); var xml = TextDocumentConversionTests.Read(zip, "word/settings.xml");
        Assert.Equal("0", Assert.Single(xml.Root?.Elements() ?? []).Attribute(W + "val")?.Value);
        AssertNoFontRelationships(zip); Assert.Empty(xml.Descendants(W + "saveSubsetFonts"));
    }

    [Theory]
    [InlineData("EmbedFonts", "int", "1")]
    [InlineData("EmbedSystemFonts", "string", "true")]
    [InlineData("EmbedFonts", "boolean", "yes")]
    [InlineData("EmbedSystemFonts", "boolean", "TRUE")]
    [InlineData("EmbedLatinScriptFonts", "short", "1")]
    [InlineData("EmbedComplexScriptFonts", "boolean", "yes")]
    [InlineData("EmbedOnlyUsedFonts", "short", "0")]
    [InlineData("EmbedOnlyUsedFonts", "boolean", "off")]
    public async Task MalformedFlagsFailUnderBothLossPolicies(string name, string type, string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Input(Item(name, type, value)); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("EmbedFonts")]
    [InlineData("EmbedSystemFonts")]
    [InlineData("EmbedAsianScriptFonts")]
    [InlineData("EmbedOnlyUsedFonts")]
    public async Task DuplicatesFailWithoutLastValueWins(string name)
    {
        var first = name != "EmbedOnlyUsedFonts";
        using var input = Input(Item(name, "boolean", first ? "true" : "false") + Item(name, "boolean", first ? "false" : "true"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input)); Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
    }

    [Theory]
    [InlineData("EmbedOnlyUsedFonts")]
    [InlineData("EmbedLatinScriptFonts")]
    [InlineData("EmbedAsianScriptFonts")]
    [InlineData("EmbedComplexScriptFonts")]
    public async Task FontSelectionPoliciesAreNotMisrepresentedAsGlyphSubsetting(string name)
    {
        var embedding = Item("EmbedFonts", "boolean", "false");
        using var baseline = Input(embedding);
        using var input = Input(embedding + Item(name, "boolean", name == "EmbedOnlyUsedFonts" ? "true" : "false"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("\"" + name + "\"", error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal(0, budget.Current);
        Assert.Equal(await Convert(baseline), output.ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("false")]
    [InlineData("true")]
    public async Task DefaultSelectorsPreserveTheEmbeddingPolicy(string embed)
    {
        var policy = embed.Length == 0 ? "" : Item("EmbedFonts", "boolean", embed);
        using var baseline = Input(policy);
        using var input = Input(Item("EmbedLatinScriptFonts", "boolean", "true")
            + Item("EmbedAsianScriptFonts", "boolean", " 1 ") + policy + Item("EmbedComplexScriptFonts", "boolean", "true")
            + Item("EmbedOnlyUsedFonts", "boolean", " 0 "));
        Assert.Equal(await Convert(baseline), await Convert(input));
    }

    [Fact]
    public Task EveryAdmissionAndCancellationRefundsPolicyStorage()
        => ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FontSourcesRequireExplicitLossWithoutBeingResolved(bool document, bool embedded)
    {
        using var source = new MemoryStream();
        if (document) { source.Write(fixture.Input); }
        else
        {
            using var sheet = SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Grid\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p>unchanged</text:p></table:table-cell></table:table-row></table:table>"); source.Write(sheet.ToArray());
        }
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0", link = "http://www.w3.org/1999/xlink";
            var content = TextDocumentConversionTests.Read(zip, "content.xml");
            if (!document)
            {
                XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
                content.Root?.AddFirst(new XElement(office + "font-face-decls", new XElement(style + "font-face", new XAttribute(style + "name", "Arial"), new XAttribute(svg + "font-family", "Arial"))));
            }
            content.Descendants(style + "font-face").Single().Add(new XElement(svg + "font-face-src", new XElement(svg + "font-face-uri",
                new XAttribute(link + "href", embedded ? "Fonts/source.ttf" : "https://unreachable.invalid/source.ttf")))); Write(zip, "content.xml", content);
            if (embedded)
            {
                using (var asset = zip.CreateEntry("Fonts/source.ttf").Open()) { asset.Write("opaque unsupported font payload"u8); }
                XNamespace manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0"; var xml = TextDocumentConversionTests.Read(zip, "META-INF/manifest.xml");
                xml.Root?.Add(new XElement(manifest + "file-entry", new XAttribute(manifest + "full-path", "Fonts/source.ttf"), new XAttribute(manifest + "media-type", "application/octet-stream"))); Write(zip, "META-INF/manifest.xml", xml);
            }
        }
        source.Position = 0;
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var strictOutput = new MemoryStream(); var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(strictOutput, UnsupportedContentHandling.Strict, strictSink)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        source.Position = 0; using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Run(output, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(embedded ? 2 : 1, sink.Diagnostics.Count);
        if (document && !embedded) { Assert.Contains("External font sources are not fetched", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); }
        else { Assert.Contains(sink.Diagnostics, d => d.Message.Contains("}font-face-", StringComparison.Ordinal)); }
        Assert.Equal(0, budget.Current);
        if (document)
        {
            await Inspect(output.ToArray(), path =>
            { Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); Assert.Empty(ContentExpectations.Check(path, Expectations, "policy")); });
        }
        else
        {
            await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
            { using var zip = ZipFile.OpenRead(path); Assert.Equal("unchanged", Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(SpreadsheetPrintTests.S + "is")?.Value); });
        }
        Task Run(Stream target, UnsupportedContentHandling policy, IConversionDiagnosticSink diagnostics) => document
            ? TextDocumentConverter.ConvertAsync(source, target, new(policy), budget, diagnostics, CancellationToken.None)
            : SpreadsheetConverter.ConvertAsync(source, target, new(policy), budget, diagnostics, CancellationToken.None);
    }

    private static string Item(string name, string type, string value) => "<c:config-item c:name=\"" + name + "\" c:type=\"" + type + "\">" + value + "</c:config-item>";
    private static MemoryStream Input(string properties)
    {
        var source = TextDocumentConversionTests.Package("<text:p>unchanged</text:p>", "", "");
        DocumentSettingsTests.AddSettings(source, "<c:config-item-set c:name=\"app:configuration-settings\">" + properties + "</c:config-item-set>"); return source;
    }
    private static async Task<byte[]> Convert(MemoryStream source)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try { await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); }
    }
    private static Task Inspect(byte[] bytes, Action<string> inspect) => DocumentOutputAssertions.Inspect(bytes, inspect);
    private static void AssertNoFontRelationships(ZipArchive zip)
    {
        foreach (var part in zip.Entries.Where(e => e.FullName.EndsWith(".rels", StringComparison.Ordinal)))
        {
            using var stream = part.Open(); var xml = XDocument.Load(stream);
            Assert.DoesNotContain(xml.Root?.Elements() ?? [], e => ((string?)e.Attribute("Type"))?.EndsWith("/font", StringComparison.Ordinal) == true);
        }
    }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

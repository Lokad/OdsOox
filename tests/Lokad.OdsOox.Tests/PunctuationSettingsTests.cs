using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PunctuationSettingsTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData(0, "doNotCompress")]
    [InlineData(1, "compressPunctuation")]
    [InlineData(2, "compressPunctuationAndJapaneseKana")]
    public async Task AllCompressionModesRetainTheirNativeMeaning(int source, string expected)
    {
        using var input = Source(Item("CharacterCompressionType", "short", source.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await TextDocumentHeadingTests.Inspect(output, path => Assert.Empty(DocumentSettingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new { characterCompression = expected }))));
        using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Single(TextDocumentConversionTests.Read(zip, "word/settings.xml").Root?.Elements() ?? []);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PunctuationPermissionUsesTheInverseNativeSwitch(bool enabled)
    {
        using var input = Source(Item("IsKernAsianPunctuation", "boolean", enabled ? "true" : "false"));
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await TextDocumentHeadingTests.Inspect(output, path => Assert.Empty(DocumentSettingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new { punctuationKerning = enabled }))));
        using var zip = new ZipArchive(new MemoryStream(output));
        var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
        Assert.Equal(enabled ? "0" : "1", (string?)settings.Descendants(W + "noPunctuationKerning").Single().Attribute(W + "val"));
        Assert.Null(settings.Root?.Element(W + "characterSpacingControl"));
    }

    [Theory]
    [InlineData(0, false, "doNotCompress")]
    [InlineData(0, true, "doNotCompress")]
    [InlineData(1, false, "compressPunctuation")]
    [InlineData(1, true, "compressPunctuation")]
    [InlineData(2, false, "compressPunctuationAndJapaneseKana")]
    [InlineData(2, true, "compressPunctuationAndJapaneseKana")]
    public async Task CompressionAndPunctuationPermissionRemainIndependent(int mode, bool kern, string compression)
    {
        using var input = Source(Item("CharacterCompressionType", "short", mode.ToString(System.Globalization.CultureInfo.InvariantCulture)) + Item("IsKernAsianPunctuation", "boolean", kern ? "1" : "0"));
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await TextDocumentHeadingTests.Inspect(output, path => Assert.Empty(DocumentSettingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new { characterCompression = compression, punctuationKerning = kern }))));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DocumentPermissionDoesNotEnableDisabledRunKerning(bool permission, bool runKerning)
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep 世界</text:p>", "",
            "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties style:letter-kerning=\"" + (runKerning ? "true" : "false") + "\"/></style:style></office:styles>");
        DocumentSettingsTests.AddSettings(input, Group(Item("IsKernAsianPunctuation", "boolean", permission ? "true" : "false")));
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await TextDocumentHeadingTests.Inspect(output, path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { punctuationKerning = permission })));
            Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "keep 世界", kerning = runKerning } })));
        });
    }

    [Fact]
    public async Task XmlWhitespaceAliasesOrderAndSignedIntegerSpellingsGiveIdenticalBytes()
    {
        using var plain = Source(Item("CharacterCompressionType", "short", "2") + Item("IsKernAsianPunctuation", "boolean", "true"));
        using var alias = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        DocumentSettingsTests.AddSettings(alias, "<c:config-item-set xmlns:renamed=\"http://openoffice.org/2004/office\" c:name=\" renamed:configuration-settings \">"
            + Item("IsKernAsianPunctuation", "boolean", " &#x9;1&#xA; ") + Item("CharacterCompressionType", "short", " &#x9;+0002&#xA; ") + "</c:config-item-set>");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(plain), await TextDocumentConversionTests.ConvertBytes(alias));
    }

    [Theory]
    [InlineData("short", "")]
    [InlineData("short", "3")]
    [InlineData("short", "-1")]
    [InlineData("short", "32768")]
    [InlineData("short", "1.0")]
    [InlineData("short", "1e0")]
    [InlineData("short", "x")]
    [InlineData("short", "&#xA0;1&#xA0;")]
    [InlineData("int", "1")]
    [InlineData("boolean", "true")]
    public async Task InvalidCompressionDomainsFailUnderBothLossPolicies(string type, string value)
    { using var input = Source(Item("CharacterCompressionType", type, value)); await Invalid(input); }

    [Theory]
    [InlineData("boolean", "yes")]
    [InlineData("boolean", "TRUE")]
    [InlineData("boolean", "&#xA0;true&#xA0;")]
    [InlineData("short", "1")]
    public async Task MalformedPunctuationFlagsFailUnderBothLossPolicies(string type, string value)
    { using var input = Source(Item("IsKernAsianPunctuation", type, value)); await Invalid(input); }

    [Theory]
    [InlineData("AddExternalLeading", "boolean", "&#xA0;false&#xA0;")]
    [InlineData("PrinterIndependentLayout", "string", "&#xA0;high-resolution&#xA0;")]
    public async Task SharedExistingSettingsScalarsAlsoRequireXmlWhitespace(string name, string type, string value)
    { using var input = Source(Item(name, type, value)); await Invalid(input); }

    [Theory]
    [InlineData("CharacterCompressionType", "short", "1")]
    [InlineData("IsKernAsianPunctuation", "boolean", "false")]
    public async Task DuplicateMappedSettingsAreInvalid(string name, string type, string value)
    { using var input = Source(Item(name, type, value) + Item(name, type, value)); await Invalid(input); }

    [Theory]
    [InlineData("CharacterCompressionType", "short", "1")]
    [InlineData("IsKernAsianPunctuation", "boolean", "false")]
    public async Task PropertiesInTheWrongSetNeedLossPermissionAndDoNotInventPolicies(string name, string type, string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
            DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:view-settings\">" + Item(name, type, value) + "</c:config-item-set>" + Group(Item("LoadReadonly", "boolean", "true")));
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var task = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict) { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => task)).Failure); }
            else
            {
                await task;
                using var zip = new ZipArchive(new MemoryStream(output.ToArray()));
                var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
                Assert.Empty(settings.Descendants(W + "characterSpacingControl")); Assert.Empty(settings.Descendants(W + "noPunctuationKerning"));
                Assert.Equal("1", (string?)settings.Descendants(W + "writeProtection").Single().Attribute(W + "recommended"));
            }
            Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task MissingPoliciesDoNotCreateNativeSettings()
    {
        using var input = Source("");
        using var absent = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(absent), await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task ScalarNestingIsInvalidAndUnknownNeighborsKeepTheirDiagnostic()
    {
        using var nested = Source(Item("CharacterCompressionType", "short", "<c:config-item c:name=\"inner\" c:type=\"short\">1</c:config-item>"));
        await Invalid(nested);
        using var input = Source(Item("Unknown", "string", "x") + Item("CharacterCompressionType", "short", "2") + Item("IsKernAsianPunctuation", "boolean", "false"));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await TextDocumentHeadingTests.Inspect(output.ToArray(), path => Assert.Empty(DocumentSettingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new { characterCompression = "compressPunctuationAndJapaneseKana", punctuationKerning = false }))));
    }

    [Fact]
    public async Task AdmissionCancellationAndOdf14ReplayUseTheSameSource()
    {
        var source = await FeatureFixtureSource.CreateAsync("punctuation-settings.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
        using var input = OdfVersionTests.Versioned(source.Input);
        Assert.Equal(source.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Theory]
    [InlineData("noPunctuationKerning")]
    [InlineData("characterSpacingControl")]
    public async Task EquivalentNativeDefaultsKeepTheSameDeclaredPolicy(string element)
    {
        using var input = Source(Item("CharacterCompressionType", "short", "0") + Item("IsKernAsianPunctuation", "boolean", "true"));
        using var bytes = new MemoryStream(); bytes.Write(await TextDocumentConversionTests.ConvertBytes(input)); bytes.Position = 0;
        var intent = JsonSerializer.SerializeToElement(new { characterCompression = "doNotCompress", punctuationKerning = true });
        await TextDocumentHeadingTests.Inspect(bytes.ToArray(), path => Assert.Empty(DocumentSettingExpectations.Check(path, intent)));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
            Assert.Single(settings.Descendants(W + element)).Remove();
            zip.GetEntry("word/settings.xml")?.Delete(); using var stream = zip.CreateEntry("word/settings.xml").Open(); settings.Save(stream);
        }
        await TextDocumentHeadingTests.Inspect(bytes.ToArray(), path => Assert.Empty(DocumentSettingExpectations.Check(path, intent)));
    }

    [Theory]
    [InlineData("notes.odt.xml")]
    [InlineData("headers.odt.xml")]
    [InlineData("variables.odt.xml")]
    public async Task TypographyComposesWithDefaultTabsHeadersNotesAndVariablesInSchemaOrder(string fixtureName)
    {
        var source = await FeatureFixtureSource.CreateAsync(fixtureName);
        using var input = new MemoryStream(); input.Write(source.Input); input.Position = 0;
        DocumentSettingsTests.AddSettings(input, Group(Item("CharacterCompressionType", "short", "1") + Item("IsKernAsianPunctuation", "boolean", "false")));
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            var xml = TextDocumentConversionTests.Read(zip, "styles.xml");
            var defaults = xml.Descendants(style + "default-style").Single(node => (string?)node.Attribute(style + "family") == "paragraph");
            var properties = defaults.Element(style + "paragraph-properties");
            if (properties is null) { properties = new XElement(style + "paragraph-properties"); defaults.AddFirst(properties); }
            properties.SetAttributeValue(style + "tab-stop-distance", "0.5in");
            zip.GetEntry("styles.xml")?.Delete(); using var stream = zip.CreateEntry("styles.xml").Open(); xml.Save(stream);
        }
        input.Position = 0;
        await TextDocumentHeadingTests.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { defaultTabStop = 720, characterCompression = "compressPunctuation", punctuationKerning = false })));
            Assert.Empty(ContentExpectations.CheckNative(path, Path.Combine(AppContext.BaseDirectory, "fixtures/expectations.json"), fixtureName.Split('.')[0]));
        });
    }

    private static MemoryStream Source(string properties)
    {
        var input = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        DocumentSettingsTests.AddSettings(input, Group(properties)); return input;
    }
    private static string Group(string properties) => "<c:config-item-set c:name=\"app:configuration-settings\">" + properties + "</c:config-item-set>";
    private static string Item(string name, string type, string value) => "<c:config-item c:name=\"" + name + "\" c:type=\"" + type + "\">" + value + "</c:config-item>";
    private static async Task Invalid(MemoryStream input)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.InvalidContent, error.Diagnostic.Code);
            Assert.Equal(0, budget.Current);
        }
    }
}

public sealed class PunctuationSettingsFixture() : SemanticFeatureFixture("punctuation-settings.odt.xml", "features/punctuation-settings-expectations.json", ["punctuation-settings"]) { }

public sealed class PunctuationSettingsIntentTests(PunctuationSettingsFixture fixture) : IClassFixture<PunctuationSettingsFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public async Task NativeGlobalPoliciesAndEnabledDisabledRunsMeetIndependentIntent()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "punctuation-settings"))); }

    [Theory]
    [InlineData("compression")]
    [InlineData("permission")]
    [InlineData("missing")]
    [InlineData("run")]
    public async Task SchemaValidGlobalAndRunChangesFailIntent(string mutation)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = mutation == "run" ? "word/document.xml" : "word/settings.xml";
                var xml = Read(zip, part);
                if (mutation == "compression") { xml.Descendants(W + "characterSpacingControl").Single().SetAttributeValue(W + "val", "doNotCompress"); }
                else if (mutation == "permission") { xml.Descendants(W + "noPunctuationKerning").Single().SetAttributeValue(W + "val", "0"); }
                else if (mutation == "missing") { xml.Root?.RemoveNodes(); }
                else { xml.Descendants(W + "kern").Single(kern => (string?)kern.Attribute(W + "val") == "3277").SetAttributeValue(W + "val", "2"); }
                Write(zip, part, xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "punctuation-settings"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LiveSettingsFollowBothMainAndSettingsRelationships(bool relocateMain)
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput()); bytes.Position = 0;
        NativeDocumentMutation.Redirect(bytes, "settings.xml", "punctuation-live-settings.xml", "settings");
        if (relocateMain)
        {
            NativeDocumentMutation.Redirect(bytes, "document.xml", "punctuation-live-document.xml", "officeDocument");
            using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true);
            var originalLinks = Read(zip, "word/_rels/document.xml.rels");
            originalLinks.Descendants().Single(link => ((string?)link.Attribute("Type"))?.EndsWith("/settings", StringComparison.Ordinal) == true).SetAttributeValue("Target", "settings.xml");
            Write(zip, "word/_rels/document.xml.rels", originalLinks);
        }
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/punctuation-settings-expectations.json");
        await TextDocumentHeadingTests.Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "punctuation-settings")));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = Read(zip, "word/punctuation-live-settings.xml");
            xml.Descendants(W + "characterSpacingControl").Single().SetAttributeValue(W + "val", "compressPunctuation");
            Write(zip, "word/punctuation-live-settings.xml", xml);
        }
        await TextDocumentHeadingTests.Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, expected, "punctuation-settings")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("true")]
    [InlineData("on")]
    public async Task EquivalentOnOffFormsDoNotReversePunctuationPermission(string? value)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = Read(zip, "word/settings.xml");
                xml.Descendants(W + "noPunctuationKerning").Single().SetAttributeValue(W + "val", value);
                Write(zip, "word/settings.xml", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "punctuation-settings"));
        });
    }

    [Fact]
    public async Task PendingSettingsWritesKeepAdmissionUntilCancellationAndReplayFinish()
    {
        var source = await FeatureFixtureSource.CreateAsync("punctuation-settings.odt.xml");
        using var input = new MemoryStream(source.Input); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/settings.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(conversion, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30));
        if (conversion.IsCompleted) { await conversion; }
        var held = budget.Current; Assert.True(held > 0);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current);
        input.Position = 0; using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.CopyOutput(), replay.ToArray()); Assert.Equal(0, budget.Current);
    }
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class HyphenationBoundaryFixture : IAsyncLifetime
{
    public byte[] Input { get; private set; } = [];
    public byte[] Output { get; private set; } = [];
    public async Task InitializeAsync() => (Input, Output) = await FeatureFixtureSource.CreateAsync("hyphenation-boundaries.odt.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class HyphenationBoundaryTests(HyphenationBoundaryFixture fixture) : IClassFixture<HyphenationBoundaryFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace S = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", T = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0", L = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/hyphenation-boundaries-expectations.json");

    [Fact]
    public Task PageBoundaryPolicyRetainsIndependentStoredTextAndHyphenationMasks() => Inspect(fixture.Output, path =>
    {
        foreach (var intent in new[] { "content", "hyphenation", "documentSettings" }) { Assert.Empty(ContentExpectations.Check(path, Expectations, intent)); }
    });

    [Theory]
    [InlineData("allow")] [InlineData("line")] [InlineData("mode")]
    [InlineData("duplicate")] [InlineData("missing-value")] [InlineData("invalid-value")]
    public async Task BoundaryPolicyMutationsCannotHideBehindIntactTextOrMasks(string mutation)
    {
        using var output = Copy(fixture.Output);
        Change(output, "word/settings.xml", xml =>
        {
            var key = mutation == "allow" ? "allowHyphenationAtTrackBottom" : mutation == "mode" ? "compatibilityMode" : "useWord2013TrackBottomHyphenation";
            var node = xml.Descendants(W + "compatSetting").Single(n => (string?)n.Attribute(W + "name") == key);
            if (mutation == "duplicate") { node.AddAfterSelf(new XElement(node)); }
            else if (mutation == "missing-value") { node.Attribute(W + "val")?.Remove(); }
            else { node.SetAttributeValue(W + "val", mutation == "mode" ? "14" : mutation == "invalid-value" ? "invalid" : "1"); }
        });
        await Inspect(output.ToArray(), path =>
        {
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "documentSettings"));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); Assert.Empty(ContentExpectations.Check(path, Expectations, "hyphenation"));
        }, mutation != "missing-value");
    }

    [Fact]
    public async Task AStoredTextMutationDoesNotChangeTheIndependentBoundaryPolicy()
    {
        using var output = Copy(fixture.Output); Change(output, "word/document.xml", xml => xml.Descendants(W + "t").First().Value = "Changed.");
        await Inspect(output.ToArray(), path =>
        {
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "content")); Assert.Empty(ContentExpectations.Check(path, Expectations, "documentSettings"));
        });
    }

    [Theory]
    [InlineData("document", "officeDocument")] [InlineData("settings", "settings")]
    public async Task LivePartsRemainAuthoritativeWithCanonicalCopiesIntact(string part, string kind)
    {
        using var output = Copy(fixture.Output); NativeDocumentMutation.Redirect(output, part + ".xml", "live-" + part + ".xml", kind);
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "documentSettings")));
        var settings = part == "settings" ? "word/live-settings.xml" : "word/settings.xml";
        Change(output, settings, xml => xml.Descendants(W + "compatSetting").Single(n => (string?)n.Attribute(W + "name") == "allowHyphenationAtTrackBottom").SetAttributeValue(W + "val", "1"));
        await Inspect(output.ToArray(), path =>
        {
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "documentSettings")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task EquivalentNativeDefaultsAndBooleanSpellingsRetainThePolicy()
    {
        using var output = Copy(fixture.Output);
        Change(output, "word/settings.xml", xml =>
        {
            xml.Descendants(W + "compatSetting").Single(n => (string?)n.Attribute(W + "name") == "allowHyphenationAtTrackBottom").Remove();
            xml.Descendants(W + "compatSetting").Single(n => (string?)n.Attribute(W + "name") == "useWord2013TrackBottomHyphenation").SetAttributeValue(W + "val", "false");
        });
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "documentSettings")));
        using var words = Copy(await ConvertSource("page", "column", "true", false));
        Change(words, "word/settings.xml", xml =>
        {
            foreach (var node in xml.Descendants(W + "compatSetting").Where(n => (string?)n.Attribute(W + "name") != "compatibilityMode")) { node.SetAttributeValue(W + "val", "off"); }
        });
        await Inspect(words.ToArray(), path => Check(path, false, false, 15));
        using var lines = Copy(await ConvertSource("page", "column", "false", false));
        Change(lines, "word/settings.xml", xml => xml.Descendants(W + "compatSetting").Single(n => (string?)n.Attribute(W + "name") == "useWord2013TrackBottomHyphenation").Remove());
        await Inspect(lines.ToArray(), path => Check(path, false, true, 15));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MovingOnlyTheWordUsesTheMatchingUriAndItsFalseDefaultIsNotInvented(bool wrongUri)
    {
        using var output = Copy(await ConvertSource("page", "column", "true", true));
        Change(output, "word/settings.xml", xml =>
        {
            var node = xml.Descendants(W + "compatSetting").Single(n => (string?)n.Attribute(W + "name") == "useWord2013TrackBottomHyphenation");
            if (wrongUri) { node.SetAttributeValue(W + "uri", "urn:other"); } else { node.Remove(); }
        });
        await Inspect(output.ToArray(), path => Assert.NotEmpty(DocumentSettingExpectations.Check(path, Intent(false, false, 15))));
    }

    [Theory]
    [InlineData("auto", null, null, false, true, false, 12)]
    [InlineData("auto", "column", "true", true, true, false, 12)]
    [InlineData("page", "column", "true", true, false, false, 15)]
    [InlineData("page", "column", "false", true, false, true, 15)]
    [InlineData(" \tpage\r\n", " column ", " false ", false, false, true, 15)]
    [InlineData("page", "page", "true", false, false, false, 15)]
    public async Task StandardAndExtensionPoliciesRetainTheirDistinctMeaning(string keep, string? scope, string? line, bool columns, bool allow, bool moveLine, int mode)
        => await Inspect(await ConvertSource(keep, scope, line, columns), path =>
        {
            Check(path, allow, moveLine, mode); Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
            Assert.True(Assert.Single(DocumentHyphenation.Read(path).Paragraphs));
        });

    [Fact]
    public async Task DefaultAndAutomaticStyleDeclarationsComposeToTheSameNativePolicy()
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml => Properties(xml).Attribute(Fo + "hyphenation-keep")?.Remove());
        Change(input, "content.xml", xml => xml.Descendants(S + "style").Single().Add(new XElement(S + "paragraph-properties", new XAttribute(Fo + "hyphenation-keep", "page"))));
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task UnusedPoliciesAndUnusedColumnLayoutsCannotSelectGlobalKeeping()
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml =>
        {
            Properties(xml).Attribute(Fo + "hyphenation-keep")?.Remove();
            var layout = xml.Descendants(S + "page-layout").Single(); var unused = new XElement(layout); unused.SetAttributeValue(S + "name", "Unused");
            unused.Element(S + "page-layout-properties")?.Add(new XElement(S + "columns", new XAttribute(Fo + "column-count", "2"))); layout.AddAfterSelf(unused);
        });
        Change(input, "content.xml", xml =>
        {
            var style = new XElement(xml.Descendants(S + "style").Single()); style.SetAttributeValue(S + "name", "Unused");
            style.Add(new XElement(S + "paragraph-properties", new XAttribute(Fo + "hyphenation-keep", "page"))); xml.Descendants(S + "style").Single().AddAfterSelf(style);
        });
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Check(path, true, false, 12));
    }

    [Theory]
    [InlineData("hyphenation-keep", "column")]
    [InlineData("hyphenation-keep", "PAGE")]
    [InlineData("hyphenation-keep-type", "side")]
    [InlineData("hyphenation-keep-line", "1")]
    [InlineData("hyphenation-keep-line", "yes")]
    public async Task MalformedKnownValuesFailBothPoliciesIncludingInUnusedDefinitions(string name, string value)
    {
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            var style = new XElement(xml.Descendants(S + "style").Single()); style.SetAttributeValue(S + "name", "Unused");
            style.Add(new XElement(S + "paragraph-properties", new XAttribute((name == "hyphenation-keep" ? Fo : L) + name, value))); xml.Descendants(S + "style").Single().AddAfterSelf(style);
        });
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new()))).Failure);
        }
    }

    [Theory]
    [InlineData("spread")] [InlineData("always")] [InlineData("auto")]
    public async Task OtherRegionsKeepTheirExplicitLossBoundary(string scope)
    {
        using var input = Source("page", scope, "false", false);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); await Inspect(await Convert(input, UnsupportedContentHandling.AllowLossy, sink), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "content"))); Assert.Single(sink.Diagnostics);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task PageOnlyKeepingCannotSilentlyBecomeColumnKeeping(bool section)
    {
        using var input = Source("page", null, null, !section);
        if (section)
        {
            Change(input, "styles.xml", xml => xml.Descendants(XName.Get("styles", "urn:oasis:names:tc:opendocument:xmlns:office:1.0")).Single().Add(
                new XElement(S + "style", new XAttribute(S + "name", "Columns"), new XAttribute(S + "family", "section"), new XElement(S + "section-properties", new XElement(S + "columns", new XAttribute(Fo + "column-count", "2"))))));
            Change(input, "content.xml", xml => { var p = xml.Descendants(T + "p").Single(); p.ReplaceWith(new XElement(T + "section", new XAttribute(T + "name", "C"), new XAttribute(T + "style-name", "Columns"), new XElement(p))); });
        }
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); await Inspect(await Convert(input, UnsupportedContentHandling.AllowLossy, sink), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "content"))); Assert.Single(sink.Diagnostics);
    }

    [Theory]
    [InlineData("zone")] [InlineData("leading")] [InlineData("page-start")]
    public async Task Mode15ConflictsRetainExistingPoliciesWithExplicitLossPermission(string conflict)
    {
        using var input = Copy(fixture.Input);
        if (conflict == "zone") { Change(input, "styles.xml", xml => xml.Descendants(S + "default-style").Single().Element(S + "text-properties")?.SetAttributeValue(L + "hyphenation-zone", "720")); }
        else
        {
            var (name, value) = conflict == "leading" ? ("AddExternalLeading", "false") : ("AddParaTableSpacingAtStart", "true");
            DocumentSettingsTests.AddSettings(input,
                $"<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"{name}\" c:type=\"boolean\">{value}</c:config-item></c:config-item-set>");
        }
        input.Position = 0;
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        if (conflict == "page-start") { Assert.Contains("AddParaTableSpacingAtStart=true", error.Diagnostic.Message); }
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); await Inspect(await Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
            var intent = conflict switch
            {
                "zone" => JsonSerializer.SerializeToElement(new { hyphenationZone = 720, compatibilityMode = 12 }),
                "leading" => JsonSerializer.SerializeToElement(new { externalLeading = false, compatibilityMode = 12 }),
                _ => JsonSerializer.SerializeToElement(new { compatibilityMode = 12 })
            };
            Assert.Empty(DocumentSettingExpectations.Check(path, intent));
            if (conflict == "page-start")
            {
                using var zip = ZipFile.OpenRead(path);
                var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
                Assert.DoesNotContain(settings.Descendants(W + "compatSetting"),
                    element => (string?)element.Attribute(W + "name") == "allowHyphenationAtTrackBottom");
            }
        }); Assert.Single(sink.Diagnostics);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DifferingUsedPoliciesOmitOnlyBoundaryKeepingInEitherOrder(bool reverse)
    {
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            var style = new XElement(xml.Descendants(S + "style").Single()); style.SetAttributeValue(S + "name", "Other"); style.Add(new XElement(S + "paragraph-properties", new XAttribute(Fo + "hyphenation-keep", "auto"))); xml.Descendants(S + "style").Single().AddAfterSelf(style);
            var p = xml.Descendants(T + "p").Single(); var other = new XElement(p); other.SetAttributeValue(T + "style-name", "Other"); if (reverse) { p.AddBeforeSelf(other); } else { p.AddAfterSelf(other); }
        });
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); await Inspect(await Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        {
            using var zip = ZipFile.OpenRead(path); Assert.Empty(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "compatSetting")); Assert.Equal(new[] { true, true }, DocumentHyphenation.Read(path).Paragraphs);
        }); Assert.Single(sink.Diagnostics);
    }

    [Fact]
    public async Task AMode15PolicyComposesWithTextFillsWithoutASecondCompatibilityContainer()
    {
        using var input = Copy(fixture.Input); Change(input, "styles.xml", xml => xml.Descendants(S + "default-style").Single().Element(S + "text-properties")?.SetAttributeValue(L + "opacity", "50%"));
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Check(path, false, false, 15); using var zip = ZipFile.OpenRead(path); Assert.Single(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "compat"));
            Assert.NotEmpty(TextDocumentConversionTests.Read(zip, "word/styles.xml").Descendants(XName.Get("textFill", "http://schemas.microsoft.com/office/word/2010/wordml")));
        });
    }

    [Fact]
    public async Task AnEnabledNeighborWithoutADeclarationRetainsTheStandardAutoDefault()
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml => Properties(xml).Attribute(Fo + "hyphenation-keep")?.Remove());
        Change(input, "content.xml", xml =>
        {
            xml.Descendants(S + "style").Single().Add(new XElement(S + "paragraph-properties", new XAttribute(Fo + "hyphenation-keep", "page")));
            xml.Descendants(T + "p").Single().AddAfterSelf(new XElement(T + "p", "Other."));
        });
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
    }

    [Theory]
    [InlineData("header")] [InlineData("note")] [InlineData("comment")]
    public async Task SecondaryStoriesParticipateBeforeTheGlobalPolicyIsFinalized(string story)
    {
        using var input = Copy(fixture.Input); XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        Change(input, "styles.xml", xml =>
        {
            xml.Descendants(office + "styles").Single().Add(new XElement(S + "style", new XAttribute(S + "name", "Other"), new XAttribute(S + "family", "paragraph"),
                new XElement(S + "paragraph-properties", new XAttribute(L + "hyphenation-keep-line", "false"))));
            if (story == "header") { xml.Descendants(S + "master-page").Single().Add(new XElement(S + "header", new XElement(T + "p", new XAttribute(T + "style-name", "Other"), "Other."))); }
        });
        if (story != "header")
        {
            Change(input, "content.xml", xml =>
            {
                var inner = new XElement(T + "p", new XAttribute(T + "style-name", "Other"), "Other.");
                var element = story == "comment" ? new XElement(office + "annotation", inner)
                    : new XElement(T + "note", new XAttribute(T + "note-class", "footnote"), new XElement(T + "note-citation", "1"), new XElement(T + "note-body", inner));
                xml.Descendants(T + "p").Single().Add(element);
            });
        }
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); await Inspect(await Convert(input, UnsupportedContentHandling.AllowLossy, sink), path =>
        { using var zip = ZipFile.OpenRead(path); Assert.Empty(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "compatSetting")); }); Assert.Single(sink.Diagnostics);
    }

    [Fact]
    public async Task TextAndParagraphGroupsComposeIndependentlyOfSourceOrder()
    {
        using var input = Copy(fixture.Input); Change(input, "styles.xml", xml =>
        {
            var style = xml.Descendants(S + "default-style").Single(); var children = style.Elements().Select(n => new XElement(n)).ToArray();
            style.RemoveNodes(); style.Add(children.Reverse());
        }); Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RepeatedCellsReuseTheBoundaryPolicyAndOrdinaryContentPath(bool wordOnly)
    {
        using var input = Source("page", "column", wordOnly ? "true" : "false", false);
        Change(input, "content.xml", xml =>
        {
            XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var p = xml.Descendants(T + "p").Single(); p.ReplaceWith(new XElement(table + "table", new XElement(table + "table-column"),
                new XElement(table + "table-row", new XAttribute(table + "number-rows-repeated", "2"), new XElement(table + "table-cell", new XElement(p)))));
        });
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => { Check(path, false, !wordOnly, 15); Assert.Equal(new[] { true, true }, DocumentHyphenation.Read(path).Paragraphs); });
    }

    [Fact]
    public async Task TheExistingLayoutPassIsReusedWithoutAdditionalContentReads()
    {
        using var source = Source("page", "column", "true", false); using var input = new ZipPartReadStream(source.ToArray(), "content.xml"); using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024); await TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(3, input.PartReads); await Inspect(output.ToArray(), path => Check(path, false, false, 15));
    }

    [Fact]
    public async Task AwaitedSettingsWritesKeepTheirOwnersUntilCancelledIoCompletes()
    {
        using var input = Copy(fixture.Input); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/settings.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var retained = budget.Current; Assert.True(retained > 0);
            cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(retained, budget.Current);
        }
        finally { output.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { } }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
        input.Position = 0; using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public Task AdmissionCancellationAndReplayCoverRetainedBoundaryPolicies()
        => ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);

    private MemoryStream Source(string keep, string? scope, string? line, bool columns)
    {
        var input = Copy(fixture.Input); Change(input, "styles.xml", xml =>
        {
            var props = Properties(xml); props.SetAttributeValue(Fo + "hyphenation-keep", keep); props.SetAttributeValue(L + "hyphenation-keep-type", scope); props.SetAttributeValue(L + "hyphenation-keep-line", line);
            if (columns) { xml.Descendants(S + "page-layout-properties").Single().Add(new XElement(S + "columns", new XAttribute(Fo + "column-count", "2"), new XAttribute(Fo + "column-gap", "12pt"))); }
        }); return input;
    }
    private async Task<byte[]> ConvertSource(string keep, string? scope, string? line, bool columns)
    { using var input = Source(keep, scope, line, columns); return await TextDocumentConversionTests.ConvertBytes(input); }
    private static XElement Properties(XDocument xml) => xml.Descendants(S + "default-style").Single().Element(S + "paragraph-properties") ?? throw new InvalidDataException();
    private static JsonElement Intent(bool allow, bool moveLine, int mode) => JsonSerializer.SerializeToElement(new { allowBoundaryHyphenation = allow, moveBoundaryHyphenationLine = moveLine, compatibilityMode = mode });
    private static void Check(string path, bool allow, bool moveLine, int mode) => Assert.Empty(DocumentSettingExpectations.Check(path, Intent(allow, moveLine, mode)));
    private static async Task Inspect(byte[] output, Action<string> inspect, bool schema)
    {
        if (schema) { await DocumentOutputAssertions.Inspect(output, inspect); return; }
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx"); try { await File.WriteAllBytesAsync(path, output); inspect(path); } finally { File.Delete(path); }
    }
    private static Task Inspect(byte[] output, Action<string> inspect) => DocumentOutputAssertions.Inspect(output, inspect);
    private static Task<byte[]> Convert(MemoryStream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink) => DocumentInsertionBoundaryTests.Convert(input, policy, sink);
    private static MemoryStream Copy(byte[] bytes) { var stream = new MemoryStream(); stream.Write(bytes); stream.Position = 0; return stream; }
    private static void Change(MemoryStream stream, string part, Action<XDocument> change)
    {
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        { var xml = TextDocumentConversionTests.Read(zip, part); change(xml); zip.GetEntry(part)?.Delete(); using var target = zip.CreateEntry(part).Open(); xml.Save(target); }
        stream.Position = 0;
    }
}

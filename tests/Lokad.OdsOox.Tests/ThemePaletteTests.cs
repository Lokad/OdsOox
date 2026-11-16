using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ThemePaletteFixture : IAsyncLifetime
{
    private readonly Dictionary<bool, (byte[] Input, byte[] Output)> documents = [];
    public byte[] Input(bool document) => documents[document].Input.ToArray();
    public byte[] Output(bool document) => documents[document].Output.ToArray();
    public static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/theme-palettes-expectations.json");
    public async Task InitializeAsync()
    {
        foreach (var document in new[] { false, true })
        {
            var prepared = await FeatureFixtureSource.CreateAsync("theme-palettes." + (document ? "odt" : "ods") + ".xml");
            await SvgImageTests.WithFile(document, prepared.Output, path =>
            {
                Assert.Empty(TargetValidation.Validate(path));
                foreach (var intent in new[] { "content", "formatting", "palette" }) { Assert.Empty(ContentExpectations.Check(path, Expectations, intent)); }
            });
            documents.Add(document, prepared);
        }
    }
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class ThemePaletteTests(ThemePaletteFixture fixture) : IClassFixture<ThemePaletteFixture>
{
    private static readonly XNamespace L = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AuthoredPaletteAndExplicitColorFormattingHaveIndependentNativeBindings(bool document)
    {
        await Inspect(document, fixture.Output(document), path =>
        {
            using var zip = ZipFile.OpenRead(path); var folder = document ? "word" : "xl";
            var theme = SpreadsheetConversionTests.ReadXml(zip, folder + "/theme/theme1.xml");
            Assert.All(theme.Descendants(A + "fontScheme").Descendants().Attributes("typeface"), a => Assert.Equal("", a.Value));
            var styles = SpreadsheetConversionTests.ReadXml(zip, folder + "/styles.xml");
            Assert.DoesNotContain(styles.Descendants().Attributes(), a => a.Name.LocalName.EndsWith("Theme", StringComparison.Ordinal) || a.Name.LocalName == "theme");
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task SlotOrderPrefixAndHexCaseAreEquivalentWithoutChangingAuthoredNames(bool document)
    {
        using var input = Source(document, xml =>
        {
            var palette = xml.Descendants(L + "theme-colors").Single(); var colors = palette.Elements().Reverse().ToArray();
            palette.RemoveNodes(); palette.Add(colors);
            xml.Root?.Attributes().Where(a => a.IsNamespaceDeclaration && a.Value == L.NamespaceName).Remove();
            xml.Root?.SetAttributeValue(XNamespace.Xmlns + "palette", L.NamespaceName);
            foreach (var color in colors) { color.SetAttributeValue(L + "color", ((string?)color.Attribute(L + "color"))?.ToUpperInvariant()); }
        });
        Assert.Equal(fixture.Output(document), await SvgImageTests.Convert(document, input));
    }

    [Theory]
    [InlineData("")] [InlineData("#123")] [InlineData("#12345G")] [InlineData("#FF123456")]
    [InlineData(" #123456")] [InlineData("#123456 ")] [InlineData("transparent")]
    public async Task MalformedRgbFailsForBothFamiliesAndEitherPolicy(string value)
    {
        foreach (var document in new[] { false, true })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(document, xml => xml.Descendants(L + "color").First().SetAttributeValue(L + "color", value));
                using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
                var error = await Assert.ThrowsAsync<ConversionException>(() => Run(document, input, output, policy, budget, CancellationToken.None));
                Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("styles.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData("theme")] [InlineData("palette")] [InlineData("slot")]
    public async Task DuplicateIdentitiesFailWithoutSelectingAnArbitraryDefinition(string kind)
    {
        foreach (var document in new[] { false, true })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(document, xml =>
                { var node = xml.Descendants(L + (kind == "theme" ? "theme" : kind == "palette" ? "theme-colors" : "color")).First(); node.AddAfterSelf(new XElement(node)); });
                using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
                var error = await Assert.ThrowsAsync<ConversionException>(() => Run(document, input, output, policy, budget, CancellationToken.None));
                Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task OmittedOptionalColorEqualsTheProducerBlackDefault(bool document)
    {
        using var implicitBlack = Source(document, xml => xml.Descendants(L + "color").First().Attribute(L + "color")?.Remove());
        using var explicitBlack = Source(document, xml => xml.Descendants(L + "color").First().SetAttributeValue(L + "color", "#000000"));
        var bytes = await SvgImageTests.Convert(document, implicitBlack); Assert.Equal(await SvgImageTests.Convert(document, explicitBlack), bytes);
        await SvgImageTests.WithFile(document, bytes, path =>
        {
            Assert.Empty(TargetValidation.Validate(path)); using var zip = ZipFile.OpenRead(path);
            var theme = SpreadsheetConversionTests.ReadXml(zip, (document ? "word" : "xl") + "/theme/theme1.xml");
            Assert.Equal("000000", (string?)theme.Descendants(A + "dk1").Single().Element(A + "srgbClr")?.Attribute("val"));
            foreach (var intent in new[] { "content", "formatting" }) { Assert.Empty(ContentExpectations.Check(path, ThemePaletteFixture.Expectations, intent)); }
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task IncompletePaletteNeedsLossPermissionAndCannotInventMissingColors(bool document)
    {
        using var input = Source(document, xml => xml.Descendants(L + "color").Last().Remove()); using var rejected = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(document, input, rejected, UnsupportedContentHandling.Strict, budget, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); input.Position = 0; using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await ConvertWithSink(document, input, output, UnsupportedContentHandling.AllowLossy, budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current); Assert.Contains("incomplete theme", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await SvgImageTests.WithFile(document, output.ToArray(), path =>
        {
            Assert.Empty(TargetValidation.Validate(path)); using var zip = ZipFile.OpenRead(path);
            Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("/theme/", StringComparison.Ordinal));
            foreach (var intent in new[] { "content", "formatting" }) { Assert.Empty(ContentExpectations.Check(path, ThemePaletteFixture.Expectations, intent)); }
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RicherThemeComponentsRemainDiagnosedWhileKnownPaletteSurvivesInLossyMode(bool document)
    {
        using var input = Source(document, xml => xml.Descendants(L + "theme").Single().Add(new XElement(L + "theme-fonts", "unmapped")));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await ConvertWithSink(document, input, output, UnsupportedContentHandling.AllowLossy, budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current); Assert.Contains("theme component", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await Inspect(document, output.ToArray(), _ => { }); input.Position = 0; using var rejected = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(document, input, rejected, UnsupportedContentHandling.Strict, budget, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
    }

    public static TheoryData<bool, string> Mutations
    {
        get
        {
            var cases = new TheoryData<bool, string>();
            foreach (var document in new[] { false, true })
            {
                foreach (var mutation in new[] { "color", "name", "palette-name", "role", "live-part", "relationship-type", "content-type" }) { cases.Add(document, mutation); }
            }
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Mutations))]
    public async Task PaletteBindingMutationsFailIndependentlyOfStoredTextAndExplicitColors(bool document, string mutation)
    {
        await SvgImageTests.WithFile(document, fixture.Output(document), path =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var folder = document ? "word" : "xl"; var part = folder + "/theme/theme1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
                var palette = xml.Descendants(A + "clrScheme").Single();
                XDocument? links = null;
                switch (mutation)
                {
                    case "color": palette.Descendants(A + "srgbClr").First().SetAttributeValue("val", "EE00AA"); break;
                    case "name": xml.Root?.SetAttributeValue("name", "Different"); break;
                    case "palette-name": palette.SetAttributeValue("name", "Different"); break;
                    case "role":
                        var first = palette.Descendants(A + "srgbClr").First(); var second = palette.Descendants(A + "srgbClr").Skip(1).First(); var value = (string?)first.Attribute("val"); first.SetAttributeValue("val", (string?)second.Attribute("val")); second.SetAttributeValue("val", value); break;
                    case "relationship-type":
                        Links().Root?.Elements().Single(e => (string?)e.Attribute("Id") == "rIdTheme").SetAttributeValue("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml"); SaveLinks(); break;
                    case "content-type":
                        var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); types.Root?.Elements().Single(e => (string?)e.Attribute("PartName") == "/" + part).SetAttributeValue("ContentType", "application/xml"); Write(zip, "[Content_Types].xml", types); break;
                    default:
                        part = folder + "/theme/active.xml"; palette.Descendants(A + "srgbClr").First().SetAttributeValue("val", "EE00AA");
                        Links().Root?.Elements().Single(e => (string?)e.Attribute("Id") == "rIdTheme").SetAttributeValue("Target", "theme/active.xml"); SaveLinks();
                        var ct = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); ct.Root?.Add(new XElement(ct.Root.Name.Namespace + "Override", new XAttribute("PartName", "/" + part), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.theme+xml"))); Write(zip, "[Content_Types].xml", ct); break;
                }
                Write(zip, part, xml);
                XDocument Links() => links ??= SpreadsheetConversionTests.ReadXml(zip, folder + "/_rels/" + (document ? "document" : "workbook") + ".xml.rels");
                void SaveLinks() => Write(zip, folder + "/_rels/" + (document ? "document" : "workbook") + ".xml.rels", Links());
            }
            if (mutation == "content-type") { Assert.Throws<DocumentFormat.OpenXml.Packaging.OpenXmlPackageException>(() => TargetValidation.Validate(path)); }
            else { Assert.Empty(TargetValidation.Validate(path)); }
            Assert.NotEmpty(ContentExpectations.Check(path, ThemePaletteFixture.Expectations, "palette"));
            foreach (var intent in new[] { "content", "formatting" }) { Assert.Empty(ContentExpectations.Check(path, ThemePaletteFixture.Expectations, intent)); }
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task OriginalValueEditsFailOnlyContentIntent(bool document)
    {
        await SvgImageTests.WithFile(document, fixture.Output(document), path =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = document ? "word/document.xml" : "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
                xml.Descendants().First(e => e.Name.LocalName == "t" && e.Value == (document ? "Original colors" : "original")).Value = "Edited"; Write(zip, part, xml);
            }
            Assert.NotEmpty(ContentExpectations.Check(path, ThemePaletteFixture.Expectations, "content"));
            foreach (var intent in new[] { "formatting", "palette" }) { Assert.Empty(ContentExpectations.Check(path, ThemePaletteFixture.Expectations, intent)); }
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ExplicitColorEditsFailFormattingWithoutChangingContentOrPalette(bool document)
    {
        await SvgImageTests.WithFile(document, fixture.Output(document), path =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = document ? "word/document.xml" : "xl/styles.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
                var color = xml.Descendants().First(e => e.Name.LocalName == "color" && e.Attributes().Any(a => a.Name.LocalName == (document ? "val" : "rgb") && a.Value == (document ? "A12345" : "FFA12345")));
                color.Attributes().Single(a => a.Name.LocalName == (document ? "val" : "rgb")).Value = document ? "EE00AA" : "FFEE00AA"; Write(zip, part, xml);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, ThemePaletteFixture.Expectations, "formatting"));
            foreach (var intent in new[] { "content", "palette" }) { Assert.Empty(ContentExpectations.Check(path, ThemePaletteFixture.Expectations, intent)); }
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task EquivalentLivePartAndRgbSpellingPassWithoutCanonicalThemePath(bool document)
    {
        await SvgImageTests.WithFile(document, fixture.Output(document), path =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var folder = document ? "word" : "xl"; var old = folder + "/theme/theme1.xml"; var part = folder + "/theme/author.xml";
                var xml = SpreadsheetConversionTests.ReadXml(zip, old); zip.GetEntry(old)?.Delete();
                foreach (var color in xml.Descendants(A + "srgbClr")) { color.SetAttributeValue("val", ((string?)color.Attribute("val"))?.ToLowerInvariant()); }
                Write(zip, part, xml);
                var linksPart = folder + "/_rels/" + (document ? "document" : "workbook") + ".xml.rels"; var links = SpreadsheetConversionTests.ReadXml(zip, linksPart);
                var link = links.Root?.Elements().Single(e => (string?)e.Attribute("Id") == "rIdTheme"); link?.SetAttributeValue("Id", "AuthorPalette"); link?.SetAttributeValue("Target", "theme/author.xml"); Write(zip, linksPart, links);
                var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml"); types.Root?.Elements().Single(e => (string?)e.Attribute("PartName") == "/" + old).SetAttributeValue("PartName", "/" + part); Write(zip, "[Content_Types].xml", types);
            }
            Assert.Empty(TargetValidation.Validate(path)); foreach (var intent in new[] { "content", "formatting", "palette" }) { Assert.Empty(ContentExpectations.Check(path, ThemePaletteFixture.Expectations, intent)); }
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AutomaticStyleContainerCannotSelectAGlobalTheme(bool document)
    {
        using var input = Source(document, xml =>
        {
            var theme = xml.Descendants(L + "theme").Single(); theme.Remove();
            xml.Root?.Element(XName.Get("automatic-styles", "urn:oasis:names:tc:opendocument:xmlns:office:1.0"))?.Add(theme);
        });
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await ConvertWithSink(document, input, output, UnsupportedContentHandling.AllowLossy, budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await SvgImageTests.WithFile(document, output.ToArray(), path => { using var zip = ZipFile.OpenRead(path); Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("/theme/", StringComparison.Ordinal)); });
        input.Position = 0; using var rejected = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(document, input, rejected, UnsupportedContentHandling.Strict, budget, CancellationToken.None)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task StyleOwnedPaletteAndNamesRefundEveryRefusalAndCancellation(bool document)
        => await ConversionAdmissionAssertions.SweepAsync(fixture.Input(document), document ? TextDocumentConversionTests.Convert : SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task PendingThemeWriteKeepsStyleStorageOwnedThroughCancellation(bool document)
    {
        using var input = Source(document, xml => xml.Descendants(L + "theme").Single().SetAttributeValue(L + "name", new string('n', 100000)));
        using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, (document ? "word" : "xl") + "/theme/theme1.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = Run(document, input, output, UnsupportedContentHandling.Strict, budget, cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current); Assert.True(input.CanRead); Assert.False(output.Disposed);
    }

    private MemoryStream Source(bool document, Action<XDocument> mutate)
    {
        var input = new MemoryStream(); input.Write(fixture.Input(document));
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        { var xml = SpreadsheetConversionTests.ReadXml(zip, "styles.xml"); mutate(xml); Write(zip, "styles.xml", xml); }
        input.Position = 0; return input;
    }
    private static Task Run(bool document, Stream input, Stream output, UnsupportedContentHandling policy, IMemoryBudget budget, CancellationToken token)
        => ConvertWithSink(document, input, output, policy, budget, new SpreadsheetConversionTests.DiagnosticSink(), token);
    private static Task ConvertWithSink(bool document, Stream input, Stream output, UnsupportedContentHandling policy, IMemoryBudget budget, IConversionDiagnosticSink sink, CancellationToken token)
        => document ? TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, token) : SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, token);
    private static async Task Inspect(bool document, byte[] bytes, Action<string> inspect)
        => await SvgImageTests.WithFile(document, bytes, path =>
        {
            Assert.Empty(TargetValidation.Validate(path)); foreach (var intent in new[] { "content", "formatting", "palette" }) { Assert.Empty(ContentExpectations.Check(path, ThemePaletteFixture.Expectations, intent)); } inspect(path);
        });
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

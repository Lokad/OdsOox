using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CapitalHyphenationIntentFixture() : SemanticFeatureFixture("capital-hyphenation.odt.xml", "features/capital-hyphenation-expectations.json", ["content", "hyphenation", "caps", "ladder", "zone"]) { }

public sealed class CapitalHyphenationIntentTests(CapitalHyphenationIntentFixture fixture) : IClassFixture<CapitalHyphenationIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/capital-hyphenation-expectations.json");

    [Fact]
    public Task CaseMaskCapitalPolicyAndLineLimitHaveIndependentIntent() => fixture.WithCopyAsync((path, expected) =>
    { foreach (var intent in new[] { "content", "hyphenation", "caps", "ladder", "zone" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); } });

    [Theory]
    [InlineData("caps")] [InlineData("remove")] [InlineData("live")] [InlineData("ladder")]
    [InlineData("zone")] [InlineData("zone-remove")] [InlineData("zone-live")]
    public async Task SchemaValidPolicyChangesFailOnlyTheAffectedIntent(string mutation)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.CopyOutput());
        var zone = mutation.StartsWith("zone", StringComparison.Ordinal);
        var live = mutation is "live" or "zone-live";
        if (live) { NativeDocumentMutation.Redirect(stream, "settings.xml", "live-settings.xml", "settings"); }
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var part = live ? "word/live-settings.xml" : "word/settings.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            var property = xml.Descendants(W + (zone ? "hyphenationZone" : mutation == "ladder" ? "consecutiveHyphenLimit" : "doNotHyphenateCaps")).Single();
            if (mutation is "remove" or "zone-remove") { property.Remove(); } else { property.SetAttributeValue(W + "val", zone ? "360" : mutation == "ladder" ? "1" : "0"); }
            zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output);
        }
        await DocumentOutputAssertions.Inspect(stream.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); Assert.Empty(ContentExpectations.Check(path, Expectations, "hyphenation"));
            Assert.Equal(mutation == "ladder" || zone, ContentExpectations.Check(path, Expectations, "caps").Count == 0);
            Assert.Equal(mutation != "ladder", ContentExpectations.Check(path, Expectations, "ladder").Count == 0);
            Assert.Equal(!zone, ContentExpectations.Check(path, Expectations, "zone").Count == 0);
        });
    }

    [Fact]
    public Task EquivalentNativeBooleanSpellingDoesNotDependOnSerializedPresence() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/settings.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            xml.Descendants(W + "doNotHyphenateCaps").Single().Attribute(W + "val")?.Remove();
            zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output);
        }
        Assert.Empty(TargetValidation.Validate(path)); foreach (var intent in new[] { "content", "hyphenation", "caps", "ladder", "zone" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    [Theory]
    [InlineData("0pt", true)] [InlineData("0.00000000000000000000000000000000000000000000000001pt", false)]
    public Task NativeZeroMeasuresCannotRoundAwayNonzeroIntent(string measure, bool equivalent) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/settings.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            xml.Descendants(W + "hyphenationZone").Single().SetAttributeValue(W + "val", measure);
            zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Equal(equivalent, ContentExpectations.Check(path, expected, "zone").Count == 0);
        foreach (var intent in new[] { "content", "hyphenation", "caps", "ladder" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    [Fact]
    public async Task AllAdmissionsAndCancellationRefundBothPolicyScalarsAndSourceStyles()
    {
        var source = await FeatureFixtureSource.CreateAsync("capital-hyphenation.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }
}

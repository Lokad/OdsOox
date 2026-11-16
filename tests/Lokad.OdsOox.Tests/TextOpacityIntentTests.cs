using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TextOpacityIntentFixture() : SemanticFeatureFixture("text-opacity.odt.xml", "features/text-opacity-expectations.json", ["content", "opacity", "notes", "comments", "header"]) { }

public sealed class TextOpacityIntentTests(TextOpacityIntentFixture fixture) : IClassFixture<TextOpacityIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";

    [Fact]
    public Task StoredTextColorsOpacityAndStoriesHaveIndependentIntent() => fixture.WithCopyAsync((path, expected) =>
    { foreach (var intent in new[] { "content", "opacity", "notes", "comments", "header" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); } });

    [Theory]
    [InlineData("alpha")] [InlineData("direction")] [InlineData("rgb")] [InlineData("auto-for-rgb")]
    [InlineData("rgb-for-auto")] [InlineData("opaque-reset")] [InlineData("sentinel")] [InlineData("dormant")] [InlineData("remove")]
    public Task SchemaValidEffectsCannotHideBehindUnchangedText(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/document.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            var text = mutation switch { "rgb-for-auto" => "Automatic half", "opaque-reset" => "Reset blue", "sentinel" => "Automatic sentinel", "dormant" => "Restored invisible red", "remove" => "Bound red", _ => "Quarter red" };
            var run = xml.Descendants(W + "r").Single(r => string.Concat(r.Elements(W + "t").Select(t => t.Value)) == text);
            var fill = Assert.IsType<XElement>(run.Element(W + "rPr")?.Element(W14 + "textFill")); var selector = Assert.IsType<XElement>(fill.Element(W14 + "solidFill")?.Elements().Single());
            var original = fill.ToString();
            if (mutation == "remove") { fill.Remove(); }
            else if (mutation is "auto-for-rgb" or "rgb-for-auto")
            {
                selector.Name = W14 + (mutation == "auto-for-rgb" ? "schemeClr" : "srgbClr"); selector.SetAttributeValue(W14 + "val", mutation == "auto-for-rgb" ? "phClr" : "000000");
            }
            else if (mutation == "rgb") { selector.SetAttributeValue(W14 + "val", "00FF00"); }
            else { selector.Element(W14 + "alpha")?.SetAttributeValue(W14 + "val", mutation switch { "alpha" => "74999", "direction" => "25000", "opaque-reset" => "75000", "sentinel" => "100000", _ => "0" }); }
            Assert.True(mutation == "remove" || fill.ToString() != original); Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "opacity")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("notes", "word/footnotes.xml", "Note half")]
    [InlineData("comments", "word/comments.xml", "Comment half")]
    [InlineData("header", "word/header1.xml", "Header half")]
    public Task EachStoryChecksItsOwnEffectWhileMainTextAndEffectsStayIntact(string intent, string part, string text) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, part); var run = xml.Descendants(W + "r").Single(r => string.Concat(r.Elements(W + "t").Select(t => t.Value)) == text);
            run.Descendants(W14 + "alpha").Single().SetAttributeValue(W14 + "val", "25000"); Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, intent)); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "opacity"));
    });

    [Fact]
    public Task LosingAStoredTransparentRunFailsContentWithAllOtherEffectsIntact() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "word/document.xml"; var xml = TextDocumentConversionTests.Read(zip, part); xml.Descendants(W + "t").Single(t => t.Value == "Transparent red").Value = ""; Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("remove")] [InlineData("legacy")] [InlineData("live")]
    public async Task NativeCompatibilityActivationCannotHideBehindIntactEffects(string mutation)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.CopyOutput());
        if (mutation == "live") { NativeDocumentMutation.Redirect(stream, "settings.xml", "live-settings.xml", "settings"); }
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var part = mutation == "live" ? "word/live-settings.xml" : "word/settings.xml";
            var xml = TextDocumentConversionTests.Read(zip, part); var mode = xml.Descendants(W + "compatSetting").Single();
            if (mutation == "remove") { mode.Remove(); } else { mode.SetAttributeValue(W + "val", "12"); }
            Write(zip, part, xml);
        }
        await DocumentOutputAssertions.Inspect(stream.ToArray(), path => { Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(AppContext.BaseDirectory, "fixtures/features/text-opacity-expectations.json"), "opacity")); Assert.Empty(ContentExpectations.Check(path, Path.Combine(AppContext.BaseDirectory, "fixtures/features/text-opacity-expectations.json"), "content")); });
    }

    [Fact]
    public async Task OpacityCanComeFromTheLiveStyleWithTheCanonicalPartStillPresent()
    {
        using var stream = new MemoryStream(); stream.Write(fixture.CopyOutput());
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            const string part = "word/document.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            xml.Descendants(W + "r").Single(r => string.Concat(r.Elements(W + "t").Select(t => t.Value)) == "Half red").Element(W + "rPr")?.Element(W14 + "textFill")?.Remove(); Write(zip, part, xml);
        }
        NativeDocumentMutation.Redirect(stream, "styles.xml", "live-styles.xml", "styles"); var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/text-opacity-expectations.json");
        await DocumentOutputAssertions.Inspect(stream.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "opacity")));
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            const string part = "word/live-styles.xml"; var xml = TextDocumentConversionTests.Read(zip, part);
            xml.Descendants(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == "R50").Descendants(W14 + "alpha").Single().SetAttributeValue(W14 + "val", "25000"); Write(zip, part, xml);
        }
        await DocumentOutputAssertions.Inspect(stream.ToArray(), path => { Assert.NotEmpty(ContentExpectations.Check(path, expected, "opacity")); Assert.Empty(ContentExpectations.Check(path, expected, "content")); });
    }

    [Fact]
    public async Task HeaderFormattingFollowsBothLiveMainAndHeaderBindings()
    {
        using var stream = new MemoryStream(); stream.Write(fixture.CopyOutput()); NativeDocumentMutation.Redirect(stream, "document.xml", "live-document.xml", "officeDocument");
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            const string header = "word/live-header.xml"; var xml = TextDocumentConversionTests.Read(zip, "word/header1.xml"); xml.Descendants(W14 + "alpha").Single().SetAttributeValue(W14 + "val", "25000"); Write(zip, header, xml);
            const string relationships = "word/_rels/live-document.xml.rels"; var links = TextDocumentConversionTests.Read(zip, relationships); links.Root?.Elements().Single(e => (string?)e.Attribute("Target") == "header1.xml").SetAttributeValue("Target", "live-header.xml"); Write(zip, relationships, links);
            var types = TextDocumentConversionTests.Read(zip, "[Content_Types].xml"); var definition = new XElement(types.Root?.Elements().Single(e => (string?)e.Attribute("PartName") == "/word/header1.xml") ?? throw new InvalidDataException()); definition.SetAttributeValue("PartName", "/" + header); types.Root?.Add(definition); Write(zip, "[Content_Types].xml", types);
        }
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/text-opacity-expectations.json");
        await DocumentOutputAssertions.Inspect(stream.ToArray(), path => { Assert.NotEmpty(ContentExpectations.Check(path, expected, "header")); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "opacity")); });
    }

    [Fact]
    public async Task AllAdmissionsAndCancellationRefundTheSharedStyleAndStoryOwners()
    {
        var prepared = await FeatureFixtureSource.CreateAsync("text-opacity.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(prepared.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task CancellationKeepsStyleStorageOwnedThroughTheHeldNativeWrite()
    {
        var prepared = await FeatureFixtureSource.CreateAsync("text-opacity.odt.xml"); using var input = new MemoryStream(prepared.Input); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/styles.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var task = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(task, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30)); if (task.IsCompleted) { await task; }
        var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(task.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task); Assert.Equal(0, budget.Current); input.Position = 0;
        using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(prepared.Output, replay.ToArray()); Assert.Equal(0, budget.Current);
    }

    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

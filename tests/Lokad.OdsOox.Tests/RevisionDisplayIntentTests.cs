using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class RevisionDisplayIntentFixture() : SemanticFeatureFixture("revision-display.odt.xml", "features/revision-display-expectations.json", ["display", "history", "content"]) { }

public sealed class RevisionDisplayIntentTests(RevisionDisplayIntentFixture fixture) : IClassFixture<RevisionDisplayIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("insDel")] [InlineData("formatting")] [InlineData("both")] [InlineData("omission")]
    public Task VisibilityLossFailsIndependentlyOfHistoryAndComments(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/settings.xml"); var view = xml.Descendants(W + "revisionView").Single();
            if (mutation == "omission") { view.Remove(); }
            else
            {
                foreach (var name in mutation == "both" ? new[] { "insDel", "formatting" } : [mutation])
                { view.SetAttributeValue(W + name, "1"); }
            }
            Write(zip, "word/settings.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "display"));
        Assert.Empty(ContentExpectations.Check(path, expected, "history")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("0")] [InlineData("false")] [InlineData("off")]
    public Task EquivalentHiddenLexicalFormsRetainAllThreeIntents(string lexical) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/settings.xml"); var view = xml.Descendants(W + "revisionView").Single();
            view.SetAttributeValue(W + "insDel", lexical); view.SetAttributeValue(W + "formatting", lexical); Write(zip, "word/settings.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "display", "history", "content" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    [Theory]
    [InlineData("1")] [InlineData("true")] [InlineData("on")] [InlineData("attributes omitted")] [InlineData("element omitted")]
    public Task ShownViewsUseNativeDefaultsIndependentlyOfPreservedHistory(string lexical) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/settings.xml"); var view = xml.Descendants(W + "revisionView").Single();
            if (lexical == "element omitted") { view.Remove(); }
            else
            {
                view.SetAttributeValue(W + "insDel", lexical == "attributes omitted" ? null : lexical);
                view.SetAttributeValue(W + "formatting", lexical == "attributes omitted" ? null : lexical);
            }
            Write(zip, "word/settings.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { showRevisionChanges = true })));
        Assert.Empty(ContentExpectations.Check(path, expected, "history")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task LiveMainAndSettingsRelationshipsControlVisibilityWithBothCanonicalPartsIntact() => fixture.WithCopyAsync((path, expected) =>
    {
        var bytes = fixture.CopyOutput(); using var output = new MemoryStream(bytes.Length * 2); output.Write(bytes);
        NativeDocumentMutation.Redirect(output, "settings.xml", "live-settings.xml", "settings");
        NativeDocumentMutation.Redirect(output, "document.xml", "live-document.xml", "officeDocument"); File.WriteAllBytes(path, output.ToArray());
        Assert.Empty(ContentExpectations.Check(path, expected, "display"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/live-settings.xml"); var view = xml.Descendants(W + "revisionView").Single();
            view.SetAttributeValue(W + "insDel", "1"); view.SetAttributeValue(W + "formatting", "1"); Write(zip, "word/live-settings.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "display"));
        Assert.Empty(ContentExpectations.Check(path, expected, "history")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task APackageWithoutASettingsPartUsesShownDefaults() => fixture.WithCopyAsync((path, _) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            zip.GetEntry("word/settings.xml")?.Delete();
            var links = TextDocumentConversionTests.Read(zip, "word/_rels/document.xml.rels");
            links.Root?.Elements().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/settings", StringComparison.Ordinal) == true).Remove();
            Write(zip, "word/_rels/document.xml.rels", links);
            var types = TextDocumentConversionTests.Read(zip, "[Content_Types].xml");
            types.Root?.Elements().Single(e => (string?)e.Attribute("PartName") == "/word/settings.xml").Remove(); Write(zip, "[Content_Types].xml", types);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { showRevisionChanges = true })));
    });

    [Fact]
    public async Task VisibilityAndHistoryRefundEveryAdmissionAndCancellationFailure()
    {
        var source = await FeatureFixtureSource.CreateAsync("revision-display.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task HeldSettingsIoKeepsOwnershipUntilCancellationCompletesAndTheBudgetIsReusable()
    {
        var source = await FeatureFixtureSource.CreateAsync("revision-display.odt.xml");
        using var input = new MemoryStream(source.Input, false); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/settings.xml", PartWritePoint.Header);
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
        input.Position = 0; using var recovery = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, recovery, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(source.Output, recovery.ToArray()); Assert.Equal(0, budget.Current);
    }

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

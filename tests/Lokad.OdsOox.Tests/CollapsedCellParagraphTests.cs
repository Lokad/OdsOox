using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CollapsedCellParagraphFixture() : SemanticFeatureFixture("collapsed-cell-paragraphs.odt.xml", "features/collapsed-cell-paragraphs-expectations.json", ["content"]) { }

public sealed class CollapsedCellParagraphTests(CollapsedCellParagraphFixture fixture) : IClassFixture<CollapsedCellParagraphFixture>
{
    [Theory]
    [InlineData("true")] [InlineData("1")] [InlineData(" \ttrue\r\n ")]
    public async Task CollapsingModeUsesNativeDefaultsWithoutAddingSettingsOrCellFlags(string value)
    {
        using var neutral = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        var baseline = await TextDocumentConversionTests.ConvertBytes(neutral);
        foreach (var policy in Policies)
        {
            using var source = Source(Item("boolean", value), "configuration-settings"); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var output = await DocumentSettingsTests.Convert(source, policy, sink);
            Assert.Empty(sink.Diagnostics); Assert.Equal(baseline, output);
            using var bytes = new MemoryStream(output); using var zip = new ZipArchive(bytes, ZipArchiveMode.Read);
            Assert.Null(zip.GetEntry("word/settings.xml"));
        }
    }

    [Theory]
    [InlineData("false")] [InlineData("0")] [InlineData(" \r0\t ")]
    public async Task NonCollapsingModeStillRequiresDiagnosedLoss(string value)
    {
        using var neutral = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        var baseline = await TextDocumentConversionTests.ConvertBytes(neutral);
        foreach (var policy in Policies)
        {
            using var source = Source(Item("boolean", value), "configuration-settings"); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, policy, sink));
                Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            }
            else { Assert.Equal(baseline, await DocumentSettingsTests.Convert(source, policy, sink)); }
            Assert.Contains("CollapseEmptyCellPara=false", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("")] [InlineData("TRUE")] [InlineData("True")] [InlineData("2")] [InlineData("yes")]
    public async Task MalformedKnownFlagsFailInUnusedDocumentsUnderEitherPolicy(string value)
    {
        foreach (var policy in Policies)
        {
            using var source = Source(Item("boolean", value), "configuration-settings");
            await Invalid(source, policy);
        }
    }

    [Theory]
    [InlineData("string")] [InlineData("short")] [InlineData("BOOLEAN")]
    public async Task FlagTypesAreValidatedBeforeTheBooleanValue(string type)
    {
        foreach (var policy in Policies)
        {
            using var source = Source(Item(type, "true"), "configuration-settings");
            await Invalid(source, policy);
        }
    }

    [Theory]
    [InlineData("true")] [InlineData("false")]
    public async Task DuplicateNeutralFlagsCannotBypassSettingsValidation(string second)
    {
        foreach (var policy in Policies)
        {
            using var source = Source(Item("boolean", "true") + Item("boolean", second), "configuration-settings");
            await Invalid(source, policy);
        }
    }

    [Theory]
    [InlineData("view-settings")] [InlineData("other-settings")]
    public async Task TheSameNameInAnotherSettingsScopeIsNotAdmitted(string group)
    {
        foreach (var policy in Policies)
        {
            using var source = Source(Item("boolean", "true"), group); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, policy, sink));
                Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            }
            else { await DocumentSettingsTests.Convert(source, policy, sink); }
            Assert.Single(sink.Diagnostics);
        }
    }

    [Fact]
    public Task NestedContentWhitespaceAndAnchoredPicturesKeepTheirNativeStructure() => fixture.WithCopyAsync((path, expected) =>
    {
        using var zip = ZipFile.OpenRead(path); var document = TextDocumentConversionTests.Read(zip, "word/document.xml"); var w = TextDocumentConversionTests.W;
        Assert.Equal(10, document.Descendants(w + "tbl").Count());
        Assert.Empty(document.Descendants(w + "hideMark"));
        Assert.Single(document.Descendants(w + "drawing"));
        Assert.Null(zip.GetEntry("word/settings.xml"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public async Task KnownNeutralFlagsShareExistingAdmissionCancellationAndOwnership()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(AppContext.BaseDirectory, "fixtures/features/collapsed-cell-paragraphs.odt.xml"), path);
            await ConversionAdmissionAssertions.SweepAsync(await File.ReadAllBytesAsync(path), TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
        }
        finally { File.Delete(path); }
    }

    private static readonly UnsupportedContentHandling[] Policies = [UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy];
    private static MemoryStream Source(string items, string group)
    {
        var input = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", "");
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:" + group + "\">" + items + "</c:config-item-set>");
        return input;
    }
    private static string Item(string type, string value) => "<c:config-item c:name=\"CollapseEmptyCellPara\" c:type=\"" + type + "\">" + value + "</c:config-item>";
    private static async Task Invalid(MemoryStream input, UnsupportedContentHandling policy)
    {
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, policy, sink));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Single(sink.Diagnostics);
    }
}

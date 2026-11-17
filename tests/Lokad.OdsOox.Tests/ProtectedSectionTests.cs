using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ProtectedSectionFixture() : SemanticFeatureFixture("protected-sections.odt.xml", "features/protected-sections-expectations.json", ["protection", "content"]);

public sealed class ProtectedSectionTests
{
    [Theory]
    [InlineData("true")] [InlineData(" 1 ")]
    public async Task MainStoryRegionsPreserveIndependentEditableAndLockedBoundaries(string lexical)
    {
        using var source = Source("<text:p>before</text:p><text:section text:name=\"lock\" text:protected=\"" + lexical + "\"><text:p>locked</text:p></text:section><text:p>after</text:p>");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "forms", sectionProtection = new[] { false, true, false }, sectionProtectionEnds = new[] { 0, 1, 2 } }))));
    }

    [Fact]
    public async Task NestedSectionPoliciesOverrideTheContainingRegion()
    {
        using var source = Source("<text:p>before</text:p><text:section text:name=\"lock\" text:protected=\"true\"><text:p>first</text:p><text:section text:name=\"inner\" text:protected=\"false\"><text:p>still locked</text:p></text:section><text:p>last</text:p></text:section><text:p>after</text:p>");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "forms", sectionProtection = new[] { false, true, false, true, false }, sectionProtectionEnds = new[] { 0, 1, 2, 3, 4 } }))));
    }

    [Theory]
    [InlineData("yes")] [InlineData("2")] [InlineData("\u00a0true\u00a0")]
    public async Task InvalidProtectionDoesNotHideBehindAnAlreadyProtectedParent(string lexical)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var source = Source("<text:section text:name=\"outer\" text:protected=\"true\"><text:section text:name=\"inner\" text:protected=\"" + lexical + "\"><text:p>keep</text:p></text:section></text:section>");
            var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(source, policy, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Contains("Boolean", error.Diagnostic.Message, StringComparison.Ordinal);
        }
    }

    private static MemoryStream Source(string body) => TextDocumentConversionTests.Package(body, "", "");

    [Fact]
    public async Task TerminalRegionsKeepTheEndOfTheDocumentProtected()
    {
        using var source = Source("<text:p>before</text:p><text:section text:name=\"lock\" text:protected=\"true\"><text:p>locked</text:p></text:section>");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "forms", sectionProtection = new[] { false, true }, sectionProtectionEnds = new[] { 0, 1 } }))));
    }

    [Fact]
    public async Task AProtectedTableUsesTheExistingPostTableBoundaryCarrier()
    {
        using var source = Source("<text:p>before</text:p><text:section text:name=\"lock\" text:protected=\"true\"><table:table><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table></text:section><text:p>after</text:p>");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "forms", sectionProtection = new[] { false, true, false }, sectionProtectionEnds = new[] { 0, 2, 3 } }))));
    }

    [Theory]
    [InlineData("<text:section text:name=\"empty\" text:protected=\"true\"/>")]
    [InlineData("<text:section text:name=\"empty\" text:protected=\"true\"></text:section>")]
    [InlineData("<text:section text:name=\"outer\" text:protected=\"true\"><text:p>first</text:p><text:section text:name=\"inner\" text:protected=\"false\"/><text:p>last</text:p></text:section>")]
    public async Task UnrepresentableEmptyPoliciesRequireDiagnosedLoss(string body)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var source = Source(body); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            { var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(source, policy, sink)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); }
            else { _ = await DocumentInsertionBoundaryTests.Convert(source, policy, sink); Assert.NotEmpty(sink.Diagnostics); }
        }
    }

    [Fact]
    public async Task ExplicitlyDisabledFormModeCannotSilentlyBecomeEnabled()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var source = Source("<text:section text:name=\"lock\" text:protected=\"true\"><text:p>locked</text:p></text:section>");
            DocumentSettingsTests.AddSettings(source, "<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"ProtectForm\" c:type=\"boolean\">false</c:config-item></c:config-item-set>"); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(source, policy, sink))).Failure); }
            else
            { await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(source, policy, sink), path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "forms", sectionProtection = new[] { true } })))); }
            Assert.Single(sink.Diagnostics); Assert.Contains("disabled document form mode", sink.Diagnostics[0].Message, StringComparison.Ordinal); Assert.Equal("settings.xml", sink.Diagnostics[0].Part);
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ProtectedRegionsShareTheListAndColumnLayoutPath(bool columns)
    {
        var styles = columns
            ? "<style:style style:name=\"C\" style:family=\"section\"><style:section-properties><style:columns fo:column-count=\"2\"/></style:section-properties></style:style>"
            : "<text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"/></text:list-style>";
        var region = columns ? "<text:section text:name=\"lock\" text:style-name=\"C\" text:protected=\"true\"><text:p>locked</text:p></text:section>"
            : "<text:section text:name=\"lock\" text:protected=\"true\"><text:list text:style-name=\"L\"><text:list-item><text:p>locked</text:p></text:list-item></text:list></text:section>";
        using var source = TextDocumentConversionTests.Package("<text:p>before</text:p>" + region + "<text:p>after</text:p>", styles, "");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "forms", sectionProtection = new[] { false, true, false }, sectionProtectionEnds = new[] { 0, 1, 2 } }))));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DistinctProtectedOwnersKeepIndependentBoundariesEvenWithEqualPolicies(bool nested)
    {
        var body = nested ? "<text:section text:name=\"outer\" text:protected=\"true\"><text:p>first</text:p><text:section text:name=\"inner\" text:protected=\"true\"><text:p>inner</text:p></text:section><text:p>last</text:p></text:section>"
            : "<text:section text:name=\"first\" text:protected=\"true\"><text:p>first</text:p></text:section><text:section text:name=\"second\" text:protected=\"true\"><text:p>second</text:p></text:section>";
        using var source = Source("<text:p>before</text:p>" + body + "<text:p>after</text:p>");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => Assert.Empty(DocumentSettingExpectations.Check(path, nested
            ? JsonSerializer.SerializeToElement(new { sectionProtection = new[] { false, true, true, true, false }, sectionProtectionEnds = new[] { 0, 1, 2, 3, 4 } })
            : JsonSerializer.SerializeToElement(new { sectionProtection = new[] { false, true, true, false }, sectionProtectionEnds = new[] { 0, 1, 2, 3 } }))));
    }

    [Fact]
    public async Task AProtectedIndexBodyKeepsItsIndependentEditableTitle()
    {
        using var source = Source("<text:p>before</text:p><text:table-of-content text:name=\"Index\" text:protected=\"true\"><text:table-of-content-source text:outline-level=\"1\"/><text:index-body><text:index-title text:name=\"Title\"><text:p>title</text:p></text:index-title><text:p>entry</text:p></text:index-body></text:table-of-content><text:p>after</text:p>");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "forms", protectedParagraphs = new[] { false, false, true, false } }))));
    }

    [Fact]
    public async Task AColumnJumpAtAProtectionBoundaryIdentifiesTheActualLoss()
    {
        const string styles = "<style:style style:name=\"C\" style:family=\"section\"><style:section-properties><style:columns fo:column-count=\"2\"/></style:section-properties></style:style><style:style style:name=\"Jump\" style:family=\"paragraph\"><style:paragraph-properties fo:break-before=\"column\"/></style:style>";
        using var source = TextDocumentConversionTests.Package("<text:section text:name=\"columns\" text:style-name=\"C\"><text:p>before</text:p><text:section text:name=\"lock\" text:style-name=\"C\" text:protected=\"true\"><text:p text:style-name=\"Jump\">locked</text:p></text:section><text:p>after</text:p></text:section>", styles, "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(source, UnsupportedContentHandling.Strict, sink)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Contains("protection boundary", error.Diagnostic.Message, StringComparison.Ordinal);
    }
}

public sealed class ProtectedSectionIntentTests(ProtectedSectionFixture fixture) : IClassFixture<ProtectedSectionFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("protected boundary omitted")] [InlineData("lock disabled")] [InlineData("outside locked")] [InlineData("boundary moved")] [InlineData("mode disabled")] [InlineData("active boundary")]
    public Task SchemaValidPolicyAndBoundaryChangesFailWithoutChangingText(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var main = TextDocumentConversionTests.Read(zip, "word/document.xml"); var regions = main.Descendants(W + "sectPr").ToArray();
            if (mutation == "mode disabled")
            { var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml"); settings.Descendants(W + "documentProtection").Single().SetAttributeValue(W + "enforcement", "0"); Write(zip, "word/settings.xml", settings); }
            else if (mutation is "boundary moved" or "active boundary")
            { var paragraphs = main.Descendants(W + "p").ToArray(); regions[1].Remove(); var properties = paragraphs[1].Element(W + "pPr") ?? throw new InvalidDataException(); properties.Add(regions[1]); }
            else if (mutation == "protected boundary omitted") { regions[1].Remove(); }
            else { regions[mutation == "outside locked" ? 0 : 1].Element(W + "formProt")?.SetAttributeValue(W + "val", mutation == "outside locked" ? "1" : "0"); }
            if (mutation == "active boundary") { NativeDocumentMutation.RedirectRelatedPart(zip, "", "word/document.xml", "word/active-document.xml", "officeDocument", main); }
            else { Write(zip, "word/document.xml", main); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "protection")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("true")] [InlineData("on")] [InlineData("attribute omitted")] [InlineData("element omitted")]
    public Task EquivalentNativeTrueDefaultsRetainPolicyAndBoundaries(string spelling) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var main = TextDocumentConversionTests.Read(zip, "word/document.xml"); var node = main.Descendants(W + "sectPr").ElementAt(1).Element(W + "formProt") ?? throw new InvalidDataException();
            if (spelling == "element omitted") { node.Remove(); } else { node.SetAttributeValue(W + "val", spelling == "attribute omitted" ? null : spelling); }
            Write(zip, "word/document.xml", main);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "protection")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentLiveBindingsRetainContentPolicyAndBoundaryIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput()); NativeDocumentMutation.Redirect(output, "settings.xml", "active-settings.xml", "settings"); NativeDocumentMutation.Redirect(output, "document.xml", "active-document.xml", "officeDocument"); File.WriteAllBytes(path, output.ToArray());
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "protection")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task AdditionalNativeFragmentsWithTheSameEditingPolicyRetainBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var main = TextDocumentConversionTests.Read(zip, "word/document.xml"); var locked = main.Descendants(W + "sectPr").ElementAt(1); var properties = main.Descendants(W + "p").ElementAt(1).Element(W + "pPr") ?? throw new InvalidDataException();
            properties.Add(new XElement(locked)); Write(zip, "word/document.xml", main);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "protection")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public async Task PlannedProtectionBoundariesRefundEveryRefusalAndCancellation()
    {
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(AppContext.BaseDirectory, "fixtures/features/protected-sections.odt.xml"), source);
            await ConversionAdmissionAssertions.SweepAsync(await File.ReadAllBytesAsync(source), TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
        }
        finally { File.Delete(source); }
    }

    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

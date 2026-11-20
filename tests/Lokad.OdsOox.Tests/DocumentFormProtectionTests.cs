using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentFormProtectionFixture() : SemanticFeatureFixture("form-protection.odt.xml", "features/form-protection-expectations.json", ["content", "protection"]);

public sealed class DocumentFormProtectionTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("true", true)] [InlineData("false", false)] [InlineData(" 1 ", true)] [InlineData("\t0\n", false)]
    public async Task ProtectionAloneCreatesLinkedSettingsWithoutInventingOtherPolicies(string lexical, bool protect)
    {
        using var input = Source(Item(lexical, "boolean"));
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = protect ? "forms" : "none", sectionProtection = new[] { false }, readOnlyRecommended = false })));
            using var zip = ZipFile.OpenRead(path); var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml"); var node = Assert.Single(settings.Root?.Elements() ?? []);
            Assert.Equal(W + "documentProtection", node.Name); Assert.Null(node.Attribute(W + "hash")); Assert.Null(node.Attribute(W + "password"));
            Assert.Equal("keep 世界", TextDocumentConversionTests.Text(TextDocumentConversionTests.Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        });
    }

    [Theory]
    [InlineData(true, false, false, true)] [InlineData(true, true, true, false)]
    [InlineData(false, false, true, false)] [InlineData(false, true, false, true)]
    public async Task ProtectionReadOnlyAdviceRecordingAndVisibilityComposeIndependently(bool protect, bool recommend, bool record, bool show)
    {
        using var input = DocumentInsertionTests.Source("<text:p>keep</text:p>", "", record ? "true" : "false");
        DocumentSettingsTests.AddSettings(input, Group("configuration-settings", Item(protect ? "true" : "false", "boolean") + Other("LoadReadonly", recommend)) + Group("view-settings", Other("ShowRedlineChanges", show)));
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = protect ? "forms" : "none", sectionProtection = new[] { false }, readOnlyRecommended = recommend, showRevisionChanges = show })));
            var history = DocumentRevisionHistory.Read(path); Assert.Empty(history.Errors); Assert.Equal(record, history.Tracking); Assert.Equal(new[] { "keep" }, history.AcceptedParagraphs); Assert.Equal(history.AcceptedParagraphs, history.RejectedParagraphs);
        });
    }

    [Theory]
    [InlineData("yes", "boolean")] [InlineData("True", "boolean")] [InlineData("2", "boolean")]
    [InlineData("false", "string")] [InlineData("<c:config-item/>false", "boolean")]
    public async Task MalformedKnownProtectionFailsUnderBothPolicies(string value, string type)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(Item(value, type)); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None)); Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task DuplicateProtectionCannotChooseTheLastValue()
    {
        using var input = Source(Item("true", "boolean") + Item("false", "boolean"));
        Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
    }

    [Fact]
    public async Task AnAbsentFlagDoesNotInventEditingRestrictions()
    {
        using var input = TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", "");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "none" })));
            using var zip = ZipFile.OpenRead(path); Assert.Null(zip.GetEntry("word/settings.xml"));
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task EveryPlannedColumnSectionRetainsItsUnprotectedPolicy(bool protect)
    {
        const string styles = "<style:style style:name=\"Columns\" style:family=\"section\"><style:section-properties><style:columns fo:column-count=\"2\" fo:column-gap=\"0.2in\"/></style:section-properties></style:style>";
        using var input = TextDocumentConversionTests.Package("<text:p>before</text:p><text:section text:name=\"Columns\" text:style-name=\"Columns\"><text:p>columns</text:p></text:section><text:p>after</text:p>", styles, "");
        DocumentSettingsTests.AddSettings(input, Group("configuration-settings", Item(protect ? "true" : "false", "boolean")));
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = protect ? "forms" : "none", sectionProtection = new[] { false, false, false } })));
            Assert.Equal(3, DocumentSections.Read(path).Count);
        });
    }

    [Fact]
    public async Task FormModeSharesTheFinalSectionWithExistingNoteConfiguration()
    {
        using var input = TextDocumentConversionTests.Package("<text:p>before<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p>note body</text:p></text:note-body></text:note>after</text:p>", "", "");
        DocumentSettingsTests.AddSettings(input, Group("configuration-settings", Item("true", "boolean")));
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "forms", sectionProtection = new[] { false } })));
            using var zip = ZipFile.OpenRead(path); var main = TextDocumentConversionTests.Read(zip, "word/document.xml"); var section = Assert.Single(main.Descendants(W + "sectPr"));
            Assert.Single(section.Elements(W + "footnotePr")); Assert.Single(main.Descendants(W + "footnoteReference")); Assert.Contains("note body", TextDocumentConversionTests.Text(TextDocumentConversionTests.Read(zip, "word/footnotes.xml").Root ?? throw new InvalidDataException()), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task FormModeDoesNotConcealUnsupportedProtectedSourceRegions()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = TextDocumentConversionTests.Package("<table:table><table:table-column/><table:table-row><table:table-cell><text:section text:name=\"Locked\" text:protected=\"true\"><text:p>keep</text:p></text:section></table:table-cell></table:table-row></table:table>", "", ""); DocumentSettingsTests.AddSettings(input, Group("configuration-settings", Item("true", "boolean"))); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input, policy, sink))).Failure); }
            else
            { await DocumentOutputAssertions.Inspect(await DocumentInsertionBoundaryTests.Convert(input, policy, sink), path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { sectionProtection = new[] { false } })))); }
            Assert.Contains(sink.Diagnostics, d => d.Message.Contains("Section protection", StringComparison.Ordinal));
        }
    }

    private static MemoryStream Source(string items)
    {
        var input = TextDocumentConversionTests.Package("<text:p>keep 世界</text:p>", "", ""); DocumentSettingsTests.AddSettings(input, Group("configuration-settings", items)); return input;
    }
    private static string Group(string name, string items) => "<c:config-item-set c:name=\"app:" + name + "\">" + items + "</c:config-item-set>";
    private static string Item(string value, string type) => "<c:config-item c:name=\"ProtectForm\" c:type=\"" + type + "\">" + value + "</c:config-item>";
    private static string Other(string name, bool value) => "<c:config-item c:name=\"" + name + "\" c:type=\"boolean\">" + (value ? "true" : "false") + "</c:config-item>";
}

public sealed class DocumentFormProtectionIntentTests(DocumentFormProtectionFixture fixture) : IClassFixture<DocumentFormProtectionFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("disabled")] [InlineData("enforcement omitted")] [InlineData("readOnly")]
    [InlineData("comments")] [InlineData("trackedChanges")] [InlineData("removed")] [InlineData("live")]
    [InlineData("section locked")] [InlineData("section default")] [InlineData("live section")]
    [InlineData("disabled advice")]
    public Task SchemaValidPolicyChangesFailIndependentlyOfUnchangedText(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/settings.xml"); var node = xml.Root?.Element(W + "documentProtection") ?? throw new InvalidDataException();
            if (mutation is "section locked" or "section default" or "live section")
            {
                var main = TextDocumentConversionTests.Read(zip, "word/document.xml"); var region = main.Descendants(W + "formProt").Single();
                if (mutation == "section default") { region.Remove(); } else { region.SetAttributeValue(W + "val", "1"); }
                if (mutation == "live section") { NativeDocumentMutation.RedirectRelatedPart(zip, "", "word/document.xml", "word/active-document.xml", "officeDocument", main); }
                else { Write(zip, "word/document.xml", main); }
            }
            else if (mutation == "disabled advice") { xml.Root?.AddFirst(new XElement(W + "writeProtection", new XAttribute(W + "recommended", "0"))); }
            else if (mutation == "removed") { node.Remove(); }
            else if (mutation is "disabled" or "live") { node.SetAttributeValue(W + "enforcement", "0"); }
            else if (mutation == "enforcement omitted") { node.Attribute(W + "enforcement")?.Remove(); }
            else { node.SetAttributeValue(W + "edit", mutation); }
            if (mutation == "live") { NativeDocumentMutation.RedirectRelatedPart(zip, "word/document.xml", "word/settings.xml", "word/active-settings.xml", "settings", xml); }
            else { Write(zip, "word/settings.xml", xml); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "protection")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("1")] [InlineData("true")] [InlineData("on")]
    public Task EquivalentNativeEnforcementSpellingRetainsTheRestriction(string lexical) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        { var xml = TextDocumentConversionTests.Read(zip, "word/settings.xml"); xml.Root?.Element(W + "documentProtection")?.SetAttributeValue(W + "enforcement", lexical); Write(zip, "word/settings.xml", xml); }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "protection")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("false")] [InlineData("attribute omitted")] [InlineData("element omitted")] [InlineData("none")]
    public Task UnenforcedOrAbsentProtectionPermitsOrdinaryEditing(string spelling) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/settings.xml"); var node = xml.Root?.Element(W + "documentProtection") ?? throw new InvalidDataException();
            if (spelling == "element omitted") { node.Remove(); }
            else if (spelling == "attribute omitted") { node.Attribute(W + "enforcement")?.Remove(); }
            else if (spelling == "none") { node.SetAttributeValue(W + "edit", "none"); }
            else { node.SetAttributeValue(W + "enforcement", spelling); }
            Write(zip, "word/settings.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "none" }))); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task ChangedTextFailsIndependentlyOfTheRetainedRestriction() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        { var xml = TextDocumentConversionTests.Read(zip, "word/document.xml"); xml.Descendants(W + "t").First().Value = "Changed"; Write(zip, "word/document.xml", xml); }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "protection"));
    });

    [Fact]
    public Task EquivalentLiveMainAndSettingsBindingsRetainBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput());
        NativeDocumentMutation.Redirect(output, "settings.xml", "active-settings.xml", "settings"); NativeDocumentMutation.Redirect(output, "document.xml", "active-document.xml", "officeDocument"); File.WriteAllBytes(path, output.ToArray());
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "protection")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class MirroredPageFixture : IAsyncLifetime
{
    public byte[] Input { get; private set; } = [];
    public byte[] Output { get; private set; } = [];
    public async Task InitializeAsync() => (Input, Output) = await FeatureFixtureSource.CreateAsync("mirrored-pages.odt.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class MirroredPageTests(MirroredPageFixture fixture) : IClassFixture<MirroredPageFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/mirrored-pages-expectations.json");

    [Fact]
    public Task NativeMirroringPreservesOddAndEvenBodyMarginsIncludingTheGutter() => Inspect(fixture.Output, path =>
    {
        Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry"));
        Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { mirrorMargins = true })));
        Assert.Single(DocumentSections.Read(path));
    });

    [Theory]
    [InlineData("disabled")] [InlineData("removed")] [InlineData("margins")] [InlineData("gutter")]
    [InlineData("live-settings")] [InlineData("live-main")]
    public async Task SchemaValidGeometryCorruptionFailsWhileOriginalTextStillPasses(string mutation)
    {
        using var output = Copy(fixture.Output);
        if (mutation == "live-settings") { NativeDocumentMutation.Redirect(output, "settings.xml", "live-settings.xml", "settings"); }
        if (mutation == "live-main") { NativeDocumentMutation.Redirect(output, "document.xml", "live-document.xml", "officeDocument"); }
        var part = mutation switch
        {
            "margins" or "gutter" => "word/document.xml", "live-main" => "word/live-document.xml",
            "live-settings" => "word/live-settings.xml", _ => "word/settings.xml"
        };
        Change(output, part, xml =>
        {
            if (mutation is "disabled" or "live-settings") { xml.Descendants(W + "mirrorMargins").Single().SetAttributeValue(W + "val", "0"); }
            else if (mutation == "removed") { xml.Descendants(W + "mirrorMargins").Single().Remove(); }
            else
            {
                var margin = xml.Descendants(W + "pgMar").Single();
                margin.SetAttributeValue(W + (mutation == "gutter" ? "gutter" : "left"), "0");
            }
        });
        await Inspect(output.ToArray(), path =>
        {
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "geometry"));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task TextCorruptionFailsWithoutChangingTheIndependentPageGeometry()
    {
        using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => xml.Descendants(W + "t").First().Value = "Changed.");
        await Inspect(output.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry"));
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task OrdinaryGutterIntentAlsoRejectsIntroducedMirroring()
    {
        var source = await FeatureFixtureSource.CreateAsync("page-gutters.odt.xml");
        using var output = Copy(source.Output);
        Change(output, "word/settings.xml", xml => xml.Root?.AddFirst(new XElement(W + "mirrorMargins")));
        await Inspect(output.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path,
            Path.Combine(AppContext.BaseDirectory, "fixtures/features/page-gutters-expectations.json"), "geometry")));
    }

    [Theory]
    [InlineData("true")] [InlineData("on")] [InlineData(null)]
    public async Task EquivalentNativeFlagsAndRedirectedLivePartsKeepTheSameIntent(string? flag)
    {
        using var output = Copy(fixture.Output);
        NativeDocumentMutation.Redirect(output, "settings.xml", "live-settings.xml", "settings");
        NativeDocumentMutation.Redirect(output, "document.xml", "live-document.xml", "officeDocument");
        Change(output, "word/live-settings.xml", xml => xml.Descendants(W + "mirrorMargins").Single().SetAttributeValue(W + "val", flag));
        await Inspect(output.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry"));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MixedSelectedPoliciesRequireLossPermissionAndRetainTheFirstPolicy(bool firstMirrored)
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml =>
        {
            var layout = xml.Descendants(Style + "page-layout").Single();
            layout.SetAttributeValue(Style + "page-usage", firstMirrored ? "mirrored" : "all");
            var other = new XElement(layout); other.SetAttributeValue(Style + "name", "Other");
            other.SetAttributeValue(Style + "page-usage", firstMirrored ? "all" : "mirrored"); layout.AddAfterSelf(other);
            xml.Descendants(Style + "master-page").Single().AddAfterSelf(new XElement(Style + "master-page", new XAttribute(Style + "name", "Other"), new XAttribute(Style + "page-layout-name", "Other")));
        });
        Change(input, "content.xml", xml => xml.Descendants(Style + "style").Single(n => (string?)n.Attribute(Style + "name") == "Next").SetAttributeValue(Style + "master-page-name", "Other"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("document-wide", error.Message, StringComparison.Ordinal);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("first selected policy", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await Inspect(output, path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { mirrorMargins = firstMirrored })));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Theory]
    [InlineData("unused-mirrored")] [InlineData("unused-ordinary")] [InlineData("no-selection")]
    public async Task UnselectedLayoutsCannotChooseTheDocumentPolicy(string variant)
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml =>
        {
            var layout = xml.Descendants(Style + "page-layout").Single();
            if (variant == "unused-mirrored") { layout.SetAttributeValue(Style + "page-usage", "all"); }
            var other = new XElement(layout); other.SetAttributeValue(Style + "name", "Unused");
            other.SetAttributeValue(Style + "page-usage", variant == "unused-mirrored" ? "mirrored" : "all"); layout.AddBeforeSelf(other);
        });
        if (variant == "no-selection")
        { Change(input, "content.xml", xml => xml.Descendants(Style + "style").Attributes(Style + "master-page-name").Remove()); }
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, path => Assert.Empty(DocumentSettingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new { mirrorMargins = variant == "unused-ordinary" }))));
    }

    [Theory]
    [InlineData("left")] [InlineData("right")]
    public async Task SideOnlyPagesKeepTheirExplicitLossDiagnostic(string usage)
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml => xml.Descendants(Style + "page-layout").Single().SetAttributeValue(Style + "page-usage", usage));
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
    }

    [Theory]
    [InlineData("")] [InlineData("mirror")] [InlineData("ALL")]
    public async Task InvalidKnownPageUsageFailsUnderBothPolicies(string usage)
    {
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml => xml.Descendants(Style + "page-layout").Single().SetAttributeValue(Style + "page-usage", usage));
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        }
    }

    [Fact]
    public async Task AllSelectedMastersCanUseMirroringWithDistinctMarginsAndColumnRegions()
    {
        var source = await FeatureFixtureSource.CreateAsync("page-gutters.odt.xml");
        using var input = Copy(source.Input);
        Change(input, "styles.xml", xml =>
        {
            foreach (var layout in xml.Descendants(Style + "page-layout")) { layout.SetAttributeValue(Style + "page-usage", "mirrored"); }
        });
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, path =>
        {
            Assert.Equal(3, DocumentSections.Read(path).Count);
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { mirrorMargins = true })));
            Assert.Empty(ContentExpectations.Check(path, Path.Combine(AppContext.BaseDirectory, "fixtures/features/page-gutters-expectations.json"), "content"));
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MirroredTopGuttersNeedLossPermissionAndRetainPhysicalMarginsWithoutContradictorySettings(bool zero)
    {
        using var input = Copy(fixture.Input);
        if (zero)
        {
            Change(input, "styles.xml", xml => xml.Descendants(Style + "page-layout-properties").Single().SetAttributeValue(Style + "margin-gutter", "0pt"));
        }
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"GutterAtTop\" c:type=\"boolean\">true</c:config-item><c:config-item c:name=\"LoadReadonly\" c:type=\"boolean\">true</c:config-item></c:config-item-set>");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("top-gutter policy", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await Inspect(output, path =>
        {
            Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { mirrorMargins = true, gutterAtTop = false, readOnlyRecommended = true })));
            Assert.Empty(PageGutterExpectations.Check(path, JsonSerializer.SerializeToElement(new[]
            { new { width = 0, edge = "left", left = 1800, right = 1080, top = 1440, bottom = 1440, mirrored = true, evenLeft = 1080, evenRight = 1800 } })));
            using var zip = ZipFile.OpenRead(path);
            Assert.Empty(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(W + "gutterAtTop"));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task ExplicitFalseTopGutterPolicyUsesTheSameMirroredBytesWithoutAForbiddenNativeFlag()
    {
        using var input = Copy(fixture.Input);
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"GutterAtTop\" c:type=\"boolean\">false</c:config-item></c:config-item-set>");
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task TableMasterSelectionUsesTheSamePolicyWhileCellAssignmentsStayInactive()
    {
        using var input = TextDocumentConversionTests.Package("<table:table table:style-name=\"BookTable\"><table:table-column/><table:table-row><table:table-cell><text:p text:style-name=\"Cell\">Table body.</text:p></table:table-cell></table:table-row></table:table>",
            "<style:style style:name=\"BookTable\" style:family=\"table\" style:master-page-name=\"Book\"/><style:style style:name=\"Cell\" style:family=\"paragraph\" style:master-page-name=\"Ordinary\"/>",
            "<office:automatic-styles><style:page-layout style:name=\"M\" style:page-usage=\"mirrored\"/><style:page-layout style:name=\"O\"/></office:automatic-styles><office:master-styles><style:master-page style:name=\"Book\" style:page-layout-name=\"M\"/><style:master-page style:name=\"Ordinary\" style:page-layout-name=\"O\"/></office:master-styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { mirrorMargins = true }))));
    }

    [Fact]
    public async Task MirroringDoesNotAddAnInputPassAndCancellationRefundsItsExistingOwners()
    {
        using var input = new ZipPartReadStream(fixture.Input, "content.xml");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        await TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(3, input.PartReads);
        Assert.Equal(fixture.Output, output.ToArray());
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static Task Inspect(byte[] output, Action<string> inspect) => DocumentOutputAssertions.Inspect(output, inspect);
    private static MemoryStream Copy(byte[] bytes) { var stream = new MemoryStream(); stream.Write(bytes); stream.Position = 0; return stream; }
    private static void Change(MemoryStream stream, string part, Action<XDocument> change)
    {
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, part); change(xml);
            zip.GetEntry(part)?.Delete(); using var target = zip.CreateEntry(part).Open(); xml.Save(target);
        }
        stream.Position = 0;
    }
}

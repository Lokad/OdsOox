using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PageBreakGuideFixture() : SemanticFeatureFixture("page-break-guides.ods.xml", "features/page-break-guides-expectations.json", ["guides", "guides-later", "breaks", "content", "later"]);

public sealed class PageBreakGuideIntentTests(PageBreakGuideFixture fixture) : IClassFixture<PageBreakGuideFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("shown")] [InlineData("default")] [InlineData("later")] [InlineData("live-sheet")]
    public Task GuideChangesAreIndependentOfManualBreaksOriginalCellsAndPrintGeometry(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        var part = mutation == "later" ? "xl/worksheets/sheet2.xml" : "xl/worksheets/sheet1.xml";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, part); var before = new XElement(xml.Root ?? throw new InvalidDataException());
            var properties = xml.Root?.Element(S + "sheetPr")?.Element(S + "pageSetUpPr") ?? throw new InvalidDataException();
            if (mutation == "default") { properties.Attribute("autoPageBreaks")?.Remove(); }
            else { properties.SetAttributeValue("autoPageBreaks", "true"); }
            var rest = new XElement(xml.Root ?? throw new InvalidDataException());
            before.Element(S + "sheetPr")?.Element(S + "pageSetUpPr")?.Attribute("autoPageBreaks")?.Remove(); rest.Element(S + "sheetPr")?.Element(S + "pageSetUpPr")?.Attribute("autoPageBreaks")?.Remove();
            Assert.True(XNode.DeepEquals(before, rest));
            if (mutation == "live-sheet") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/active.xml", "worksheet", xml); }
            else { Write(zip, part, xml); }
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "breaks", "content", "later", mutation == "later" ? "guides" : "guides-later" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
        Assert.Contains("Page-break guide visibility differs.", ContentExpectations.Check(path, expected, mutation == "later" ? "guides-later" : "guides"));
    });

    [Theory]
    [InlineData("cell")] [InlineData("manual-break")]
    public Task CellAndManualBoundaryChangesLeaveBothGuidePoliciesIntact(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            if (mutation == "cell") { xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B1").Element(S + "v")?.SetValue("0"); }
            else { xml.Descendants(S + "rowBreaks").Elements(S + "brk").Single().SetAttributeValue("id", "30"); }
            Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "guides", "guides-later", "later", mutation == "cell" ? "breaks" : "content" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
        Assert.NotEmpty(ContentExpectations.Check(path, expected, mutation == "cell" ? "content" : "breaks"));
    });

    [Fact]
    public Task EquivalentBooleanAndLiveWorksheetBindingsRemainValid() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            xml.Descendants(S + "pageSetUpPr").Single().SetAttributeValue("autoPageBreaks", "false");
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/active.xml", "worksheet", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); foreach (var intent in new[] { "guides", "guides-later", "breaks", "content", "later" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    [Fact]
    public Task NativeDefaultPermissionEqualsAnExplicitEnabledPolicy() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part); xml.Descendants(S + "pageSetUpPr").Single().Attribute("autoPageBreaks")?.Remove(); Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(PageBreakExpectations.CheckGuides(path, JsonSerializer.SerializeToElement(new { sheet = "Printed", pageBreakGuides = true })));
        foreach (var intent in new[] { "breaks", "content", "later" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsTheSharedSettingsAndSheetOwners()
    {
        var source = await FeatureFixtureSource.CreateAsync("page-break-guides.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

public sealed class PageBreakGuideConversionTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("true", "1")] [InlineData("1", "1")] [InlineData("false", "0")] [InlineData("0", "0")]
    [InlineData(" &#x9;false&#xA; ", "0")]
    public async Task ExplicitGuidePoliciesDoNotCreatePrintLayoutsViewsOrScaling(string value, string native)
    {
        using var input = Source(value, "boolean", "", ""); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetPrintTests.Sheet(zip); Assert.Equal(native, (string?)sheet.Descendants(S + "pageSetUpPr").Single().Attribute("autoPageBreaks"));
        Assert.Empty(sheet.Descendants(S + "pageSetup")); Assert.Empty(sheet.Descendants(S + "sheetViews")); Assert.Null(sheet.Descendants(S + "pageSetUpPr").Single().Attribute("fitToPage"));
        Assert.Empty(SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "bookViews")); Assert.Equal("data", sheet.Descendants(S + "t").Single().Value);
    }

    [Fact]
    public async Task AnAbsentDeclarationRetainsAllExistingNativeBytes()
    {
        using var absent = Source(null, "boolean", "", "");
        using var plain = SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Grid\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p>data</text:p></table:table-cell></table:table-row></table:table>");
        using var a = await SpreadsheetFormulaTests.Convert(absent); using var b = await SpreadsheetFormulaTests.Convert(plain); Assert.Equal(a.ToArray(), b.ToArray());
    }

    [Fact]
    public async Task ABlankWorksheetRetainsItsPolicyWithoutManufacturingCells()
    {
        using var input = Source("false", "boolean", "", "");
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            const string part = "content.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part); XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var cell = xml.Descendants(table + "table-cell").Single(); cell.RemoveAttributes(); cell.RemoveNodes(); zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
        }
        input.Position = 0; using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var package = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = SpreadsheetPrintTests.Sheet(package);
        Assert.Empty(sheet.Descendants(S + "c")); Assert.Equal("0", (string?)sheet.Descendants(S + "pageSetUpPr").Single().Attribute("autoPageBreaks")); Assert.Empty(sheet.Descendants(S + "sheetViews"));
    }

    [Theory]
    [InlineData("true")] [InlineData("false")]
    public async Task AStoredGuidePolicyCoexistsWithExistingFitLimits(string value)
    {
        using var input = SpreadsheetViewTests.Input(Settings(value, "boolean", "", ""), 1,
            SpreadsheetPrintTests.Definitions(SpreadsheetPrintTests.Letter + " style:scale-to-X=\"1\" style:scale-to-Y=\"2\""));
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var package = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = SpreadsheetPrintTests.Sheet(package);
        var settings = sheet.Descendants(S + "pageSetUpPr").Single(); Assert.Equal(value == "true" ? "1" : "0", (string?)settings.Attribute("autoPageBreaks")); Assert.Equal("1", (string?)settings.Attribute("fitToPage"));
        Assert.Equal("1", (string?)sheet.Element(S + "pageSetup")?.Attribute("fitToWidth")); Assert.Equal("2", (string?)sheet.Element(S + "pageSetup")?.Attribute("fitToHeight"));
    }

    [Theory]
    [InlineData("yes", "boolean")] [InlineData("", "boolean")] [InlineData("TRUE", "boolean")]
    [InlineData("\u00a0false\u00a0", "boolean")] [InlineData("false", "string")] [InlineData("0", "int")]
    [InlineData("<c:config-item c:name=\"nested\" c:type=\"boolean\">true</c:config-item>", "boolean")]
    public async Task InvalidKnownFlagsAndScalarStructuresFailBothLossPolicies(string value, string type)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(value, type, "", ""); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("settings.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task DuplicateKnownDeclarationsFailBothPolicies()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("true", "boolean", "<c:config-item c:name=\"ShowPageBreaks\" c:type=\"boolean\">false</c:config-item>", ""); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None)); Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public async Task GuideVisibilityAndPreviewModeRemainIndependent(bool guides, bool preview)
    {
        var views = "<c:config-item-set c:name=\"v:view-settings\"><c:config-item-map-indexed c:name=\"Views\"><c:config-item-map-entry><c:config-item c:name=\"ShowPageBreakPreview\" c:type=\"boolean\">" + (preview ? "true" : "false") + "</c:config-item></c:config-item-map-entry></c:config-item-map-indexed></c:config-item-set>";
        using var input = Source(guides ? "true" : "false", "boolean", "", views); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetPrintTests.Sheet(zip); Assert.Equal(guides ? "1" : "0", (string?)sheet.Descendants(S + "pageSetUpPr").Single().Attribute("autoPageBreaks"));
        Assert.Equal(preview ? "pageBreakPreview" : "normal", (string?)sheet.Descendants(S + "sheetView").Single().Attribute("view"));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ViewScopedGuideDeclarationsKeepTheirDiagnosedOmission(bool table)
    {
        var item = SpreadsheetViewTests.Item("ShowPageBreaks", "boolean", "false");
        using var input = SpreadsheetViewTests.Input(SpreadsheetViewTests.Settings(SpreadsheetViewTests.View(table ? "" : item, table ? item : "")), 1);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Source(string? value, string type, string extra, string registries)
        => SpreadsheetViewTests.Input(Settings(value, type, extra, registries), 1);

    private static string Settings(string? value, string type, string extra, string registries)
    {
        var item = value is null ? "" : "<c:config-item c:name=\"ShowPageBreaks\" c:type=\"" + type + "\">" + value + "</c:config-item>";
        return "<o:document-settings xmlns:o=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:c=\"urn:oasis:names:tc:opendocument:xmlns:config:1.0\" xmlns:v=\"http://openoffice.org/2004/office\" o:version=\"1.3\"><o:settings><c:config-item-set c:name=\"v:configuration-settings\">" + item + extra + "</c:config-item-set>" + registries + "</o:settings></o:document-settings>";
    }
}

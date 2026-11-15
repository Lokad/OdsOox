using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SpreadsheetViewTests;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetCodeNameTests
{
    [Theory]
    [InlineData("A")]
    [InlineData("Code_9")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZabcde")]
    [InlineData("Code_x0041_")]
    [InlineData("État")]
    [InlineData("表Code")]
    public async Task NativeCodeNamesPreserveExactStringValuesIndependentlyOfVisibleNames(string codeName)
    {
        using var input = Source(Map(Entry("Grid", Item("CodeName", "string", codeName)) + Entry("*doc*", Item("CodeName", "string", "ThisBook"))));
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(codeName, (string?)Read(zip).Root?.Element(S + "sheetPr")?.Attribute("codeName"));
        var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
        Assert.Equal("ThisBook", (string?)workbook.Root?.Element(S + "workbookPr")?.Attribute("codeName"));
        Assert.Equal("Grid", (string?)workbook.Descendants(S + "sheet").Single().Attribute("name")); CheckCells(zip);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<c:config-item-map-entry c:name=\"Grid\"/>")]
    [InlineData("<c:config-item-map-entry c:name=\"Grid\"><c:config-item c:name=\"CodeName\" c:type=\"string\"/></c:config-item-map-entry>")]
    public async Task EmptyCodeIdentitiesDoNotInventNamesOrChangeUnrelatedOutput(string entries)
    {
        using var baseline = Source(""); using var input = Source(Map(entries));
        using var left = await SpreadsheetFormulaTests.Convert(baseline); using var right = await SpreadsheetFormulaTests.Convert(input);
        Assert.Equal(left.ToArray(), right.ToArray());
    }

    [Theory]
    [InlineData("1Code")]
    [InlineData("_Code")]
    [InlineData("Code Name")]
    [InlineData("Code-Name")]
    [InlineData("Code&#xA;")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef")]
    public async Task UnrepresentableIdentifiersRequireLossAndRetainOriginalCellState(string codeName)
    {
        using var input = Source(Map(Entry("Grid", Item("CodeName", "string", codeName)) + Entry("*doc*", Item("CodeName", "string", "ThisBook"))));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics); Assert.Contains("without renaming", warning.Message, StringComparison.Ordinal);
        Assert.Equal("Grid", warning.Sheet); Assert.Equal("settings.xml", warning.Part); Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(Read(zip).Root?.Element(S + "sheetPr")?.Attribute("codeName"));
        Assert.Equal("ThisBook", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Root?.Element(S + "workbookPr")?.Attribute("codeName")); CheckCells(zip);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CollidingCodeNamesAreOmittedTogetherRegardlessOfEntryOrder(bool reverse)
    {
        var entries = new[] { Entry("Grid", Item("CodeName", "string", "SameCode")), Entry("*doc*", Item("CodeName", "string", "samecode")) };
        using var input = Source(Map(string.Concat(reverse ? entries.Reverse() : entries)));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("Colliding", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(Read(zip).Root?.Element(S + "sheetPr")?.Attribute("codeName"));
        Assert.Null(SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Root?.Element(S + "workbookPr")?.Attribute("codeName")); CheckCells(zip);
    }

    [Theory]
    [InlineData("entry")]
    [InlineData("property")]
    [InlineData("map")]
    [InlineData("type")]
    [InlineData("nested")]
    [InlineData("scope")]
    [InlineData("missing-sheet")]
    public async Task MalformedOrUnboundScriptSettingsFailUnderBothPolicies(string mutation)
    {
        var property = Item("CodeName", "string", "DataCode"); var entry = Entry("Grid", property);
        var map = Map(mutation switch
        {
            "entry" => entry + entry,
            "property" => Entry("Grid", property + property),
            "type" => Entry("Grid", Item("CodeName", "int", "123")),
            "nested" => Entry("Grid", Item("CodeName", "string", "<c:config-item/>")),
            "scope" => Entry("", property),
            "missing-sheet" => Entry("Unknown", property),
            _ => entry
        });
        if (mutation == "map") { map += map; }
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(map); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("settings.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task UnknownScriptPropertiesNeedLossButDoNotHideLaterCodeNames()
    {
        using var input = Source(Map(Entry("Grid", Item("Unknown", "string", "Omitted") + Item("CodeName", "string", "DataCode"))));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal("DataCode", (string?)Read(zip).Root?.Element(S + "sheetPr")?.Attribute("codeName")); CheckCells(zip);
    }

    [Fact]
    public async Task CodeNamesDoNotIntroducePageSetupOrViewPolicies()
    {
        var settings = "<o:document-settings xmlns:o=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:c=\"urn:oasis:names:tc:opendocument:xmlns:config:1.0\" xmlns:v=\"http://openoffice.org/2004/office\" o:version=\"1.3\"><o:settings><c:config-item-set c:name=\"v:configuration-settings\">"
            + Map(Entry("Grid", Item("CodeName", "string", "DataCode"))) + "</c:config-item-set></o:settings></o:document-settings>";
        using var input = Input(settings, 1); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = Read(zip);
        var properties = Assert.Single(sheet.Root?.Elements(S + "sheetPr") ?? []);
        Assert.Equal("DataCode", (string?)properties.Attribute("codeName")); Assert.Empty(properties.Elements());
        Assert.Null(sheet.Root?.Element(S + "sheetViews")); Assert.Null(sheet.Root?.Element(S + "pageSetup"));
        Assert.Equal("data", sheet.Descendants(S + "t").Single().Value);
    }

    [Fact]
    public async Task CodeNameFilterAndPageSetupShareOneWorksheetPropertiesElement()
    {
        using var input = Source(Map(Entry("Grid", Item("CodeName", "string", "DataCode"))));
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            XNamespace t = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var content = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
            content.Descendants(t + "table").Single().Parent?.Add(new XElement(t + "database-ranges",
                new XElement(t + "database-range", new XAttribute(t + "name", "Data"), new XAttribute(t + "target-range-address", "Grid.A1:B1"),
                    new XElement(t + "filter", new XElement(t + "filter-condition", new XAttribute(t + "field-number", "0"),
                        new XAttribute(t + "operator", "="), new XAttribute(t + "data-type", "number"), new XAttribute(t + "value", "7"))))));
            zip.GetEntry("content.xml")?.Delete(); using var stream = zip.CreateEntry("content.xml").Open(); content.Save(stream);
        }
        input.Position = 0; using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var target = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = Read(target);
        var properties = Assert.Single(sheet.Root?.Elements(S + "sheetPr") ?? []);
        Assert.Equal("DataCode", (string?)properties.Attribute("codeName")); Assert.Equal("1", (string?)properties.Attribute("filterMode"));
        Assert.NotNull(properties.Element(S + "pageSetUpPr")); Assert.Equal("A1:B1", (string?)sheet.Root?.Element(S + "autoFilter")?.Attribute("ref")); CheckCells(target);
    }

    [Fact]
    public async Task CodeIdentityAdmissionAndCancellationRefundTheBorrowedRoot()
    {
        var source = await FeatureFixtureSource.CreateAsync("code-names.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    private static string Map(string entries) => "<c:config-item-map-named c:name=\"ScriptConfiguration\">" + entries + "</c:config-item-map-named>";
    private static string Entry(string name, string properties) => "<c:config-item-map-entry c:name=\"" + name + "\">" + properties + "</c:config-item-map-entry>";
    private static MemoryStream Source(string map) => SpreadsheetConfigurationTests.Source("<c:config-item-set c:name=\"v:configuration-settings\">" + map + "</c:config-item-set>", true);
    private static void CheckCells(ZipArchive zip)
    {
        var cells = Read(zip).Descendants(S + "c").ToArray(); Assert.Equal("7", cells[0].Element(S + "v")?.Value);
        Assert.Equal("A1*2", cells[1].Element(S + "f")?.Value); Assert.Equal("99", cells[1].Element(S + "v")?.Value);
    }
}

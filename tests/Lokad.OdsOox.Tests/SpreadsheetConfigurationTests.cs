using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SpreadsheetViewTests;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetConfigurationTests
{
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/configuration-expectations.json");
    [Fact]
    public async Task AuthoredConfigurationMatchesTheIndependentNativeIntent()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("configuration.ods.xml");
        await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "configuration")));
    }

    [Theory]
    [InlineData("mode")]
    [InlineData("load")]
    [InlineData("force")]
    [InlineData("save")]
    [InlineData("missing")]
    [InlineData("cache")]
    [InlineData("grid")]
    [InlineData("tabs")]
    [InlineData("live-workbook")]
    [InlineData("equivalent-workbook")]
    public async Task IndependentIntentFollowsTheLivePolicyAndDetectsSchemaValidChanges(string mutation)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("configuration.ods.xml");
        using var bytes = new MemoryStream();
        bytes.Write(fixture.Output);
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var properties = workbook.Root?.Element(S + "calcPr") ?? throw new InvalidDataException();
            if (mutation == "missing") { properties.Remove(); }
            else if (mutation is "mode" or "live-workbook") { properties.SetAttributeValue("calcMode", "auto"); }
            else if (mutation is "load" or "force" or "save") { properties.SetAttributeValue(mutation == "load" ? "fullCalcOnLoad" : mutation == "force" ? "forceFullCalc" : "calcOnSave", "1"); }
            else if (mutation == "tabs") { workbook.Descendants(S + "workbookView").Single().SetAttributeValue("showSheetTabs", "1"); }
            else if (mutation is "cache" or "grid")
            {
                var sheet = SpreadsheetPrintTests.Sheet(zip);
                if (mutation == "grid") { sheet.Descendants(S + "sheetView").Single().SetAttributeValue("showGridLines", "1"); }
                else { sheet.Descendants(S + "c").Single(cell => (string?)cell.Attribute("r") == "B1").Element(S + "v")?.SetValue("14"); }
                Write("xl/worksheets/sheet1.xml", new XDocument(sheet));
            }
            if (mutation is "live-workbook" or "equivalent-workbook")
            {
                NativeDocumentMutation.RedirectRelatedPart(zip, "", "xl/workbook.xml", "xl/alternate.xml", "officeDocument", workbook);
            }
            else { Write("xl/workbook.xml", workbook); }
            void Write(string part, XDocument xml)
            {
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                xml.Save(stream);
            }
        }
        await Inspect(bytes.ToArray(), path =>
        {
            var differences = ContentExpectations.CheckNative(path, Expectations, "configuration");
            if (mutation == "equivalent-workbook") { Assert.Empty(differences); }
            else { Assert.NotEmpty(differences); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CalculationModeRetainsTheFormulaAndItsDeliberatelyStaleCache(bool automatic)
    {
        using var input = Source(Configuration(Item("AutoCalculate", "boolean", automatic ? "true" : "false")), true);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
        var calculation = workbook.Root?.Element(S + "calcPr");
        Assert.Equal(automatic ? "auto" : "manual", (string?)calculation?.Attribute("calcMode"));
        Assert.Equal(automatic ? "1" : "0", (string?)calculation?.Attribute("fullCalcOnLoad"));
        Assert.Equal(automatic ? "1" : "0", (string?)calculation?.Attribute("forceFullCalc"));
        Assert.Equal(automatic ? null : "0", (string?)calculation?.Attribute("calcOnSave"));
        Assert.Null(workbook.Root?.Element(S + "bookViews"));
        var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").ToArray();
        Assert.Equal("7", cells[0].Element(S + "v")?.Value);
        Assert.Equal("A1*2", cells[1].Element(S + "f")?.Value);
        Assert.Equal("99", cells[1].Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheCalculationPolicySurvivesWithoutAnyCurrentFormulaCells(bool automatic)
    {
        using var input = SpreadsheetViewTests.Input(Settings("").Replace("<c:config-item-set c:name=\"v:view-settings\"><c:config-item-map-indexed c:name=\"Views\"></c:config-item-map-indexed></c:config-item-set>",
            Configuration(Item("AutoCalculate", "boolean", automatic ? "true" : "false")), StringComparison.Ordinal), 1);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(automatic ? "auto" : "manual", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "calcPr").Single().Attribute("calcMode"));
        Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
    }

    [Theory]
    [InlineData("ShowGrid", "showGridLines")]
    [InlineData("ShowZeroValues", "showZeros")]
    [InlineData("HasColumnRowHeaders", "showRowColHeaders")]
    [InlineData("HasSheetTabs", "showSheetTabs")]
    [InlineData("IsOutlineSymbolsSet", "showOutlineSymbols")]
    public async Task ADocumentDefaultCreatesOneNativeViewAndChangesOnlyItsOwnDisplayFlag(string name, string attribute)
    {
        using var input = Source(Configuration(Item(name, "boolean", "false")), name != "ShowZeroValues");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var window = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "workbookView").Single();
        var view = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "sheetView").Single();
        Assert.Equal("0", (string?)view.Attribute("workbookViewId"));
        foreach (var current in new[] { "showGridLines", "showZeros", "showRowColHeaders", "showOutlineSymbols" })
        {
            Assert.Equal(current == attribute ? "0" : "1", (string?)view.Attribute(current));
        }
        Assert.Equal(attribute == "showSheetTabs" ? "0" : "1", (string?)window.Attribute("showSheetTabs"));
        Assert.Equal("99", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Last().Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExplicitViewsOverrideDocumentDefaultsIndependentlyOfSettingsOrder(bool configurationFirst)
    {
        var flags = Item("ShowGrid", "boolean", "false") + Item("HasColumnRowHeaders", "boolean", "false")
            + Item("HasSheetTabs", "boolean", "false") + Item("IsOutlineSymbolsSet", "boolean", "false");
        var local = flags.Replace(">false<", ">true<", StringComparison.Ordinal);
        var first = View(local, "");
        var second = View("", "");
        var views = Views(first + second);
        var configuration = Configuration(flags);
        using var input = Source(configurationFirst ? configuration + views : views + configuration, true);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(new[] { "1", "0" }, SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "workbookView").Select(view => (string?)view.Attribute("showSheetTabs")));
        var native = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "sheetView").ToArray();
        Assert.Equal(2, native.Length);
        foreach (var attribute in new[] { "showGridLines", "showRowColHeaders", "showOutlineSymbols" })
        {
            Assert.Equal(new[] { "1", "0" }, native.Select(view => (string?)view.Attribute(attribute)));
        }
    }

    [Fact]
    public async Task GridVisibilityCombinesTheInheritedWindowPolicyWithTheSheetFlag()
    {
        var view = Views(View("", Item("ShowGrid", "boolean", "false")));
        using var input = Source(Configuration(Item("ShowGrid", "boolean", "true")) + view, true);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("0", (string?)SpreadsheetPrintTests.Sheet(zip).Descendants(S + "sheetView").Single().Attribute("showGridLines"));
    }

    [Fact]
    public async Task UnmappedConfigurationNamesEachOmissionWithoutHidingLaterMappedSettings()
    {
        var configuration = Configuration(Item("UnknownA", "boolean", "true") + Item("AutoCalculate", "boolean", "false") + Item("UnknownB", "int", "9"));
        using var input = Source(configuration, true);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(2, sink.Diagnostics.Count);
        foreach (var (warning, name) in sink.Diagnostics.Zip(new[] { "UnknownA", "UnknownB" }))
        {
            Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
            Assert.Equal("settings.xml", warning.Part);
            Assert.Contains("config:name \"" + name + "\"", warning.Message, StringComparison.Ordinal);
        }
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("manual", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "calcPr").Single().Attribute("calcMode"));
    }

    [Theory]
    [InlineData("EmbedFonts", " false ", false)]
    [InlineData("IsDocumentShared", "0", false)]
    [InlineData("EmbedFonts", "1", true)]
    [InlineData("IsDocumentShared", "true", true)]
    [InlineData("EmbedOnlyUsedFonts", " 0 ", false)]
    [InlineData("EmbedLatinScriptFonts", "true", false)]
    [InlineData("EmbedAsianScriptFonts", " 1 ", false)]
    [InlineData("EmbedComplexScriptFonts", "true", false)]
    [InlineData("EmbedOnlyUsedFonts", "true", true)]
    [InlineData("EmbedLatinScriptFonts", "false", true)]
    [InlineData("EmbedAsianScriptFonts", " 0 ", true)]
    [InlineData("EmbedComplexScriptFonts", "false", true)]
    public async Task SaveAndSharingFlagsUseNativeDefaultsOrDiagnoseAnActivePolicy(string name, string value, bool active)
    {
        using var baseline = Source(Configuration(Item("AutoCalculate", "boolean", "false")), true);
        using var input = Source(Configuration(Item(name, "boolean", value) + Item("AutoCalculate", "boolean", "false")), true);
        using var expected = await SpreadsheetFormulaTests.Convert(baseline);
        if (!active)
        {
            using var actual = await SpreadsheetFormulaTests.Convert(input);
            Assert.Equal(expected.ToArray(), actual.ToArray());
            return;
        }

        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input,
            output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        var authored = value.Trim() is "0" or "false" ? "false" : "true";
        Assert.Contains(name + "=" + authored, error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);

        input.Position = 0;
        using var lossy = new MemoryStream(); var warnings = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, warnings, CancellationToken.None);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(warnings.Diagnostics).Message);
        Assert.Equal(expected.ToArray(), lossy.ToArray());
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("<c:config-item c:name=\"AutoCalculate\" c:type=\"int\">1</c:config-item>")]
    [InlineData("<c:config-item c:name=\"AutoCalculate\" c:type=\"boolean\">maybe</c:config-item>")]
    [InlineData("<c:config-item c:name=\"ShowGrid\" c:type=\"boolean\"><c:config-item/></c:config-item>")]
    [InlineData("<c:config-item c:name=\"ShowGrid\" c:type=\"boolean\">true</c:config-item><c:config-item c:name=\"ShowGrid\" c:type=\"boolean\">false</c:config-item>")]
    [InlineData("<c:config-item c:name=\"EmbedFonts\" c:type=\"int\">0</c:config-item>")]
    [InlineData("<c:config-item c:name=\"IsDocumentShared\" c:type=\"int\">0</c:config-item>")]
    [InlineData("<c:config-item c:name=\"EmbedFonts\" c:type=\"boolean\">off</c:config-item>")]
    [InlineData("<c:config-item c:name=\"IsDocumentShared\" c:type=\"boolean\">off</c:config-item>")]
    [InlineData("<c:config-item c:name=\"EmbedAsianScriptFonts\" c:type=\"int\">1</c:config-item>")]
    [InlineData("<c:config-item c:name=\"EmbedOnlyUsedFonts\" c:type=\"boolean\">off</c:config-item>")]
    [InlineData("<c:config-item c:name=\"EmbedComplexScriptFonts\" c:type=\"boolean\">true</c:config-item><c:config-item c:name=\"EmbedComplexScriptFonts\" c:type=\"boolean\">false</c:config-item>")]
    [InlineData("<c:config-item c:name=\"EmbedFonts\" c:type=\"boolean\">false</c:config-item><c:config-item c:name=\"EmbedFonts\" c:type=\"boolean\">false</c:config-item>")]
    [InlineData("<c:config-item c:name=\"IsDocumentShared\" c:type=\"boolean\">false</c:config-item><c:config-item c:name=\"IsDocumentShared\" c:type=\"boolean\">false</c:config-item>")]
    public async Task MappedConfigurationRequiresTypedUniqueScalarValuesEvenWithLossPermission(string properties)
    {
        using var input = Source(Configuration(properties), true);
        await Invalid(input);
    }

    [Fact]
    public async Task DuplicateConfigurationSetsAreInvalidEvenWhenBothAreEmpty()
    {
        using var input = Source(Configuration("") + Configuration(""), true);
        await Invalid(input);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfigurationSetNamesResolveTheExpandedQName(bool unprefixed)
    {
        var configuration = Configuration(Item("AutoCalculate", "boolean", " 0 "));
        configuration = unprefixed ? configuration.Replace("c:name=\"v:configuration-settings\"", "xmlns=\"http://openoffice.org/2004/office\" c:name=\"configuration-settings\"", StringComparison.Ordinal)
            : configuration.Replace("c:name=\"v:configuration-settings\"", "c:name=\"  v:configuration-settings  \"", StringComparison.Ordinal);
        using var input = Source(configuration, true);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("manual", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "calcPr").Single().Attribute("calcMode"));
    }

    [Fact]
    public async Task AForeignConfigurationSetNeverAcquiresCalcSemanticsFromItsLocalName()
    {
        var configuration = Configuration(Item("AutoCalculate", "boolean", "false")).Replace("v:configuration-settings", "other:configuration-settings", StringComparison.Ordinal)
            .Replace("<c:config-item-set", "<c:config-item-set xmlns:other=\"urn:foreign\"", StringComparison.Ordinal);
        using var input = Source(configuration, true);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task ConfigurationAdmissionRefusalAndCancellationRefundTheSameBorrowedRoot()
    {
        using var input = Source(Configuration(Item("AutoCalculate", "boolean", "false") + Item("ShowGrid", "boolean", "false")), true);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    internal static string Configuration(string properties) => "<c:config-item-set c:name=\"v:configuration-settings\">" + properties + "</c:config-item-set>";
    private static string Views(string views) => "<c:config-item-set c:name=\"v:view-settings\"><c:config-item-map-indexed c:name=\"Views\">" + views + "</c:config-item-map-indexed></c:config-item-set>";

    internal static MemoryStream Source(string groups, bool printZeros)
    {
        var styles = SpreadsheetPrintTests.Definitions(SpreadsheetPrintTests.Letter + " style:print=\"objects charts drawings" + (printZeros ? " zero-values" : "") + "\"");
        var input = SpreadsheetViewTests.Input(Settings(""), 1, styles);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
            XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var content = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
            var sheet = content.Descendants(table + "table").Single();
            sheet.SetAttributeValue(table + "style-name", "Base");
            sheet.Element(table + "table-column")?.SetAttributeValue(table + "number-columns-repeated", "2");
            sheet.Element(table + "table-row")?.ReplaceWith(new XElement(table + "table-row",
                new XElement(table + "table-cell", new XAttribute(office + "value-type", "float"), new XAttribute(office + "value", "7")),
                new XElement(table + "table-cell", new XAttribute(XNamespace.Xmlns + "of", "urn:oasis:names:tc:opendocument:xmlns:of:1.2"), new XAttribute(table + "formula", "of:=[.A1]*2"), new XAttribute(office + "value-type", "float"), new XAttribute(office + "value", "99"))));
            Write("content.xml", content);
            var settings = XDocument.Parse("<o:document-settings xmlns:o=\"" + office + "\" xmlns:c=\"urn:oasis:names:tc:opendocument:xmlns:config:1.0\" xmlns:v=\"http://openoffice.org/2004/office\" o:version=\"1.3\"><o:settings>" + groups + "</o:settings></o:document-settings>");
            Write("settings.xml", settings);
            void Write(string part, XDocument xml)
            {
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                xml.Save(stream);
            }
        }
        input.Position = 0;
        return input;
    }

    private static async Task Invalid(MemoryStream input)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Equal(0, budget.Current);
        Assert.True(input.CanRead && output.CanWrite);
    }

    private static async Task Inspect(byte[] bytes, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await File.WriteAllBytesAsync(path, bytes);
            Assert.Empty(TargetValidation.Validate(path));
            inspect(path);
        }
        finally { File.Delete(path); }
    }
}

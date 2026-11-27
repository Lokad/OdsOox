using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class WildcardMatchingFixture : IAsyncLifetime
{
    public byte[] Input { get; private set; } = [];
    public byte[] Output { get; private set; } = [];
    public async Task InitializeAsync() => (Input, Output) = await FeatureFixtureSource.CreateAsync("wildcard-matching.ods.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class SpreadsheetCalculationSettingsTests(WildcardMatchingFixture fixture) : IClassFixture<WildcardMatchingFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/wildcard-matching-expectations.json");

    [Fact]
    public Task MixedTypedOperandsAndStaleCachesAreIndependentOfWildcardCalculations() => SpreadsheetOutputAssertions.Inspect(fixture.Output, path =>
    {
        Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        Assert.Empty(ContentExpectations.Check(path, Expectations, "calculations"));
        Assert.Empty(ContentExpectations.Check(path, Expectations, "liveLookups"));
    });

    [Theory]
    [InlineData("anchor")]
    [InlineData("case")]
    [InlineData("logical")]
    [InlineData("blank")]
    [InlineData("unicode")]
    [InlineData("pattern")]
    public Task SchemaValidFormulaChangesFailCalculationWithOriginalCaches(string mutation) => Mutate((zip, sheet) =>
    {
        var address = mutation == "unicode" ? "C12" : mutation is "pattern" or "case" ? "C4" : mutation == "blank" ? "C1" : "C2";
        var formula = sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address).Element(S + "f") ?? throw new InvalidDataException();
        var before = formula.Value;
        formula.Value = mutation switch
        {
            "anchor" => before.Replace("\\A", "", StringComparison.Ordinal),
            "case" => before.Replace(",1)", ",0)", StringComparison.Ordinal),
            "logical" => before.Replace("IF(A1:A14,\"TRUE\",\"FALSE\")", "A1:A14*1", StringComparison.Ordinal),
            "blank" => before.Replace("NOT(ISBLANK(A1:A14))", "1", StringComparison.Ordinal),
            "unicode" => before.Replace("(?s:.)", "(?s:..)", StringComparison.Ordinal),
            _ => before.Replace("red", "blue", StringComparison.Ordinal)
        };
        Assert.NotEqual(before, formula.Value);
    }, "calculations", "content");

    [Fact]
    public Task AChangedCacheFailsContentAlone() => Mutate((zip, sheet) =>
        sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "C1").Element(S + "v")?.SetValue("13"), "content", "calculations");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EquivalentNativePredicatesRetainCalculationIntent(bool characterClasses)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.Output);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            foreach (var f in sheet.Descendants(S + "f"))
            {
                f.Value = characterClasses ? f.Value.Replace("\\Ared", "\\A[r][e][d]", StringComparison.Ordinal)
                    : f.Value.Replace("NOT(ISBLANK(A1:A14))", "(1-ISBLANK(A1:A14))", StringComparison.Ordinal);
            }
            Write(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        await SpreadsheetOutputAssertions.Inspect(stream.ToArray(), path =>
        { Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, Expectations, "calculations")); });
    }

    [Fact]
    public async Task LiveWorksheetBindingsCannotBeReplacedByTheUnusedCanonicalSheet()
    {
        using var stream = new MemoryStream(); stream.Write(fixture.Output);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var formula = sheet.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "C4").Element(S + "f") ?? throw new InvalidDataException();
            formula.Value = formula.Value.Replace("red", "blue", StringComparison.Ordinal);
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/live.xml", "worksheet", sheet);
        }
        await SpreadsheetOutputAssertions.Inspect(stream.ToArray(), path =>
        { Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "calculations")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    [Theory]
    [InlineData("length")]
    [InlineData("nesting")]
    public async Task WildcardExpansionRetainsNativeLengthAndNestingBounds(string bound)
    {
        var expression = "COUNTIF([.A1];\"" + (bound == "length" ? new string('*', 1500) : "*") + "\")";
        if (bound == "nesting") { expression = string.Concat(Enumerable.Repeat("SUM(", 60)) + expression + new string(')', 60); }
        using var input = Input("<table:calculation-settings table:use-regular-expressions=\"false\" table:use-wildcards=\"true\"/>", expression);
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public Task EveryAdmissionAndCancellationRefundsMatchingStorage()
        => ConversionAdmissionAssertions.SweepAsync(fixture.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WildcardLookupsRetainLiveHorizontalVerticalAndSingleCellDependencies(bool horizontal, bool single)
    {
        const string text = "<table:table-cell office:value-type=\"string\"><text:p>red</text:p></table:table-cell>";
        const string number = "<table:table-cell office:value-type=\"float\" office:value=\"7\"/>";
        var rows = horizontal ? "<table:table-row>" + text + (single ? "" : text) + "</table:table-row><table:table-row>" + number + (single ? "" : number) + "</table:table-row>"
            : "<table:table-row>" + text + number + "</table:table-row>" + (single ? "" : "<table:table-row>" + text + number + "</table:table-row>");
        var last = horizontal ? single ? "A2" : "B2" : single ? "B1" : "B2";
        var expression = (horizontal ? "HLOOKUP" : "VLOOKUP") + "(&quot;r*&quot;;[.A1:." + last + "];2;0)";
        using var input = SpreadsheetStyleTests.Package("", "", "<table:calculation-settings table:use-regular-expressions=\"false\" table:use-wildcards=\"true\"/>"
            + "<table:table table:name=\"Data\">" + rows + "<table:table-row><table:table-cell table:formula=\"of:=" + expression + "\" office:value-type=\"float\" office:value=\"999\"/></table:table-row></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        var area = new { sheet = "Data", bounds = new[] { 1, 1, horizontal ? 2 : single ? 1 : 2, horizontal && single ? 1 : 2 } };
        var key = new { sheet = "Data", bounds = new[] { 1, 1, horizontal || single ? 1 : 2, horizontal && !single ? 2 : 1 } };
        using var intent = JsonDocument.Parse("{\"sheet\":\"Data\"}");
        using var calculations = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            data = new[] { area },
            cases = new[] { new { cell = !horizontal && single ? "A2" : "A3", ranges = new[] { area, key }, type = "number", value = "7" } }
        }));
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Assert.Empty(ArrayCalculationExpectations.Check(path, intent.RootElement, calculations.RootElement)));
    }

    [Theory]
    [InlineData("literal", "red*", false)]
    [InlineData("wildcard", "red*", true)]
    [InlineData("wildcard", "literal~*mark", false)]
    [InlineData("wildcard", "literal~?mark", false)]
    [InlineData("wildcard", "literal~~mark", false)]
    [InlineData("wildcard", "r.*", true)]
    public async Task OnlyActiveWildcardOperatorsRequireRegexConsumers(string mode, string pattern, bool active)
    {
        var attributes = "table:use-regular-expressions=\"false\" table:use-wildcards=\"" + (mode == "wildcard" ? "true" : "false") + "\"";
        using var input = Input("<table:calculation-settings " + attributes + "/>", "COUNTIF([.A1];\"" + pattern + "\")");
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(active, Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(S + "f")?.Value.Contains("_xlfn.REGEXTEST", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("~q")]
    [InlineData("a~")]
    public async Task UnqualifiedWildcardEscapesKeepCachesWithExplicitLoss(string pattern)
    {
        using var input = Input("<table:calculation-settings table:use-regular-expressions=\"false\" table:use-wildcards=\"true\"/>", "COUNTIF([.A1];\"" + pattern + "\")");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(S + "f")); Assert.Equal("999", cell.Element(S + "v")?.Value); Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("")]
    [InlineData("table:use-regular-expressions=\"true\" table:use-wildcards=\"false\"")]
    [InlineData("table:use-regular-expressions=\" 1 \" table:use-wildcards=\"0\"")]
    [InlineData("table:use-regular-expressions=\"false\" table:use-wildcards=\"false\"")]
    [InlineData("table:use-regular-expressions=\"false\" table:use-wildcards=\"true\"")]
    [InlineData("table:case-sensitive=\" 1 \"")]
    [InlineData("table:case-sensitive=\"false\" table:precision-as-shown=\"false\" table:search-criteria-must-apply-to-whole-cell=\"true\" table:automatic-find-labels=\"false\" table:null-year=\"1950\"")]
    public async Task CompatiblePoliciesRetainMatchingWithoutDiagnostics(string attributes)
    {
        using var input = Input("<table:calculation-settings " + attributes + "/>", "COUNTIF([.A1];1)");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.NotNull(SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f"));
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("", "EXACT(\"x\",\"X\")")]
    [InlineData("<table:calculation-settings/>", "EXACT(\"x\",\"X\")")]
    [InlineData("<table:calculation-settings table:case-sensitive=\"true\"/>", "EXACT(\"x\",\"X\")")]
    [InlineData("<table:calculation-settings table:case-sensitive=\"false\"/>", "\"x\"=\"X\"")]
    public async Task TextEqualityFollowsTheCalculationFlag(string settings, string expected)
    {
        using var input = Input(settings, "\"x\"=\"X\"");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expected, SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f")?.Value);
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Fact]
    public async Task SharedCaseInsensitiveEqualityUsesNativeEquality()
    {
        using var input = Input("<table:calculation-settings table:case-sensitive=\"false\"/>",
            "AND([.A2]=[.B2];[.A3]<>[.B3])");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", formula.Attribute("t")?.Value);
        Assert.Contains("IF(ISTEXT(_xlpm.scl)*ISTEXT(_xlpm.scr),1-(_xlpm.scl=_xlpm.scr),_xlpm.sco)", formula.Value,
            StringComparison.Ordinal);
        Assert.Contains("AND(INDEX(_xlpm.sceq,1)=0,INDEX(_xlpm.sceq,2)<>0)", formula.Value, StringComparison.Ordinal);
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public async Task ComputedTextEqualityFollowsExplicitCaseSensitivity(string setting, bool exact)
    {
        using var input = Input($"<table:calculation-settings table:case-sensitive=\"{setting}\"/>", "([.A2]&\"\")<>\"X\"");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f"));
        Assert.Equal(exact, formula.Value.Contains("NOT(EXACT(", StringComparison.Ordinal));
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Fact]
    public async Task ExplicitTextOrderingReportsOnlyTheAffectedFormula()
    {
        using var input = Input("<table:calculation-settings table:case-sensitive=\"true\"/>",
            "IF(\"x\"=\"X\";[.A2]<\"X\";[.A3]>\"Y\")");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal("A1", warning.Cell);
        Assert.Contains("case-sensitive", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.StartsWith("IF(EXACT(\"x\",\"X\"),", SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f")?.Value, StringComparison.Ordinal);
        input.Position = 0;
        using var strictOutput = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, strictOutput,
            new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("table:precision-as-shown=\"true\"", "")]
    [InlineData("table:search-criteria-must-apply-to-whole-cell=\"false\"", "")]
    [InlineData("table:future-policy=\"true\"", "")]
    [InlineData("", "<table:iteration table:status=\"enable\"/>")]
    public async Task UnqualifiedPoliciesOmitOnlyDependentMatchingUnderLossPermission(string attributes, string children)
    {
        using var input = Input("<table:calculation-settings " + attributes + ">" + children + "</table:calculation-settings>", "COUNTIF([.A1];1)");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(S + "f")); Assert.Equal("999", cell.Element(S + "v")?.Value);
        Assert.Equal(2, sink.Diagnostics.Count); Assert.Equal(0, budget.Current);
        input.Position = 0; using var strictOutput = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, strictOutput, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("table:use-wildcards=\"true\"")]
    [InlineData("table:case-sensitive=\"yes\"")]
    [InlineData("table:use-regular-expressions=\"FALSE\"")]
    [InlineData("table:use-wildcards=\"\"")]
    [InlineData("table:precision-as-shown=\"2\"")]
    [InlineData("table:search-criteria-must-apply-to-whole-cell=\"True\"")]
    [InlineData("table:automatic-find-labels=\"no\"")]
    public async Task InvalidPoliciesFailUnderBothLossPolicies(string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Input("<table:calculation-settings " + attributes + "/>", "1+2");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    private static MemoryStream Input(string settings, string formula) => SpreadsheetStyleTests.Package("", "", settings
        + "<table:table table:name=\"Data\"><table:table-row><table:table-cell table:formula=\"of:="
        + System.Security.SecurityElement.Escape(formula) + "\" office:value-type=\"float\" office:value=\"999\"/></table:table-row></table:table>");

    [Theory]
    [InlineData("COUNTIFS([.A1:.A3];1;[.B1:.B3];\"red\")")]
    [InlineData("SUMIFS([.C1:.C3];[.A1:.A3];1;[.B1:.B3];\"red\")")]
    [InlineData("AVERAGEIF([.A1:.A3];\"red\";[.C1:.C3])")]
    [InlineData("AVERAGEIFS([.C1:.C3];[.A1:.A3];1;[.B1:.B3];\"red\")")]
    [InlineData("COM.MICROSOFT.MINIFS([.C1:.C3];[.A1:.A3];\"red\")")]
    public async Task MultipleCriteriaDependOnTheSameMatchingPolicies(string formula)
    {
        foreach (var attribute in new[] { "precision-as-shown", "search-criteria-must-apply-to-whole-cell" })
        {
            var value = attribute == "search-criteria-must-apply-to-whole-cell" ? "false" : "true";
            using var input = Input("<table:calculation-settings table:" + attribute + "=\"" + value + "\"/>", formula);
            using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
            using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true))
            {
                var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
                Assert.Null(cell.Element(S + "f")); Assert.Equal("999", cell.Element(S + "v")?.Value);
            }
            Assert.Equal(2, sink.Diagnostics.Count); Assert.Equal(0, budget.Current);
            input.Position = 0; using var strictOutput = new MemoryStream();
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, strictOutput,
                new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    private async Task Mutate(Action<ZipArchive, XDocument> mutation, string fails, string passes)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.Output);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); mutation(zip, sheet);
            zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete(); using var part = zip.CreateEntry("xl/worksheets/sheet1.xml").Open(); sheet.Save(part);
        }
        await SpreadsheetOutputAssertions.Inspect(stream.ToArray(), path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, fails));
            Assert.Empty(ContentExpectations.Check(path, Expectations, passes));
        });
    }

    private static void Write(ZipArchive zip, string name, XDocument xml)
    { zip.GetEntry(name)?.Delete(); using var part = zip.CreateEntry(name).Open(); xml.Save(part); }
}

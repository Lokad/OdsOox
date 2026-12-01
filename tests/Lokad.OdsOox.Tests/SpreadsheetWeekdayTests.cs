using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class WeekdayFixture() : SemanticFeatureFixture("weekday.ods.xml", "features/weekday-expectations.json", ["content", "weekday"]);

public sealed class WeekdayIntentTests(WeekdayFixture fixture) : IClassFixture<WeekdayFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("native-forward")] [InlineData("floor")] [InlineData("mode")] [InlineData("limb")]
    [InlineData("power")] [InlineData("sign")] [InlineData("snapshot")] [InlineData("axis")]
    [InlineData("empty-zero")] [InlineData("error-mask")] [InlineData("live-sheet")]
    public Task ChangedCalculationFailsWhileAuthoredContentSurvives(string mutation)
    {
        var address = mutation switch { "floor" => "D80", "limb" or "power" or "sign" => "D96", "empty-zero" => "D192", "error-mask" => "D202", _ => "D1" };
        const string p = "_xlpm.OdsOox.Calendar.";
        return CalendarFormulaMutation.CheckAsync(fixture, "weekday", address, mutation == "live-sheet", before => mutation switch
        {
            "floor" => before.Replace("QUOTIENT(" + p + "number,1)+MIN(0,SIGN(" + p + "number-QUOTIENT(" + p + "number,1)))", "TRUNC(" + p + "number)", StringComparison.Ordinal),
            "mode" => before.Replace(p + "rawMode,C1", p + "rawMode,1", StringComparison.Ordinal),
            "limb" => before.Replace("4294967296", "4294967295", StringComparison.Ordinal),
            "power" => before.Replace("MOD(" + p + "power,3)", "0", StringComparison.Ordinal),
            "sign" => before.Replace("SIGN(" + p + "whole)", "1", StringComparison.Ordinal),
            "snapshot" => "IF(B1=B1,5,5)", "axis" => before.Replace("B1", "C1", StringComparison.Ordinal),
            "empty-zero" => "IF(B192=\"\",0," + before + ")", "error-mask" => "IFERROR(" + before + ",0)",
            _ => "WEEKDAY(B1,C1)"
        });
    }

    [Fact]
    public Task ChangedCacheFailsOnlyStoredContent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "D1").Element(S + "v")?.SetValue("5"); Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "weekday")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentBindingsKeepBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            foreach (var formula in xml.Descendants(S + "f")) { formula.Value = "((" + formula.Value.Replace("_xlpm.OdsOox.Calendar.", "_xlpm.Equivalent.", StringComparison.Ordinal) + "))"; }
            Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "weekday"));
    });

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsWeekdayCompilationStorage()
    {
        const long limit = 32 * 1024 * 1024;
        using var compact = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Weekdays">
              <table:table-column table:number-columns-repeated="3"/>
              <table:table-row>
                <table:table-cell office:value-type="string" office:string-value=" 2024-02-29 ">
                  <text:p><text:s/>2024-02-29<text:s/></text:p>
                </table:table-cell>
                <table:table-cell office:value-type="float" office:value="2"/>
                <table:table-cell table:formula="of:=WEEKDAY([.A1];[.B1])" office:value-type="float" office:value="987.125"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="60"/>
                <table:table-cell office:value-type="boolean" office:boolean-value="true"/>
                <table:table-cell table:formula="of:=WEEKDAY([.A2];[.B2])" office:value-type="float" office:value="987.125"/>
              </table:table-row>
            </table:table>
            """);
        await ConversionAdmissionAssertions.SweepAsync(compact.ToArray(), SpreadsheetConversionTests.Convert, limit);
        var composed = await FeatureFixtureSource.ReadInputAsync("weekday.ods.xml");
        await ConversionAdmissionAssertions.CheckLastWriteAdmissionAsync(composed, SpreadsheetConversionTests.Convert, limit);
    }

    private static void Write(ZipArchive zip, XDocument xml)
    { zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete(); using var stream = zip.CreateEntry("xl/worksheets/sheet1.xml").Open(); xml.Save(stream); }
}

internal static class CalendarFormulaMutation
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    public static Task CheckAsync(SemanticFeatureFixture fixture, string intent, string address, bool redirect, Func<string, string> change)
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string originalPart = "xl/worksheets/sheet1.xml";
            const string redirectedPart = "xl/worksheets/live.xml";
            Dictionary<string, XElement> original;
            XElement changed;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var sheet = SpreadsheetConversionTests.ReadXml(zip, originalPart);
                original = Formulas(sheet);
                var formula = original[address];
                changed = new XElement(formula) { Value = change(formula.Value) };
                Assert.NotEqual(formula.Value, changed.Value);
                formula.ReplaceWith(changed);
                if (redirect)
                {
                    NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", originalPart, redirectedPart, "worksheet", sheet);
                }
                else
                {
                    zip.GetEntry(originalPart)?.Delete();
                    using var stream = zip.CreateEntry(originalPart).Open();
                    sheet.Save(stream);
                }
            }

            using (var zip = ZipFile.OpenRead(path))
            {
                var actual = Formulas(SpreadsheetConversionTests.ReadXml(zip, redirect ? redirectedPart : originalPart));
                Assert.Equal(original.Keys.Order(StringComparer.Ordinal), actual.Keys.Order(StringComparer.Ordinal));
                foreach (var (cell, formula) in original)
                {
                    Assert.True(XNode.DeepEquals(cell == address ? changed : formula, actual[cell]), $"Unexpected formula mutation at {cell}.");
                }
            }

            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            // The fixture qualifies the full sheet. Keep the full live resolver for relationship changes.
            var failures = redirect ? ContentExpectations.Check(path, expected, intent) : CheckCell(path, expected, intent, address);
            Assert.NotEmpty(failures);
            Assert.All(failures, error => Assert.True(error.StartsWith(address + ":", StringComparison.Ordinal)
                || error.StartsWith(address + " operand-edit probe:", StringComparison.Ordinal), error));
        });

    private static Dictionary<string, XElement> Formulas(XDocument sheet)
        => sheet.Descendants(S + "f").ToDictionary(formula => (string?)formula.Parent?.Attribute("r")
            ?? throw new InvalidDataException("A worksheet formula requires a cell address."), StringComparer.Ordinal);

    private static IReadOnlyList<string> CheckCell(string path, string expected, string intent, string address)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(expected));
        var sheet = document.RootElement.GetProperty("spreadsheets").GetProperty(intent);
        var calculations = sheet.GetProperty("calculations");
        var cell = calculations.GetProperty("cases").EnumerateArray().Single(item => item.GetProperty("cell").GetString() == address);
        var properties = calculations.EnumerateObject().ToDictionary(property => property.Name, property => property.Value);
        properties["cases"] = JsonSerializer.SerializeToElement(new[] { cell });
        return ArrayCalculationExpectations.Check(path, sheet, JsonSerializer.SerializeToElement(properties));
    }
}

public sealed class WeekdayConversionTests
{
    [Theory]
    [InlineData("WEEKDAY()")] [InlineData("WEEKDAY(;)")] [InlineData("WEEKDAY(;1)")]
    [InlineData("WEEKDAY(1;2;3)")] [InlineData("WEEKDAY(1;;)")]
    public async Task MalformedCallsFailUnderBothPolicies(string expression)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task GroupedDateAndModeRetainAllThreeLiveDependencies()
    {
        using var input = SpreadsheetFormulaTests.Input([
            SpreadsheetFormulaTests.Cell("of:=WEEKDAY(([.B1])+([.C1])*2;[.D1])", "float", "987.125"),
            new XElement("table-cell", new XAttribute("value-type", "float"), new XAttribute("value", "20")),
            new XElement("table-cell", new XAttribute("value-type", "float"), new XAttribute("value", "30")),
            new XElement("table-cell", new XAttribute("value-type", "float"), new XAttribute("value", "1"))], "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        var intent = JsonSerializer.SerializeToElement(new { sheet = "Formulas" });
        var calculations = JsonSerializer.SerializeToElement(new
        {
            data = new[] { new { sheet = "Formulas", bounds = new[] { 1, 2, 1, 4 } } },
            cases = new[] { new { cell = "A1", type = "number", value = "3", ranges = new[] {
                new { sheet = "Formulas", bounds = new[] { 1, 2, 1, 2 } }, new { sheet = "Formulas", bounds = new[] { 1, 3, 1, 3 } }, new { sheet = "Formulas", bounds = new[] { 1, 4, 1, 4 } } }, probes = new[] {
                new { changes = new[] { new { sheet = "Formulas", cell = "B1", type = "number", value = "0" } }, type = "number", value = "4" },
                new { changes = new[] { new { sheet = "Formulas", cell = "C1", type = "number", value = "0" } }, type = "number", value = "6" },
                new { changes = new[] { new { sheet = "Formulas", cell = "D1", type = "number", value = "3" } }, type = "number", value = "1" }
            } } }
        });
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Assert.Empty(ArrayCalculationExpectations.Check(path, intent, calculations)));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NativeLengthAndDepthBoundsStillApply(bool depth)
    {
        var expression = depth ? string.Concat(Enumerable.Repeat("ABS(", 62)) + "WEEKDAY(60)" + new string(')', 62) : "WEEKDAY(LEN(\"" + new string('x', 8100) + "\"))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task NamedOperandsBindOnceAndRepeatedCallsKeepTheirBindings()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:named-expressions>
              <table:named-expression table:name="OdsOoxCalendarraw" table:expression="of:=45351"/>
              <table:named-expression table:name="WeekdayMode" table:expression="of:=2"/>
              <table:named-expression table:name="WeekdayValue" table:expression="of:=WEEKDAY(OdsOoxCalendarraw;WeekdayMode)"/>
            </table:named-expressions>
            <table:table table:name="Weekdays"><table:table-row table:number-rows-repeated="2">
              <table:table-cell table:number-columns-repeated="2" table:formula="of:=WEEKDAY(OdsOoxCalendarraw;WeekdayMode)" office:value-type="float" office:value="987.125"/>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(SpreadsheetPrintTests.S + "definedName");
        var mapped = names.Single(n => (string?)n.Attribute("name") == "WeekdayValue").Value;
        Assert.Equal(2, mapped.Split("OdsOoxCalendarraw", StringSplitOptions.None).Length); Assert.Equal(2, mapped.Split("WeekdayMode", StringSplitOptions.None).Length);
        var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "c").ToArray(); Assert.Equal(4, cells.Length);
        Assert.All(cells, c =>
        {
            var formula = c.Element(SpreadsheetPrintTests.S + "f") ?? throw new InvalidDataException(); Assert.Equal(mapped, formula.Value);
            Assert.Equal("987.125", c.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
        await SpreadsheetFormulaTests.Validate(output);
    }
}

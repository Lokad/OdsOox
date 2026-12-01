using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CalendarPartFixture() : SemanticFeatureFixture("calendar-parts.ods.xml", "features/calendar-parts-expectations.json", ["content", "calendar"]);

public sealed class CalendarPartIntentTests(CalendarPartFixture fixture) : IClassFixture<CalendarPartFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("native-forward")] [InlineData("cycle")] [InlineData("fraction")] [InlineData("component")]
    [InlineData("ISO-cycle")] [InlineData("ISO-prefix")] [InlineData("ISO-midnight")] [InlineData("snapshot")] [InlineData("axis")]
    [InlineData("error-mask")] [InlineData("empty-zero")] [InlineData("live-sheet")]
    public Task SchemaValidCalculationChangesFailWithOriginalContentIntact(string mutation)
    {
        var address = mutation switch { "fraction" => "E10", "ISO-cycle" => "C26", "ISO-prefix" => "E33", "ISO-midnight" => "E74", "error-mask" => "E70", "empty-zero" => "E46", _ => "E5" };
        if (mutation == "live-sheet")
        {
            return fixture.WithCopyAsync((path, expected) =>
            {
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    const string part = "xl/worksheets/sheet1.xml";
                    var xml = SpreadsheetConversionTests.ReadXml(zip, part);
                    var formula = xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address).Element(S + "f")
                        ?? throw new InvalidDataException();
                    var before = formula.Value;
                    formula.Value = ChangeFormula(before);
                    Assert.NotEqual(before, formula.Value);
                    NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/active.xml", "worksheet", xml);
                }
                Assert.Empty(TargetValidation.Validate(path));
                Assert.Empty(ContentExpectations.Check(path, expected, "content"));
                Assert.NotEmpty(ContentExpectations.Check(path, expected, "calendar"));
            });
        }
        return CalendarFormulaMutation.CheckAsync(fixture, "calendar", address, redirect: false, ChangeFormula);

        string ChangeFormula(string before)
        {
            const string p = "_xlpm.OdsOox.Calendar.";
            return mutation switch
            {
                "native-forward" => "DAY(B5)",
                "cycle" => before.Replace("146097", "146096", StringComparison.Ordinal),
                "fraction" => before.Replace("QUOTIENT(" + p + "number,1)+MIN(0,SIGN(" + p + "number-QUOTIENT(" + p + "number,1)))", "TRUNC(" + p + "number)", StringComparison.Ordinal),
                "component" => before.Replace("DAY(" + p + "shifted)", "MONTH(" + p + "shifted)", StringComparison.Ordinal),
                "ISO-cycle" => before.Replace(p + "preciseDate+146097*INT((" + p + "year-2000)/400)", p + "preciseDate", StringComparison.Ordinal),
                "ISO-prefix" => before.Replace("clean,5,6)", "clean,5,5)", StringComparison.Ordinal),
                "ISO-midnight" => before.Replace(p + "preciseDate+146097", p + "parsedDate+146097", StringComparison.Ordinal),
                "snapshot" => "IF(B5=B5,28,28)", "axis" => before.Replace("B5", "B1", StringComparison.Ordinal),
                "error-mask" => "IFERROR(" + before + ",0)", "empty-zero" => "IF(B46=\"\",0," + before + ")",
                _ => "DAY(B5)"
            };
        }
    }

    [Fact]
    public Task ChangedCachesFailContentWithoutChangingCalculations() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "E5").Element(S + "v")?.SetValue("28"); Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "calendar")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentNativeBindingsKeepBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            foreach (var formula in xml.Descendants(S + "f")) { formula.Value = "((" + formula.Value.Replace("_xlpm.OdsOox.Calendar.", "_xlpm.Equivalent.", StringComparison.Ordinal) + "))"; }
            Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "calendar")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsCalendarCompilationStorage()
    {
        const long limit = 32 * 1024 * 1024;
        using var compact = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:null-year="1930"/>
            <table:table table:name="Calendar">
              <table:table-column table:number-columns-repeated="4"/>
              <table:table-row>
                <table:table-cell office:value-type="date" office:date-value="2024-02-29"/>
                <table:table-cell table:formula="of:=YEAR([.A1])" office:value-type="float" office:value="987.125"/>
                <table:table-cell table:formula="of:=MONTH([.A1])" office:value-type="float" office:value="987.125"/>
                <table:table-cell table:formula="of:=DAY([.A1])" office:value-type="float" office:value="987.125"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell office:value-type="string" office:string-value="2024-02-29 12:00">
                  <text:p>2024-02-29<text:s/>12:00</text:p>
                </table:table-cell>
                <table:table-cell table:formula="of:=DAY([.A2])" office:value-type="float" office:value="987.125"/>
              </table:table-row>
            </table:table>
            """);
        await ConversionAdmissionAssertions.SweepAsync(compact.ToArray(), SpreadsheetConversionTests.Convert, limit);
        var composed = await FeatureFixtureSource.ReadInputAsync("calendar-parts.ods.xml");
        await ConversionAdmissionAssertions.CheckLastWriteAdmissionAsync(composed, SpreadsheetConversionTests.Convert, limit);
    }

    private static void Write(ZipArchive zip, XDocument xml)
    { zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete(); using var stream = zip.CreateEntry("xl/worksheets/sheet1.xml").Open(); xml.Save(stream); }
}

public sealed class CalendarPartConversionTests
{
    [Theory]
    [InlineData("YEAR()")] [InlineData("YEAR(1;2)")] [InlineData("YEAR(;)")]
    [InlineData("MONTH()")] [InlineData("MONTH(1;2)")] [InlineData("MONTH(;)")]
    [InlineData("DAY()")] [InlineData("DAY(1;2)")] [InlineData("DAY(;)")]
    [InlineData("WEEKNUM()")] [InlineData("WEEKNUM(;)")] [InlineData("WEEKNUM(;1)")] [InlineData("WEEKNUM(1;2;3)")]
    [InlineData("ISOWEEKNUM()")] [InlineData("ISOWEEKNUM(;)")] [InlineData("ISOWEEKNUM(1;2)")]
    public async Task ExactlyOneNonemptyArgumentIsRequiredUnderBothPolicies(string expression)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("YEAR([.A1:.A2])", "")]
    [InlineData("MONTH([.A:.B])", "")]
    [InlineData("DAY(60)", "<table:calculation-settings table:null-year=\"1950\"/>")]
    [InlineData("YEAR(60)", "<table:calculation-settings><table:null-date table:date-value=\"1904-01-01\"/></table:calculation-settings>")]
    [InlineData("WEEKDAY([.A1:.A2];2)", "")]
    [InlineData("WEEKDAY(60;[.A:.B])", "")]
    [InlineData("WEEKDAY(60)", "<table:calculation-settings table:null-year=\"1950\"/>")]
    [InlineData("WEEKDAY(60)", "<table:calculation-settings><table:null-date table:date-value=\"1904-01-01\"/></table:calculation-settings>")]
    [InlineData("WEEKNUM([.A1:.A2];2)", "")]
    [InlineData("WEEKNUM(60;[.A:.B])", "")]
    [InlineData("ISOWEEKNUM([.A1:.A2])", "")]
    [InlineData("WEEKNUM(60)", "<table:calculation-settings table:null-year=\"1950\"/>")]
    [InlineData("ISOWEEKNUM(60)", "<table:calculation-settings table:null-year=\"1950\"/>")]
    [InlineData("WEEKNUM(60)", "<table:calculation-settings><table:null-date table:date-value=\"1904-01-01\"/></table:calculation-settings>")]
    [InlineData("ISOWEEKNUM(60)", "<table:calculation-settings><table:null-date table:date-value=\"1904-01-01\"/></table:calculation-settings>")]
    public async Task UnqualifiedAreasAndCalendarsRequireDiagnosedOmission(string expression, string settings)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetStyleTests.Package("", "", settings + "<table:table table:name=\"Calendar\"><table:table-row><table:table-cell table:formula=\"of:=" + expression + "\" office:value-type=\"float\" office:value=\"987.125\"/></table:table-row></table:table>");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            }
            else
            {
                await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
                Assert.NotEmpty(sink.Diagnostics); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = SpreadsheetPrintTests.Sheet(zip);
                Assert.Empty(sheet.Descendants(SpreadsheetPrintTests.S + "f")); Assert.Equal("987.125", Assert.Single(sheet.Descendants(SpreadsheetPrintTests.S + "v")).Value);
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task GroupingPreservesBothIndependentOperandEdits()
    {
        using var input = SpreadsheetFormulaTests.Input([
            SpreadsheetFormulaTests.Cell("of:=DAY(([.B1])+([.C1])*2)", "float", "987.125"),
            new XElement("table-cell", new XAttribute("value-type", "float"), new XAttribute("value", "20")),
            new XElement("table-cell", new XAttribute("value-type", "float"), new XAttribute("value", "30"))], "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        var intent = JsonSerializer.SerializeToElement(new { sheet = "Formulas" });
        var calculations = JsonSerializer.SerializeToElement(new
        {
            data = new[] { new { sheet = "Formulas", bounds = new[] { 1, 2, 1, 3 } } },
            cases = new[] { new { cell = "A1", type = "number", value = "20",
                ranges = new[] { new { sheet = "Formulas", bounds = new[] { 1, 2, 1, 2 } }, new { sheet = "Formulas", bounds = new[] { 1, 3, 1, 3 } } },
                probes = new[] {
                    new { changes = new[] { new { sheet = "Formulas", cell = "B1", type = "number", value = "0" } }, type = "number", value = "28" },
                    new { changes = new[] { new { sheet = "Formulas", cell = "C1", type = "number", value = "0" } }, type = "number", value = "19" }
                } } }
        });
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Assert.Empty(ArrayCalculationExpectations.Check(path, intent, calculations)));
    }

    [Fact]
    public async Task NamedNestedAndRepeatedCallsReuseTheCompilerWithoutCapture()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:named-expressions>
              <table:named-expression table:name="OdsOoxCalendarraw" table:expression="of:=45351"/>
              <table:named-expression table:name="Calendar" table:expression="of:=YEAR(OdsOoxCalendarraw)"/>
            </table:named-expressions>
            <table:table table:name="Calendar"><table:table-row table:number-rows-repeated="2">
              <table:table-cell table:number-columns-repeated="2" table:formula="of:=MONTH(DATE(2024;2;COUNTIF([.C1:.C2];1)))+Calendar" office:value-type="float" office:value="987.125"/>
              <table:table-cell office:value-type="float" office:value="1"/>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var s = SpreadsheetPrintTests.S;
        var name = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName").Single(n => (string?)n.Attribute("name") == "Calendar"); Assert.Contains("OdsOoxCalendarraw", name.Value, StringComparison.Ordinal);
        var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c").Where(c => c.Element(s + "f") is not null).ToArray(); Assert.Equal(4, cells.Length); Assert.Single(cells.Select(c => c.Element(s + "f")?.Value).Distinct());
        Assert.All(cells, c => { Assert.Equal("array", (string?)c.Element(s + "f")?.Attribute("t")); Assert.Equal((string?)c.Attribute("r"), (string?)c.Element(s + "f")?.Attribute("ref")); Assert.Equal("987.125", c.Element(s + "v")?.Value); }); await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NativeFormulaLengthAndDepthRemainBounded(bool depth)
    {
        var expression = depth ? string.Concat(Enumerable.Repeat("ABS(", 62)) + "YEAR(60)" + new string(')', 62) : "DAY(LEN(\"" + new string('x', 8100) + "\"))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None)); Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(0, budget.Current);
    }
}

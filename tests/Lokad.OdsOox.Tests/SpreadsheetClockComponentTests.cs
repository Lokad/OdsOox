using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ClockComponentFixture() : SemanticFeatureFixture("clock-components.ods.xml", "features/clock-components-expectations.json", ["content", "clock"]);

public sealed class ClockComponentIntentTests(ClockComponentFixture fixture) : IClassFixture<ClockComponentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("minute-truncate")] [InlineData("minute-wrap")] [InlineData("second-wrap")]
    [InlineData("negative-tie")] [InlineData("positive-tie")] [InlineData("second-truncate")]
    [InlineData("whole-day")] [InlineData("snapshot")] [InlineData("axis")]
    [InlineData("error-mask")] [InlineData("empty-zero")] [InlineData("live-sheet")]
    public async Task SchemaValidCalculationChangesFailIndependentlyOfOriginalCaches(string mutation)
    {
        using var output = new MemoryStream(); output.Write(fixture.CopyOutput());
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            const string part = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var address = mutation switch { "minute-truncate" => "C14", "minute-wrap" => "C33", "second-wrap" => "D32", "negative-tie" => "D22", "positive-tie" => "D21", "second-truncate" => "D31", "whole-day" => "C9", "error-mask" => "D43", "empty-zero" => "D37", _ => "C5" };
            var formula = xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address).Element(S + "f") ?? throw new InvalidDataException();
            var before = formula.Value; const string p = "_xlpm.OdsOox.Clock.";
            formula.Value = mutation switch
            {
                "minute-truncate" => before.Replace("MOD(" + p + "ticks,3600)", "MOD(QUOTIENT(" + p + "scaled,1),3600)", StringComparison.Ordinal),
                "minute-wrap" => before.Replace("MOD(" + p + "minutes+QUOTIENT(" + p + "roundedSecond,60),60)", p + "minutes+QUOTIENT(" + p + "roundedSecond,60)", StringComparison.Ordinal),
                "second-wrap" => before.Replace("MOD(" + p + "roundedSecond,60)", p + "roundedSecond", StringComparison.Ordinal),
                "negative-tie" => before.Replace("scaled<0,-1,1)", "scaled<0,1,1)", StringComparison.Ordinal),
                "positive-tie" => before.Replace("scaled*2,1)", "scaled*1.9999999999999998,1)", StringComparison.Ordinal),
                "second-truncate" => before.Replace("QUOTIENT(QUOTIENT(" + p + "seconds*2,1)+1,2)", "QUOTIENT(" + p + "seconds,1)", StringComparison.Ordinal),
                "whole-day" => before.Replace("time-TRUNC(" + p + "time)", "time", StringComparison.Ordinal),
                "snapshot" => "57+0*B5", "axis" => before.Replace("B5", "B1", StringComparison.Ordinal),
                "error-mask" => "IFERROR(" + before + ",0)", "empty-zero" => "IF(B37=\"\",0," + before + ")",
                _ => before.Replace("*86400", "*43200", StringComparison.Ordinal)
            };
            Assert.NotEqual(before, formula.Value);
            if (mutation == "live-sheet") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/active.xml", "worksheet", xml); }
            else { Write(zip, xml); }
        }
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/clock-components-expectations.json");
            Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "clock"));
        });
    }

    [Fact]
    public Task CacheChangesFailContentWithoutChangingCalculations() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "C5").Element(S + "v")?.SetValue("57"); Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "clock")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentLexicalBindingsPreserveBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            foreach (var formula in xml.Descendants(S + "f")) { formula.Value = "((" + formula.Value.Replace("_xlpm.OdsOox.Clock.", "_xlpm.Equivalent.", StringComparison.Ordinal) + "))"; }
            Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "clock")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsSharedFormulaStorage()
    {
        const long limit = 32 * 1024 * 1024;
        using var compact = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Clock">
              <table:table-column table:number-columns-repeated="4"/>
              <table:table-row>
                <table:table-cell office:value-type="string"><text:p>negative quarter</text:p></table:table-cell>
                <table:table-cell office:value-type="float" office:value="-.25"/>
                <table:table-cell table:formula="of:=MINUTE([.B1])" office:value-type="float" office:value="987.125"/>
                <table:table-cell table:formula="of:=SECOND([.B1])" office:value-type="float" office:value="987.125"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell office:value-type="string"><text:p>clock text</text:p></table:table-cell>
                <table:table-cell office:value-type="string"><text:p>13:25:39</text:p></table:table-cell>
                <table:table-cell table:formula="of:=MINUTE([.B2])" office:value-type="float" office:value="987.125"/>
                <table:table-cell table:formula="of:=SECOND([.B2])" office:value-type="float" office:value="987.125"/>
              </table:table-row>
            </table:table>
            """);
        await ConversionAdmissionAssertions.SweepAsync(compact.ToArray(), SpreadsheetConversionTests.Convert, limit);
        var composed = await FeatureFixtureSource.ReadInputAsync("clock-components.ods.xml");
        await ConversionAdmissionAssertions.CheckLastWriteAdmissionAsync(composed, SpreadsheetConversionTests.Convert, limit);
    }

    private static void Write(ZipArchive zip, XDocument xml)
    { zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete(); using var stream = zip.CreateEntry("xl/worksheets/sheet1.xml").Open(); xml.Save(stream); }
}

public sealed class ClockComponentConversionTests
{
    [Theory]
    [InlineData("MINUTE()")] [InlineData("MINUTE(1;2)")] [InlineData("MINUTE(;)")]
    [InlineData("SECOND()")] [InlineData("SECOND(1;2)")] [InlineData("SECOND(;)")]
    public async Task OneNonemptyArgumentIsRequiredUnderBothPolicies(string expression)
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
    [InlineData("MINUTE")] [InlineData("SECOND")]
    public async Task ExplicitAreasRequireDiagnosedFormulaOmission(string function)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + function + "([.A1:.A2])", "float", "987.125"), "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            }
            else
            {
                await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
                Assert.Single(sink.Diagnostics); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var sheet = SpreadsheetPrintTests.Sheet(zip);
                Assert.Empty(sheet.Descendants(SpreadsheetPrintTests.S + "f")); Assert.Equal("987.125", Assert.Single(sheet.Descendants(SpreadsheetPrintTests.S + "v")).Value);
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("MINUTE")] [InlineData("SECOND")]
    public async Task GroupingAndLiveOperandEditsPreserveArithmetic(string function)
    {
        // 10.25 + 20.25*2 seconds = 50.75 seconds. Regrouping it as
        // (10.25+20.25)*2 changes both clock components.
        using var input = SpreadsheetFormulaTests.Input([
            SpreadsheetFormulaTests.Cell("of:=" + function + "(([.B1])+([.C1])*2)", "float", "987.125"),
            new XElement("table-cell", new XAttribute("value-type", "float"), new XAttribute("value", "0.00011863425925925926")),
            new XElement("table-cell", new XAttribute("value-type", "float"), new XAttribute("value", "0.000234375"))], "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        var intent = JsonSerializer.SerializeToElement(new { sheet = "Formulas" });
        var calculations = JsonSerializer.SerializeToElement(new
        {
            data = new[] { new { sheet = "Formulas", bounds = new[] { 1, 2, 1, 3 } } },
            cases = new[] { new { cell = "A1", type = "number", value = function == "MINUTE" ? "0" : "51",
                ranges = new[] { new { sheet = "Formulas", bounds = new[] { 1, 2, 1, 2 } }, new { sheet = "Formulas", bounds = new[] { 1, 3, 1, 3 } } },
                probes = new[] {
                    new { changes = new[] { new { sheet = "Formulas", cell = "B1", type = "number", value = "0.000234375" } }, type = "number", value = "1" },
                    new { changes = new[] { new { sheet = "Formulas", cell = "C1", type = "number", value = "0.0004658564814814815" } }, type = "number", value = function == "MINUTE" ? "1" : "31" }
                } } }
        });
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path => Assert.Empty(ArrayCalculationExpectations.Check(path, intent, calculations)));
    }

    [Fact]
    public async Task NamedNestedAndRepeatedCallsShareTheCompilerWithoutCapture()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:named-expressions>
              <table:named-expression table:name="OdsOoxClockraw" table:expression="of:=.5"/>
              <table:named-expression table:name="Clock" table:expression="of:=SECOND(OdsOoxClockraw)"/>
            </table:named-expressions>
            <table:table table:name="Clock"><table:table-row table:number-rows-repeated="2">
              <table:table-cell table:number-columns-repeated="2" table:formula="of:=MINUTE(SECOND(COUNTIF([.C1:.C2];1)/86400)/1440)+Clock" office:value-type="float" office:value="987.125"/>
              <table:table-cell office:value-type="float" office:value="1"/>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var s = SpreadsheetPrintTests.S;
        var name = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName").Single(n => (string?)n.Attribute("name") == "Clock"); Assert.Contains("OdsOoxClockraw", name.Value, StringComparison.Ordinal);
        var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c").Where(c => c.Element(s + "f") is not null).ToArray(); Assert.Equal(4, cells.Length); Assert.Single(cells.Select(c => c.Element(s + "f")?.Value).Distinct());
        Assert.All(cells, c => { Assert.Equal("array", (string?)c.Element(s + "f")?.Attribute("t")); Assert.Equal((string?)c.Attribute("r"), (string?)c.Element(s + "f")?.Attribute("ref")); Assert.Equal("987.125", c.Element(s + "v")?.Value); }); await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("MINUTE", false)] [InlineData("SECOND", false)] [InlineData("MINUTE", true)] [InlineData("SECOND", true)]
    public async Task NativeExpansionLengthAndDepthRemainBounded(string function, bool depth)
    {
        var expression = depth ? string.Concat(Enumerable.Repeat("ABS(", 62)) + function + "(.5)" + new string(')', 62) : function + "(LEN(\"" + new string('x', 8100) + "\"))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None)); Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(0, budget.Current);
    }
}

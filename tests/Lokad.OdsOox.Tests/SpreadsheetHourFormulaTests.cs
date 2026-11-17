using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class HourFormulaFixture : IAsyncLifetime
{
    public byte[] Input { get; private set; } = [];
    public byte[] Output { get; private set; } = [];
    public async Task InitializeAsync() => (Input, Output) = await FeatureFixtureSource.CreateAsync("hour-formulas.ods.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class SpreadsheetHourFormulaTests(HourFormulaFixture fixture) : IClassFixture<HourFormulaFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/hour-formulas-expectations.json");

    [Fact]
    public Task OriginalTypedOperandsCachesAndEditedClockResultsHaveIndependentIntent() => Inspect(fixture.Output, path =>
    { Assert.Empty(ContentExpectations.Check(path, Expectations, "clock")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); });

    [Theory]
    [InlineData("floor")] [InlineData("scale")] [InlineData("whole-day")] [InlineData("axis")]
    [InlineData("snapshot")] [InlineData("error-mask")] [InlineData("empty-to-zero")] [InlineData("tiny-negative")] [InlineData("live-sheet")]
    public async Task SchemaValidCalculationChangesFailWithoutChangingOriginalCaches(string mutation)
    {
        using var output = new MemoryStream(); output.Write(fixture.Output);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            const string part = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var address = mutation switch { "floor" => "C4", "whole-day" => "C3", "error-mask" => "C31", "empty-to-zero" => "C25", "tiny-negative" => "C10", _ => "C2" };
            var f = xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address).Element(S + "f") ?? throw new InvalidDataException();
            var before = f.Value;
            f.Value = mutation switch
            {
                "floor" => before.Replace("-INT(_xlpm.OdsOox.Clock.time)", "-INT(_xlpm.OdsOox.Clock.time)+1", StringComparison.Ordinal),
                "scale" or "live-sheet" => before.Replace("*24", "*12", StringComparison.Ordinal),
                "whole-day" => before.Replace("-INT(_xlpm.OdsOox.Clock.time)", "-0", StringComparison.Ordinal),
                "axis" => before.Replace("B2", "B1", StringComparison.Ordinal),
                "snapshot" => "12+0*B2", "error-mask" => "IFERROR(" + before + ",0)",
                "empty-to-zero" => "IF(B25=\"\",0," + before + ")",
                _ => before.Replace("=1,23,", "=1,0,", StringComparison.Ordinal)
            };
            Assert.NotEqual(before, f.Value);
            if (mutation == "live-sheet") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/active.xml", "worksheet", xml); }
            else { Write(zip, xml); }
        }
        await Inspect(output.ToArray(), path =>
        { Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "clock")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    [Fact]
    public async Task CacheChangesFailStoredContentWithoutChangingClockCalculations()
    {
        using var output = new MemoryStream(); output.Write(fixture.Output);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "C2").Element(S + "v")?.SetValue("12"); Write(zip, xml);
        }
        await Inspect(output.ToArray(), path =>
        { Assert.Empty(ContentExpectations.Check(path, Expectations, "clock")); Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    [Fact]
    public async Task EquivalentLexicalBindingsPreserveEveryOriginalAndEditedCalculation()
    {
        using var output = new MemoryStream(); output.Write(fixture.Output);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            foreach (var f in xml.Descendants(S + "f")) { f.Value = "((" + f.Value.Replace("_xlpm.OdsOox.Clock.", "_xlpm.Equivalent.", StringComparison.Ordinal) + "))"; }
            Write(zip, xml);
        }
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "clock")));
    }

    [Fact]
    public Task EveryAdmissionAndCancellationRefundsSharedFormulaStorage()
        => ConversionAdmissionAssertions.SweepAsync(fixture.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);

    private static void Write(ZipArchive zip, XDocument xml)
    { zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete(); using var stream = zip.CreateEntry("xl/worksheets/sheet1.xml").Open(); xml.Save(stream); }
    private static Task Inspect(byte[] output, Action<string> inspect) => SpreadsheetOutputAssertions.Inspect(output, inspect);
}

public sealed class HourFormulaConversionTests
{
    [Theory]
    [InlineData("HOUR()")] [InlineData("HOUR(1;2)")] [InlineData("HOUR(;)")]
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
    [InlineData("[.A1:.A2]")] [InlineData("[.A:.B]")]
    public async Task ExplicitAreasNeedDiagnosedFormulaOmission(string argument)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=HOUR(" + argument + ")", "float", "987.125"), "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("987.125", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "v")).Value);
    }

    [Theory]
    [InlineData("([.B1])+([.C1])", "(B1)+(C1)")]
    [InlineData("(([.B1])+([.C1]))", "(B1)+(C1)")]
    [InlineData("INDEX([.B1]~[.C1];1;1)", "INDEX((B1,C1),1,1)")]
    [InlineData("TIME([.B1];0;0)", "((B1)/24+(0)/1440+(0)/86400)")]
    public async Task TheAuthoredArgumentIsBoundOnceWithItsGroupingAndLiveAxes(string argument, string expected)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=HOUR(" + argument + ")", "float", "987.125"), "");
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "f")).Value;
        Assert.Contains(".raw," + expected + ",", formula, StringComparison.Ordinal);
        Assert.Equal(1, formula.Split("B1", StringSplitOptions.None).Length - 1); await SpreadsheetFormulaTests.Validate(output);
    }

    [Fact]
    public async Task NamesAndRepeatedMatchingArgumentsUseTheSharedCompilerWithoutCapture()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:named-expressions>
              <table:named-expression table:name="OdsOoxClockraw" table:expression="of:=.5"/>
              <table:named-expression table:name="Clock" table:expression="of:=HOUR(OdsOoxClockraw)"/>
            </table:named-expressions>
            <table:table table:name="Hour"><table:table-row table:number-rows-repeated="2">
              <table:table-cell table:number-columns-repeated="2" table:formula="of:=HOUR(COUNTIF([.C1:.C2];1)/24)+Clock" office:value-type="float" office:value="987.125"/>
              <table:table-cell office:value-type="float" office:value="1"/>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var s = SpreadsheetPrintTests.S;
        var name = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName").Single(n => (string?)n.Attribute("name") == "Clock");
        Assert.Contains(".raw,OdsOoxClockraw,", name.Value, StringComparison.Ordinal);
        var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c").Where(c => c.Element(s + "f") is not null).ToArray(); Assert.Equal(4, cells.Length);
        Assert.Single(cells.Select(c => c.Element(s + "f")?.Value).Distinct());
        Assert.All(cells, c => { Assert.Equal("array", (string?)c.Element(s + "f")?.Attribute("t")); Assert.Equal((string?)c.Attribute("r"), (string?)c.Element(s + "f")?.Attribute("ref")); Assert.Equal("987.125", c.Element(s + "v")?.Value); });
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("length")] [InlineData("nesting")]
    public async Task NativeExpansionLengthAndFunctionDepthAreEnforced(string bound)
    {
        var expression = bound == "length" ? "HOUR(LEN(\"" + new string('x', 8100) + "\"))" : string.Concat(Enumerable.Repeat("ABS(", 62)) + "HOUR(.5)" + new string(')', 62);
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(0, budget.Current);
    }
}

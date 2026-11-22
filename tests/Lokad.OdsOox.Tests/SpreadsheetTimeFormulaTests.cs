using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TimeFormulaFixture : IAsyncLifetime
{
    public byte[] Input { get; private set; } = [];
    public byte[] Output { get; private set; } = [];
    public async Task InitializeAsync() => (Input, Output) = await FeatureFixtureSource.CreateAsync("time-formulas.ods.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class SpreadsheetTimeFormulaTests(TimeFormulaFixture fixture) : IClassFixture<TimeFormulaFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/time-formulas-expectations.json");

    [Fact]
    public Task DurationCalculationAndOriginalOperandsCachesHaveIndependentIntent() => Inspect(fixture.Output, path =>
    {
        Assert.Empty(ContentExpectations.Check(path, Expectations, "duration")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
    });

    [Theory]
    [InlineData("day")] [InlineData("hour-scale")] [InlineData("minute-scale")] [InlineData("second-scale")]
    [InlineData("axis")] [InlineData("constant")] [InlineData("error-mask")] [InlineData("external-data")]
    public async Task SchemaValidCalculationChangesCannotHideBehindUnchangedCaches(string mutation)
    {
        var bytes = fixture.Output.ToArray(); using var stream = new MemoryStream(bytes.Length * 2); stream.Write(bytes);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); var address = mutation == "error-mask" ? "D21" : "D2";
            var cell = xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address); var formula = cell.Element(S + "f") ?? throw new InvalidDataException();
            var original = formula.Value;
            formula.Value = mutation switch
            {
                "day" => "(" + original + ")-1", "hour-scale" => original.Replace("/24", "/25", StringComparison.Ordinal),
                "minute-scale" => original.Replace("/1440", "/1441", StringComparison.Ordinal),
                "second-scale" => original.Replace("/86400", "/86401", StringComparison.Ordinal),
                "axis" => original.Replace("A2", "B2", StringComparison.Ordinal),
                "constant" => "1+0*A2+0*B2+0*C2", "error-mask" => "IFERROR(" + original + ",0)",
                _ => original.Replace("A2", "A29", StringComparison.Ordinal)
            };
            Assert.NotEqual(original, formula.Value); Write(zip, xml);
        }
        await Inspect(stream.ToArray(), path =>
        {
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "duration")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task ChangedStaleCacheFailsContentWithoutChangingLiveDurationCalculations()
    {
        var bytes = fixture.Output; using var stream = new MemoryStream(bytes.Length * 2); stream.Write(bytes);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml"); xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "D2").Element(S + "v")?.SetValue("1"); Write(zip, xml);
        }
        await Inspect(stream.ToArray(), path => { Assert.Empty(ContentExpectations.Check(path, Expectations, "duration")); Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    [Fact]
    public async Task EquivalentGroupingRetainsTheCalculation()
    {
        var bytes = fixture.Output; using var stream = new MemoryStream(bytes.Length * 2); stream.Write(bytes);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            foreach (var cell in xml.Descendants(S + "c").Where(c => ((string?)c.Attribute("r"))?.StartsWith('D') == true))
            {
                var f = cell.Element(S + "f") ?? throw new InvalidDataException(); f.Value = "((" + f.Value + "))";
            }
            Write(zip, xml);
        }
        await Inspect(stream.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "duration")));
    }

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsTheSharedFormulaOwners()
        => await ConversionAdmissionAssertions.SweepAsync(fixture.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);

    private static void Write(ZipArchive zip, XDocument xml)
    { zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete(); using var stream = zip.CreateEntry("xl/worksheets/sheet1.xml").Open(); xml.Save(stream); }
    private static Task Inspect(byte[] bytes, Action<string> action) => SpreadsheetOutputAssertions.Inspect(bytes, action);
}

public sealed class TimeFormulaConversionTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("of:=TIME(24;0;0)", "((24)/24+(0)/1440+(0)/86400)")]
    [InlineData("of:=TIME(-.5;0;0)", "((-0.5)/24+(0)/1440+(0)/86400)")]
    [InlineData("of:=TIME(1+2;3*4;5/6)", "((1+2)/24+(3*4)/1440+(5/6)/86400)")]
    [InlineData("of:=TIME(INDEX([.A1]~[.B1];1;1);0;0)", "((INDEX((A1,B1),1,1))/24+(0)/1440+(0)/86400)")]
    [InlineData("of:=TIME(TIME(24;0;0);0;0)", "((((24)/24+(0)/1440+(0)/86400))/24+(0)/1440+(0)/86400)")]
    [InlineData("of:=TIME(IF(TRUE();24;48);0;0)", "((IF(TRUE(),24,48))/24+(0)/1440+(0)/86400)")]
    public async Task ScalarArgumentsKeepTheirArithmeticAndUnionGrouping(string expression, string expected)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(expression, "float", "987.125"), "");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        Assert.Equal(expected, cell.Element(S + "f")?.Value); Assert.Equal("987.125", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("TIME()")] [InlineData("TIME(1)")] [InlineData("TIME(1;2)")]
    [InlineData("TIME(1;2;3;4)")] [InlineData("TIME(;2;3)")] [InlineData("TIME(1;;3)")] [InlineData("TIME(1;2;)")]
    public async Task MalformedTimeArityIsInvalidUnderBothPolicies(string expression)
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
    [InlineData("TIME(COUNTIF([.A1:.A2];1);0;0)", true)]
    [InlineData("TIME(SUMIF([.A1:.A2];1;[.B1:.B2]);0;0)", true)]
    [InlineData("TIME(VLOOKUP(1;[.A1:.B2];2;0);0;0)", true)]
    public async Task NestedMatchingKeepsEachRepeatedCellsCalculationBinding(string expression, bool array)
    {
        var source = SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125");
        source.SetAttributeValue("number-columns-repeated", "2");
        using var input = SpreadsheetFormulaTests.Input(source, "table:number-rows-repeated=\"2\"");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip); Assert.Equal(4, cells.Length);
        foreach (var cell in cells)
        {
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal(array ? "array" : null, (string?)formula.Attribute("t")); Assert.Equal(array ? (string?)cell.Attribute("r") : null, (string?)formula.Attribute("ref"));
            Assert.Contains("/24", formula.Value); Assert.Equal("987.125", cell.Element(S + "v")?.Value);
        }
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Fact]
    public async Task NamedDurationsAndRepeatedCellsShareTheScalarCompiler()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:named-expressions>
            <table:named-expression table:name="Hours" table:expression="of:=25"/>
            <table:named-expression table:name="Duration" table:expression="of:=TIME(Hours;0;0)"/>
            </table:named-expressions>
            <table:table table:name="Time"><table:table-row table:number-rows-repeated="2">
            <table:table-cell table:number-columns-repeated="2" table:formula="of:=TIME([.C1];0;0)+Duration" office:value-type="time" office:time-value="PT25H"/>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var definition = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == "Duration");
        Assert.Equal("((Hours)/24+(0)/1440+(0)/86400)", definition.Value);
        var cells = SpreadsheetFormulaTests.Cells(zip); Assert.Equal(4, cells.Length);
        Assert.All(cells, cell =>
        {
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("((C1)/24+(0)/1440+(0)/86400)+Duration", formula.Value); Assert.Null(formula.Attribute("t"));
            Assert.Equal("1.0416666666666666666666666667", cell.Element(S + "v")?.Value);
        });
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Fact]
    public async Task ExcludedMatchingSettingsDoNotSuppressIndependentTimeArithmetic()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:precision-as-shown="true"/>
            <table:table table:name="Time"><table:table-row>
            <table:table-cell table:formula="of:=TIME(25;0;0)" office:value-type="float" office:value="987.125"/>
            <table:table-cell table:formula="of:=COUNTIF([.A1];1)" office:value-type="float" office:value="987.125"/>
            </table:table-row></table:table>
            """);
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var cells = SpreadsheetFormulaTests.Cells(zip);
        Assert.Equal("((25)/24+(0)/1440+(0)/86400)", cells[0].Element(S + "f")?.Value); Assert.Null(cells[1].Element(S + "f"));
        Assert.All(cells, cell => Assert.Equal("987.125", cell.Element(S + "v")?.Value));
        Assert.Equal(2, sink.Diagnostics.Count); Assert.Equal(0, budget.Current);
        input.Position = 0;
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, new MemoryStream(), new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("length")]
    [InlineData("nesting")]
    public async Task DurationExpansionRetainsNativeFormulaBounds(string bound)
    {
        var expression = bound == "length" ? "TIME(\"" + new string('1', 8170) + "\";0;0)" : string.Concat(Enumerable.Repeat("TIME(", 65)) + "1" + string.Concat(Enumerable.Repeat(";0;0)", 65));
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(UnsupportedContentHandling.Strict)]
    [InlineData(UnsupportedContentHandling.AllowLossy)]
    public async Task DurationSupportRetainsTheEarlyCalendarDependencyGuard(UnsupportedContentHandling policy)
    {
        var date = SpreadsheetFormulaTests.Cell("of:=1", "date", "1900-01-01"); date.Attribute("formula")?.Remove();
        using var input = SpreadsheetFormulaTests.Input(new[] { date, SpreadsheetFormulaTests.Cell("of:=TIME(25;0;0)", "float", "987.125") }, "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Contains("date-system-aware dependency", error.Diagnostic.Message); Assert.Equal(0, budget.Current);
    }
}

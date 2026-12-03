using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DateFormulaFixture : IAsyncLifetime
{
    public byte[] Input { get; private set; } = [];
    public byte[] Output { get; private set; } = [];
    public async Task InitializeAsync() => (Input, Output) = await FeatureFixtureSource.CreateAsync("date-formulas.ods.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class SpreadsheetDateFormulaTests(DateFormulaFixture fixture) : IClassFixture<DateFormulaFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/date-formulas-expectations.json");

    [Fact]
    public Task GregorianCalculationsEditsAndOriginalCachesHaveIndependentIntent() => Inspect(fixture.Output, path =>
    {
        Assert.Empty(ContentExpectations.Check(path, Expectations, "calendar"));
        Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
    });

    [Theory]
    [InlineData("cycles")]
    [InlineData("floor")]
    [InlineData("native-date")]
    [InlineData("year-window")]
    [InlineData("day-fraction")]
    [InlineData("operand-axis")]
    [InlineData("error-mask")]
    [InlineData("date-system")]
    [InlineData("empty-as-zero")]
    public async Task SchemaValidChangesCannotHideBehindUnchangedCaches(string mutation)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.Output);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var address = mutation switch { "day-fraction" => "D28", "error-mask" => "D44", "empty-as-zero" => "D38", _ => "D2" };
            var f = sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == address).Element(S + "f") ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "cycles": f.Value = f.Value.Replace("146097", "146096", StringComparison.Ordinal); break;
                case "floor": f.Value = f.Value.Replace("INT(", "TRUNC(", StringComparison.Ordinal); break;
                case "native-date": f.Value = "DATE(A2,B2,C2)"; break;
                case "year-window":
                    foreach (var node in sheet.Descendants(S + "f")) { node.Value = node.Value.Replace("year<30", "year<50", StringComparison.Ordinal); } break;
                case "day-fraction": f.Value = f.Value.Replace("TRUNC(_xlpm.OdsOox.Date.rawDay)", "(_xlpm.OdsOox.Date.rawDay)", StringComparison.Ordinal); break;
                case "operand-axis": f.Value = f.Value.Replace("rawMonth,B2,", "rawMonth,A2,", StringComparison.Ordinal); break;
                case "error-mask": f.Value = "IFERROR(" + f.Value + ",0)"; break;
                case "empty-as-zero": f.Value = f.Value.Replace("rawYear,A38,", "rawYear,IF(A38=\"\",0,A38),", StringComparison.Ordinal); break;
                case "date-system":
                    var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
                    book.Root?.Element(S + "workbookPr")?.SetAttributeValue("date1904", "1"); Write(zip, "xl/workbook.xml", book); break;
            }
            Write(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        await Inspect(stream.ToArray(), path =>
        {
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "calendar"));
            Assert.Empty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task StaleCacheChangesFailContentWithoutChangingCalendarIntent()
    {
        using var stream = new MemoryStream(); stream.Write(fixture.Output);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == "D1").Element(S + "v")?.SetValue("45351");
            Write(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        await Inspect(stream.ToArray(), path =>
        {
            Assert.Empty(ContentExpectations.Check(path, Expectations, "calendar"));
            Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "content"));
        });
    }

    [Fact]
    public async Task EquivalentLexicalBindingsRemainIndependentOfGeneratedNames()
    {
        using var stream = new MemoryStream(); stream.Write(fixture.Output);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            foreach (var f in sheet.Descendants(S + "f")) { f.Value = f.Value.Replace("_xlpm.OdsOox.Date.", "_xlpm.Equivalent.", StringComparison.Ordinal); }
            Write(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        await Inspect(stream.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "calendar")));
    }

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsDateCompilationStorage()
    {
        const long limit = 32 * 1024 * 1024;
        using var compact = SpreadsheetStyleTests.Package("", """
            <office:automatic-styles>
              <number:number-style style:name="N0"><number:number number:decimal-places="0" number:min-integer-digits="1"/></number:number-style>
              <style:style style:name="Integer" style:family="table-cell" style:data-style-name="N0"/>
            </office:automatic-styles>
            """, """
            <table:table table:name="Date">
              <table:table-column table:number-columns-repeated="4"/>
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="1900"/>
                <table:table-cell office:value-type="float" office:value="2"/>
                <table:table-cell office:value-type="float" office:value="29"/>
                <table:table-cell table:style-name="Integer" table:formula="of:=DATE([.A1];[.B1];[.C1])" office:value-type="float" office:value="987.125"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell office:value-type="string"><text:p><text:s/>2024<text:s/></text:p></table:table-cell>
                <table:table-cell office:value-type="float" office:value="2"/>
                <table:table-cell office:value-type="float" office:value="29"/>
                <table:table-cell table:style-name="Integer" table:formula="of:=DATE([.A2];[.B2];[.C2])" office:value-type="float" office:value="987.125"/>
              </table:table-row>
            </table:table>
            """);
        await ConversionAdmissionAssertions.SweepAsync(compact.ToArray(), SpreadsheetConversionTests.Convert, limit);
        await ConversionAdmissionAssertions.CheckLastWriteAdmissionAsync(fixture.Input, SpreadsheetConversionTests.Convert, limit);
    }

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var target = zip.CreateEntry(part).Open(); xml.Save(target); }
    private static Task Inspect(byte[] bytes, Action<string> inspect) => SpreadsheetOutputAssertions.Inspect(bytes, inspect);
}

public sealed class DateFormulaConversionTests
{
    [Fact]
    public async Task NamesRepeatsNestedDatesAndSourceIdentifiersShareOneCompilerWithoutCapture()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:named-expressions>
              <table:named-expression table:name="OdsOoxDateyear" table:expression="of:=2024"/>
              <table:named-expression table:name="Calendar" table:expression="of:=DATE(OdsOoxDateyear;2;29)"/>
            </table:named-expressions>
            <table:table table:name="Date"><table:table-row table:number-rows-repeated="2">
              <table:table-cell table:number-columns-repeated="2" table:formula="of:=DATE([.C1];1;DATE(1904;1;1))+Calendar" office:value-type="float" office:value="987.125"/>
              <table:table-cell office:value-type="float" office:value="2024"/>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var s = SpreadsheetPrintTests.S;
        var name = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName").Single(n => (string?)n.Attribute("name") == "Calendar");
        Assert.Contains("rawYear,OdsOoxDateyear,", name.Value, StringComparison.Ordinal);
        var cells = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c").Where(n => n.Element(s + "f") is not null).ToArray(); Assert.Equal(4, cells.Length);
        Assert.Single(cells.Select(n => n.Element(s + "f")?.Value).Distinct());
        Assert.All(cells, n => { Assert.Equal("987.125", n.Element(s + "v")?.Value); Assert.Contains("rawYear,C1,", n.Element(s + "f")?.Value ?? "", StringComparison.Ordinal); });
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("COUNTIF([.A1:.A2];1)")]
    [InlineData("SUMIF([.A1:.A2];1;[.B1:.B2])")]
    public async Task NestedMatchingKeepsTheRepeatedCellsNativeCalculationBinding(string nested)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=DATE(2024;1;" + nested + ")", "float", "987.125"); cell.SetAttributeValue("number-columns-repeated", "2");
        using var input = SpreadsheetFormulaTests.Input(cell, "table:number-rows-repeated=\"2\""); using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var s = SpreadsheetPrintTests.S; var cells = SpreadsheetFormulaTests.Cells(zip); Assert.Equal(4, cells.Length);
        foreach (var source in cells)
        { var f = source.Element(s + "f") ?? throw new InvalidDataException(); Assert.Equal("array", (string?)f.Attribute("t")); Assert.Equal((string?)source.Attribute("r"), (string?)f.Attribute("ref")); }
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EarlyTypedCalendarDependenciesRemainRejectedInBothOrders(bool dateFirst)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            var calendar = "<table:table-row><table:table-cell office:value-type=\"date\" office:date-value=\"1900-02-28\"/></table:table-row>";
            var calculation = "<table:table-row><table:table-cell table:formula=\"of:=DATE(2024;1;1)\" office:value-type=\"float\" office:value=\"987.125\"/></table:table-row>";
            using var input = SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Date\">" + (dateFirst ? calendar + calculation : calculation + calendar) + "</table:table>");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Contains("date-system-aware", error.Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("DATE()")]
    [InlineData("DATE(2024;1)")]
    [InlineData("DATE(2024;1;1;1)")]
    [InlineData("DATE(;1;1)")]
    public async Task ThreeNonemptyArgumentsAreRequired(string expression)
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
    [InlineData("DATE([.A1:.A2];1;1)")]
    [InlineData("DATE(2024;[.A:.B];1)")]
    public async Task DirectArrayArgumentsKeepDiagnosedLoss(string expression)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("null-year=\"1930\"", "year<30")]
    [InlineData("null-year=\"1950\"", "year<50")]
    [InlineData("null-year=\" +01930 \"", "year<30")]
    public async Task DeclaredNullYearsRetainDateWithoutLossPermission(string attribute, string threshold)
    {
        using var input = SpreadsheetStyleTests.Package("", "", "<table:calculation-settings table:" + attribute + "/>"
            + "<table:table table:name=\"Date\"><table:table-row><table:table-cell table:formula=\"of:=DATE(30;1;1)\" office:value-type=\"float\" office:value=\"987.125\"/></table:table-row></table:table>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics); Assert.Equal(0, budget.Current); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Contains(threshold, Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "f")).Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("epoch", "DATE(2024;1;1)")]
    [InlineData("null-year", "DATE(2024;1;1)")]
    [InlineData("epoch", "TODAY()")]
    [InlineData("epoch", "NOW()")]
    public async Task UnqualifiedCalendarsOmitDateFormulasAndKeepTheirCachesUnderLossPermission(string kind, string formula)
    {
        var settings = kind == "epoch" ? "<table:calculation-settings><table:null-date table:date-value=\"1904-01-01\"/></table:calculation-settings>"
            : "<table:calculation-settings table:null-year=\"10000\"/>";
        using var input = SpreadsheetStyleTests.Package("", "", settings + "<table:table table:name=\"Date\"><table:table-row><table:table-cell table:formula=\"of:=" + formula + "\" office:value-type=\"float\" office:value=\"987.125\"/></table:table-row></table:table>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(kind == "epoch" ? 1 : 2, sink.Diagnostics.Count);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        var ns = SpreadsheetPrintTests.S;
        Assert.Empty(sheet.Descendants(ns + "f"));
        Assert.Equal("987.125", Assert.Single(sheet.Descendants(ns + "v")).Value);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal(kind == "epoch" ? "1" : "0", (string?)book.Root?.Element(ns + "workbookPr")?.Attribute("date1904"));
    }

    [Theory]
    [InlineData("<table:calculation-settings table:null-year=\"0\"/>")]
    [InlineData("<table:calculation-settings table:null-year=\"-1930\"/>")]
    [InlineData("<table:calculation-settings table:null-year=\"19x\"/>")]
    [InlineData("<table:calculation-settings><table:null-date/><table:null-date/></table:calculation-settings>")]
    [InlineData("<table:calculation-settings><table:null-date table:value-type=\"float\"/></table:calculation-settings>")]
    [InlineData("<table:calculation-settings><table:null-date>payload</table:null-date></table:calculation-settings>")]
    [InlineData("<table:calculation-settings>payload</table:calculation-settings>")]
    public async Task InvalidCalendarSettingsFailEvenWhenOtherSettingsMayBeLost(string settings)
    {
        using var input = SpreadsheetStyleTests.Package("", "", settings + "<table:table table:name=\"Date\"/>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("length")]
    [InlineData("nesting")]
    public async Task NativeExpansionLengthAndFunctionDepthAreEnforced(string bound)
    {
        var expression = bound == "length" ? "DATE(2024;1;LEN(\"" + new string('x', 7800) + "\"))" : string.Concat(Enumerable.Repeat("ABS(", 60)) + "DATE(2024;1;1)" + new string(')', 60);
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), ""); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(0, budget.Current);
    }
}

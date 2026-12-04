using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class BusinessDayIntlFixture() : SemanticFeatureFixture(
    "business-day-intl.ods.xml", "features/business-day-intl-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetBusinessDayIntlIntentTests(BusinessDayIntlFixture fixture) : IClassFixture<BusinessDayIntlFixture>
{
    [Theory]
    [InlineData("F1", "INT(_xlpm.o.rawOffset)", "TRUNC(_xlpm.o.rawOffset)", "calculations")]
    [InlineData("F8", "{\"\"}", "{0}", "calculations")]
    [InlineData("F11", "rawWeek,D11,", "rawWeek,D26,", "calculations")]
    [InlineData("F13", "WORKDAY.INTL(_xlpm.o.origin,_xlpm.o.remaining,_xlpm.o.week)", "WORKDAY.INTL(_xlpm.o.origin,_xlpm.o.remaining,1)", "calculations")]
    [InlineData("F10", "754.25", "-1", "content")]
    public Task AliasesCheckRoundingRangedInputsAndCachesIndependently(string address, string authored, string replacement, string affected)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, address, authored, replacement, affected);
}

public sealed class SpreadsheetBusinessDayIntlTests
{
    [Fact]
    public async Task CalcWorkdayOffsetUsesTheWholeHolidayColumnAndSourceErrorOrder()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=COM.MICROSOFT.WORKDAY.INTL([.D2];[.E2];[.F2];[$Dates.$A$2:.$A$8])", "float", "45359"), "", "Dates");
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var f = Assert.Single(cell.Elements(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("array", f.Attribute("t")?.Value);
        Assert.Equal(cell.Attribute("r")?.Value, f.Attribute("ref")?.Value);
        Assert.Contains("SUMPRODUCT(IF(ISERROR('Dates'!$A$2:$A$8),'Dates'!$A$2:$A$8,0))", f.Value);
        Assert.Contains("IF(ISERROR(_xlpm.o.holidayError),_xlpm.o.holidayError,IF(ISERROR(_xlpm.o.week),_xlpm.o.week,"
            + "IF(ISERROR(_xlpm.o.offset),_xlpm.o.offset,IF(ISERROR(_xlpm.o.start)", f.Value);
        Assert.Contains("""
            SUBSTITUTE(SUBSTITUTE(_xlpm.o.rawWeek,"0",""),"1","")="",_xlpm.o.rawWeek<>"1111111"
            """, f.Value);
        Assert.Equal("45359", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.WORKDAY.INTL([.D2];[.E2];1;[.H2:.H8])")]
    [InlineData("COM.MICROSOFT.WORKDAY.INTL([.D2];[.E2];[.F2];[.H2:.I8])")]
    [InlineData("1+COM.MICROSOFT.WORKDAY.INTL([.D2];[.E2];[.F2];[.H2:.H8])")]
    [InlineData("WORKDAY([.D2];[.E2];[.H2:.H8])")]
    public async Task CalcWorkdayArrayCorrectionLeavesNeighboringShapesUnchanged(string expression)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "45359"), "");
        using var original = await SpreadsheetFormulaTests.Convert(source);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var prior = new ZipArchive(original);
        using var zip = new ZipArchive(output);
        Assert.Equal(Assert.Single(SpreadsheetFormulaTests.Cells(prior)).ToString(),
            Assert.Single(SpreadsheetFormulaTests.Cells(zip)).ToString());
    }

    [Fact]
    public async Task CalcWorkdayOffsetKeepsAnEditableWorkbookHolidayName()
    {
        using var source = NamedWorkdayInput("Holidays", nested: false, shadowed: false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var f = Assert.Single(cell.Elements(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("array", f.Attribute("t")?.Value);
        Assert.Equal(cell.Attribute("r")?.Value, f.Attribute("ref")?.Value);
        Assert.Contains("SUMPRODUCT(IF(ISERROR(Holidays),Holidays,0))", f.Value);
        Assert.Contains("WORKDAY.INTL(_xlpm.o.origin,_xlpm.o.remaining,_xlpm.o.week,", f.Value);
        Assert.Equal("45359", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        var workbook = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var name = Assert.Single(workbook.Descendants(SpreadsheetPrintTests.S + "definedName"));
        Assert.Null(name.Attribute("localSheetId"));
        Assert.Equal("'Dates'!$A$2:$A$8", name.Value);
    }

    [Theory]
    [InlineData(true, false, 8)]
    [InlineData(false, true, 8)]
    [InlineData(false, false, 205)]
    public async Task UnqualifiedWorkdayNamesKeepTheirDiagnosticAndCache(bool nested, bool shadowed, int nameLength)
    {
        using var source = NamedWorkdayInput(new string('H', nameLength), nested, shadowed);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("WORKDAY.INTL holidays require a numeric scalar, constant array or one worksheet range", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(output);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("45359", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
    }

    private static MemoryStream NamedWorkdayInput(string name, bool nested, bool shadowed)
        => BusinessDayHolidayInput("WORKDAY.INTL", name, nested, shadowed, name);

    private static MemoryStream BusinessDayHolidayInput(string function, string name, bool nested, bool shadowed,
        string holiday)
    {
        var definition = $"""
            <table:named-range table:name="{name}" table:cell-range-address="$Dates.$A$2:.$A$8"/>
            """;
        var shadow = shadowed ? $"<table:named-expressions>{definition}</table:named-expressions>" : "";
        var formula = $"COM.MICROSOFT.{function}([.D2];[.E2];[.F2];{holiday})";
        var source = SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Scores">
              <table:table-row>
                <table:table-cell table:formula="of:={(nested ? "1+" : "")}{formula}" office:value-type="float" office:value="45359"/>
              </table:table-row>
              {shadow}
            </table:table>
            <table:table table:name="Dates"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>{definition}</table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8</meta:generator>");
        return source;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CalcNetworkdaysIntlKeepsCountHolidayColumnsAndChecksTheWeekendAfterHolidays(bool useName)
    {
        const string reference = "'Dates'!$A$2:$A$8";
        var holiday = useName ? "Holidays" : "[$Dates.$A$2:.$A$8]";
        using var source = BusinessDayHolidayInput("NETWORKDAYS.INTL", "Holidays", nested: false, shadowed: false, holiday);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var f = Assert.Single(cell.Elements(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("array", f.Attribute("t")?.Value);
        Assert.Equal(cell.Attribute("r")?.Value, f.Attribute("ref")?.Value);
        Assert.Contains($"SUMPRODUCT(IF(ISERROR({(useName ? holiday : reference)}),", f.Value);
        Assert.Contains("IF(ISERROR(_xlpm.o.holidayError),_xlpm.o.holidayError,IF(ISERROR(_xlpm.o.week),_xlpm.o.week,"
            + "IF(ISERROR(_xlpm.o.end),_xlpm.o.end,IF(ISERROR(_xlpm.o.start)", f.Value);
        Assert.DoesNotContain("1111111", f.Value);
    }

    [Fact]
    public async Task RefusalAndCancellationRefundStorageForComposedAliases()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=COM.MICROSOFT.WORKDAY.INTL(EOMONTH(45351;0)+1;COM.MICROSOFT.NETWORKDAYS.INTL(45351;45352);[.D1];[.B2:.C5])",
            "float", "987.125"), "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.WORKDAY.INTL(45351;1;{0;0;0;0;0;1;1})")]
    [InlineData("COM.MICROSOFT.NETWORKDAYS.INTL(45351;45355;[.B1:.B2])")]
    [InlineData("COM.MICROSOFT.WORKDAY.INTL(45351;1;1;{\"3/1/2024\"})")]
    public async Task UnqualifiedInputsRequireLossPermission(string expression)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "567"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);

        input.Position = 0; output.SetLength(0); sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Empty(sheet.Descendants(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("567", Assert.Single(sheet.Descendants(SpreadsheetPrintTests.S + "v")).Value);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
    }
}

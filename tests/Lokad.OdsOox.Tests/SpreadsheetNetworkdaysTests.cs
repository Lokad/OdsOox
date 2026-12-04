namespace Lokad.OdsOox.Tests;

public sealed class NetworkdaysFixture() : SemanticFeatureFixture(
    "networkdays.ods.xml", "features/networkdays-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetNetworkdaysIntentTests(NetworkdaysFixture fixture) : IClassFixture<NetworkdaysFixture>
{
    [Theory]
    [InlineData("E4", "MIN(_xlpm.o.high,60)", "MIN(_xlpm.o.high,59)", "calculations")]
    [InlineData("E6", "INDEX($H$1:$N$1,1,2)", "INDEX($H$1:$N$1,1,6)", "calculations")]
    [InlineData("E10", "$D$10:$D$11", "$D$9:$D$11", "calculations")]
    [InlineData("E4", "987.5", "1", "content")]
    public Task LiveCalendarOperandsAndCacheHaveSeparateIntents(string address, string authored, string replacement, string affected)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, address, authored, replacement, affected);
}

public sealed class SpreadsheetNetworkdaysTests
{
    [Fact]
    public async Task CompilationRefundsStorageAfterRefusalAndCancellation()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=NETWORKDAYS(DATE(2024;1;1);EOMONTH(45351;0)+4;[.B2:.C5];[.D1:.J1])", "float", "987.125"), "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task CalcExplicitHolidayColumnKeepsOneResultAndChecksHolidayErrorsFirst()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=NETWORKDAYS([.B2];[.C2];[$Dates.$A$2:.$A$7])", "float", "13"), "", "Dates");
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new System.IO.Compression.ZipArchive(output);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var f = Assert.Single(cell.Elements(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("array", f.Attribute("t")?.Value);
        Assert.Equal(cell.Attribute("r")?.Value, f.Attribute("ref")?.Value);
        Assert.Contains("_xlpm.o.holidayError,SUMPRODUCT(IF(ISERROR('Dates'!$A$2:$A$7),'Dates'!$A$2:$A$7,0))", f.Value);
        Assert.Contains("IF(ISERROR(_xlpm.o.holidayError),_xlpm.o.holidayError,IF(ISERROR(_xlpm.o.end),_xlpm.o.end,IF(ISERROR(_xlpm.o.start)", f.Value);
        Assert.Equal("13", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
    }

    [Theory]
    [InlineData("1+NETWORKDAYS([.B2];[.C2];[.D2:.D7])")]
    [InlineData("NETWORKDAYS([.B2];[.C2];[.D2:.E7])")]
    [InlineData("NETWORKDAYS([.B2];[.C2];[.D2:.D7];{0;0;0;0;0;1;1})")]
    [InlineData("COM.MICROSOFT.NETWORKDAYS.INTL([.B2];[.C2];1;[.D2:.D7])")]
    public async Task CalendarArrayCorrectionKeepsPreviouslyMappedNeighboringShapesUnchanged(string expression)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "13"), "");
        using var prior = await SpreadsheetFormulaTests.Convert(source);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var control = new System.IO.Compression.ZipArchive(prior);
        using var zip = new System.IO.Compression.ZipArchive(output);
        var saved = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var previous = Assert.Single(SpreadsheetFormulaTests.Cells(control));
        Assert.Equal(previous.ToString(), saved.ToString());
    }

    private const string WorkbookHolidayColumn = """
        <table:named-range table:name="Holidays" table:cell-range-address="$Calendar.$A$1:.$A$3"/>
        """;

    [Fact]
    public async Task CalcWorkbookHolidayColumnKeepsItsEditableNameAndSingleResult()
    {
        using var source = NamedHolidayInput("NETWORKDAYS([.B2];[.C2];Holidays)", WorkbookHolidayColumn, "");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new System.IO.Compression.ZipArchive(output);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        var f = Assert.Single(cell.Elements(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("array", f.Attribute("t")?.Value);
        Assert.Equal(cell.Attribute("r")?.Value, f.Attribute("ref")?.Value);
        Assert.Contains("SUMPRODUCT(IF(ISERROR(Holidays),Holidays,0))", f.Value);
        Assert.Contains("IF(ISERROR(_xlpm.o.holidayError),_xlpm.o.holidayError,IF(ISERROR(_xlpm.o.end)", f.Value);
        Assert.Equal("6", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        var workbook = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var name = Assert.Single(workbook.Descendants(SpreadsheetPrintTests.S + "definedName"));
        Assert.Null(name.Attribute("localSheetId"));
        Assert.Equal("Holidays", name.Attribute("name")?.Value);
        Assert.Equal("'Calendar'!$A$1:$A$3", name.Value);
    }

    [Theory]
    [InlineData("NETWORKDAYS([.B2];[.C2];Holidays)", """<table:named-expression table:name="Holidays" table:expression="of:=1"/>""", "")]
    [InlineData("NETWORKDAYS([.B2];[.C2];Holidays)", """<table:named-range table:name="Holidays" table:cell-range-address="$Calendar.$A$1:.$B$3"/>""", "")]
    [InlineData("NETWORKDAYS([.B2];[.C2];Holidays)", WorkbookHolidayColumn, WorkbookHolidayColumn)]
    [InlineData("1+NETWORKDAYS([.B2];[.C2];Holidays)", WorkbookHolidayColumn, "")]
    public async Task UnqualifiedHolidayNamesKeepTheirCachedResultAndDiagnostic(string expression, string definition, string shadow)
    {
        using var source = NamedHolidayInput(expression, definition, shadow);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Contains("NETWORKDAYS holidays require a numeric scalar, constant array or one worksheet range", diagnostic.Message);
        using var zip = new System.IO.Compression.ZipArchive(output);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("6", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
    }

    [Theory]
    [InlineData(234, true)]
    [InlineData(235, false)]
    public async Task WorkbookHolidayNameUsesTheSerializedFormulaLengthLimit(int nameLength, bool admitted)
    {
        var name = new string('H', nameLength);
        using var source = NamedHolidayInput($"NETWORKDAYS([.B2];[.C2];{name})",
            WorkbookHolidayColumn.Replace("Holidays", name, StringComparison.Ordinal), "");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new System.IO.Compression.ZipArchive(output);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Equal("6", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        var f = cell.Element(SpreadsheetPrintTests.S + "f");
        if (admitted)
        {
            Assert.NotNull(f);
            Assert.Equal(8188, f.Value.Length);
            Assert.Empty(sink.Diagnostics);
        }
        else
        {
            Assert.Null(f);
            Assert.Contains("NETWORKDAYS holidays require a numeric scalar, constant array or one worksheet range",
                Assert.Single(sink.Diagnostics).Message);
        }
    }

    private static MemoryStream NamedHolidayInput(string formula, string definition, string shadow)
    {
        var local = shadow.Length == 0 ? "" : $"<table:named-expressions>{shadow}</table:named-expressions>";
        var source = SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Counts">
              <table:table-row>
                <table:table-cell table:formula="of:={formula}" office:value-type="float" office:value="6"/>
              </table:table-row>
              {local}
            </table:table>
            <table:table table:name="Calendar"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>{definition}</table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8</meta:generator>");
        return source;
    }

    [Theory]
    [InlineData("NETWORKDAYS(45351)", ConversionFailure.InvalidInput)]
    [InlineData("NETWORKDAYS(;45355)", ConversionFailure.InvalidInput)]
    [InlineData("NETWORKDAYS(45351;45355;{1;2|3})", ConversionFailure.InvalidInput)]
    [InlineData("NETWORKDAYS([.B1:.B2];45355)", ConversionFailure.UnsupportedContent)]
    [InlineData("NETWORKDAYS([.B1]~[.B2];45355)", ConversionFailure.UnsupportedContent)]
    [InlineData("NETWORKDAYS(45351;45355;[.B1]~[.B2])", ConversionFailure.UnsupportedContent)]
    [InlineData("NETWORKDAYS(45351;45355;[.B1];{0;0;0;0;0;1})", ConversionFailure.UnsupportedContent)]
    [InlineData("NETWORKDAYS(45351;45355;;[.B1:.B6])", ConversionFailure.UnsupportedContent)]
    public async Task UnsupportedShapesAndMalformedArgumentsAreDiagnosed(string expression, ConversionFailure failure)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "5"), "");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task LossPermissionKeepsTheSavedResultAndOmitsAnUnsupportedHolidayExpression()
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=NETWORKDAYS(45351;45355;[.B1]~[.B2])", "float", "17"), "");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new System.IO.Compression.ZipArchive(output);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Empty(sheet.Descendants(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("17", Assert.Single(sheet.Descendants(SpreadsheetPrintTests.S + "v")).Value);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
    }
}

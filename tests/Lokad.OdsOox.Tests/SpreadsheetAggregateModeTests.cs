using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAggregateModeTests
{
    [Theory]
    [InlineData("[.$D$2:.$E$5]", "$D$2:$E$5")]
    [InlineData("[.$D$2:.$D$2]", "$D$2:$D$2")]
    public async Task EntireOptionSixModeUsesATypedSampleAndStableDeletedRangeError(string authored, string data)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE(13;6;{authored})", "float", "-7"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("Expected a live MODE formula.");
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("-7", cell.Element(ns + "v")?.Value);
        Assert.Equal("IF(IFERROR(ISTEXT(_xlfn.BASE(2^53,2)),FALSE()),"
            + $"IF(ISREF({data}),_xlfn.AGGREGATE(13,6,INDEX({data},1,1):INDEX({data},ROWS({data}),COLUMNS({data}))),INDEX({{0}},2,1)),"
            + $"IF(ISREF({data}),IF(ROWS({data})*COLUMNS({data})>1048576,#VALUE!,"
            + $"IFERROR(MIN(_xlfn.MODE.MULT(IF(ISNUMBER({data})+ISLOGICAL({data}),{data}*1,\"\"))),#VALUE!)),INDEX({{0}},2,1)))",
            formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.AGGREGATE(13;7;[.D2:.D5])", "requires option 6")]
    [InlineData("ABS(COM.MICROSOFT.AGGREGATE(13;6;[.D2:.D5]))", "complete scalar worksheet formula")]
    [InlineData("COM.MICROSOFT.AGGREGATE(13;6;[.D2])", "explicit ordered rectangle")]
    [InlineData("COM.MICROSOFT.AGGREGATE(13;6;[.D2:.D5];[.E2:.E5])", "exactly one explicit same-sheet data rectangle")]
    public async Task OtherModeShapesKeepTheirSavedValueInLossyMode(string authored, string reason)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "-7"), "");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var strict = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, strict, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Contains(reason, error.Diagnostic.Message);

        source.Position = 0;
        sink.Diagnostics.Clear();
        using var lossy = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read, true);
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        Assert.Null(cell.Element(SpreadsheetFilterTests.S + "f"));
        Assert.Equal("-7", cell.Element(SpreadsheetFilterTests.S + "v")?.Value);
    }
}

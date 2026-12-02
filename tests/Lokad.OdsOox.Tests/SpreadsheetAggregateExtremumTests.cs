using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAggregateExtremumTests
{
    [Theory]
    [InlineData(4, "MAX", "[.$D$2:.$E$5]", "$D$2:$E$5")]
    [InlineData(5, "MIN", "[.$D$2:.$D$2]", "$D$2:$D$2")]
    public async Task EntireExtremumFormulaUsesTypedValuesAndOneArrayCell(
        int code, string reduction, string authored, string data)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE({code};6;{authored})", "float", "-7"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("Expected a live extremum formula.");
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("-7", cell.Element(ns + "v")?.Value);
        Assert.Equal("IF(IFERROR(ISTEXT(_xlfn.BASE(2^53,2)),FALSE()),"
            + $"_xlfn.AGGREGATE({code},6,INDEX({data},1,1):INDEX({data},ROWS({data}),COLUMNS({data}))),"
            + $"_xlfn.LET(_xlpm.agxsize,ROWS({data})*COLUMNS({data}),IF(_xlpm.agxsize>1048576,#VALUE!,"
            + $"IF(_xlpm.agxsize=1,IF(ISNUMBER({data})+ISLOGICAL({data}),{data}*1,0),"
            + $"{reduction}(IF(ISNUMBER({data})+ISLOGICAL({data}),{data}*1,\"\"))))))",
            formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.AGGREGATE(4;7;[.D2:.D5])", "require option 6")]
    [InlineData("ABS(COM.MICROSOFT.AGGREGATE(5;6;[.D2:.D5]))", "complete scalar worksheet formula")]
    public async Task UnsupportedExtremumContextKeepsItsSavedValueInLossyMode(string authored, string reason)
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

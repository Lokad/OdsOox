using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAggregateDispersionTests
{
    [Theory]
    [InlineData(7, "[.$D$2:.$E$5]", "$D$2:$E$5", false, true)]
    [InlineData(8, "[.$D$2:.$D$2]", "$D$2:$D$2", true, true)]
    [InlineData(10, "[.$D$2:.$E$5]", "$D$2:$E$5", false, false)]
    [InlineData(11, "[.$D$2:.$D$2]", "$D$2:$D$2", true, false)]
    [InlineData(7, "[.A2:.AMJ1025]", "A2:AMJ1025", false, true)]
    public async Task EntireOptionSixDispersionRetainsItsSampleAndNumericResult(int code, string authored,
        string reference, bool population, bool deviation)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE({code};6;{authored})", "float", "4.875"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("Expected a live dispersion formula.");
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("4.875", cell.Element(ns + "v")?.Value);
        Assert.Contains($"_xlfn.AGGREGATE({code},6,INDEX({reference},1,1):INDEX({reference},ROWS({reference}),COLUMNS({reference})))", formula.Value);
        Assert.Contains($"(ISNUMBER({reference})+ISLOGICAL({reference}))>0", formula.Value);
        Assert.Contains("_xlpm.aggm.mean,_xlfn.LET(_xlpm.agfrows,", formula.Value);
        Assert.Contains($"_xlpm.agfrows,ROWS({reference}),_xlpm.agfsize,_xlpm.agfrows*COLUMNS({reference})", formula.Value);
        Assert.Contains("IF(_xlpm.agfsize>1048576,#VALUE!,", formula.Value);
        Assert.Contains($"_xlpm.aggm.divisor,_xlpm.aggm.count{(population ? "," : "-1,")}", formula.Value);
        Assert.Contains(deviation ? "SQRT(_xlpm.aggm.units)/_xlpm.aggm.unit" :
            "_xlpm.aggm.units/_xlpm.aggm.unit/_xlpm.aggm.unit", formula.Value);
        Assert.Contains("IF(_xlpm.aggm.divisor<1,#DIV/0!", formula.Value);
        Assert.EndsWith(",INDEX({0},2,1)))", formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.AGGREGATE(7;7;[.D2:.D5])", "require option 6")]
    [InlineData("ABS(COM.MICROSOFT.AGGREGATE(8;6;[.D2:.D5]))", "require a complete scalar worksheet formula")]
    [InlineData("COM.MICROSOFT.AGGREGATE(10;6;[.D2])", "explicit ordered rectangle")]
    [InlineData("COM.MICROSOFT.AGGREGATE(11;6;[#REF!])", "explicit ordered rectangle")]
    [InlineData("COM.MICROSOFT.AGGREGATE(6;6;[.D2:.D5])", "STDEV (7), STDEVP (8), SUM (9), VAR (10), VARP (11)")]
    [InlineData("COM.MICROSOFT.AGGREGATE(10;6;[.A2:.AMJ1026])", "cannot project this data rectangle")]
    public async Task OtherDispersionProfilesRemainUnsupported(string authored, string reason)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "4.875"), "");
        using var target = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, target, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(),
            CancellationToken.None));
        Assert.Contains(reason, error.Diagnostic.Message);
    }
}

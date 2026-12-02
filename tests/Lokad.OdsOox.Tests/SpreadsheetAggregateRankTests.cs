using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAggregateRankTests
{
    [Theory]
    [InlineData(14, "[.$D$2:.$E$5]", "$D$2:$E$5")]
    [InlineData(15, "[.$D$2:.$D$2]", "$D$2:$D$2")]
    public async Task EntireRankFormulaUsesOneArrayCellAndKeepsBothReferences(int code, string authored, string data)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE({code};6;{authored};[.$F$1])", "float", "61"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("Expected a live rank formula.");
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("61", cell.Element(ns + "v")?.Value);
        Assert.Contains($"_xlfn.AGGREGATE({code},6,INDEX({data},1,1):INDEX({data},ROWS({data}),COLUMNS({data})),$F$1)", formula.Value);
        Assert.Contains($"_xlfn.AGGREGATE({code},6,IF(ISNUMBER({data})+ISLOGICAL({data}),{data}*1,#VALUE!),", formula.Value);
        Assert.Contains("_xlpm.agrk,$F$1", formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Fact]
    public async Task FullHeightRankChecksTheRoundedOrdinal()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=COM.MICROSOFT.AGGREGATE(15;6;[.D1:.D1048576];[.B1])", "float", "61"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var formula = SpreadsheetFormulaTests.Cells(zip).Single().Element(SpreadsheetFilterTests.S + "f")?.Value
            ?? throw new InvalidDataException("Expected a live rank formula.");
        Assert.Contains("IF(_xlpm.agrk*1<=1048577,MAX(0,_xlpm.agrk*1),0)", formula);
        Assert.Contains("IF(OR(_xlpm.agrsize>1048576,_xlpm.agrwhole<1,_xlpm.agrwhole>_xlpm.agrsize),#VALUE!", formula);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.AGGREGATE(14;7;[.D2:.D5];[.F1])", "require option 6")]
    [InlineData("1+COM.MICROSOFT.AGGREGATE(14;6;[.D2:.D5];[.F1])", "complete scalar worksheet formula")]
    [InlineData("COM.MICROSOFT.AGGREGATE(15;6;[.D2:.D5];[.F1])+1", "complete scalar worksheet formula")]
    [InlineData("ABS(COM.MICROSOFT.AGGREGATE(14;6;[.D2:.D5];[.F1]))", "complete scalar worksheet formula")]
    [InlineData("COM.MICROSOFT.AGGREGATE(14;6;[.D2:.D5];[.F1:.F1])", "direct rank cell")]
    public async Task UnsupportedRankContextKeepsItsSavedValueInLossyMode(string authored, string diagnostic)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "61"), "");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var strict = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, strict, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Contains(diagnostic, error.Diagnostic.Message);
        source.Position = 0;
        sink.Diagnostics.Clear();
        using var lossy = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read, true);
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        Assert.Null(cell.Element(SpreadsheetFilterTests.S + "f"));
        Assert.Equal("61", cell.Element(SpreadsheetFilterTests.S + "v")?.Value);
    }

    [Fact]
    public async Task GeneratedRankAndAuthoredMatrixKeepIndependentExtentsAndCaches()
    {
        using var source = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Ranks">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.AGGREGATE(14;6;[.D2:.D5];[.F1])"
                  office:value-type="float" office:value="30"/>
                <table:table-cell table:formula="of:={1;2|3;4}" table:number-matrix-columns-spanned="2"
                  table:number-matrix-rows-spanned="2" office:value-type="float" office:value="1"/>
                <table:table-cell office:value-type="float" office:value="2"/>
                <table:table-cell table:formula="of:=ABS(-7)" office:value-type="float" office:value="7"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell/>
                <table:table-cell office:value-type="float" office:value="3"/>
                <table:table-cell office:value-type="float" office:value="4"/>
              </table:table-row>
            </table:table>
            """);
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cells = SpreadsheetFormulaTests.Cells(zip).ToDictionary(cell => (string)cell.Attribute("r")!);
        Assert.Equal("A1", (string?)cells["A1"].Element(ns + "f")?.Attribute("ref"));
        Assert.Equal("B1:C2", (string?)cells["B1"].Element(ns + "f")?.Attribute("ref"));
        Assert.Equal("{1,2;3,4}", cells["B1"].Element(ns + "f")?.Value);
        Assert.Null(cells["D1"].Element(ns + "f")?.Attribute("t"));
        Assert.Equal("4", cells["C2"].Element(ns + "v")?.Value);
    }
}

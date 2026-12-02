using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAggregateTests
{
    [Theory]
    [InlineData("2;3", "2,3", "ISNUMBER", false)]
    [InlineData("3;6", "3,6", "AGGREGATE(3,6,INDEX", false)]
    [InlineData("9;4", "9,4", "ISLOGICAL", true)]
    [InlineData("9;7", "9,7", "ISLOGICAL", false)]
    public async Task RectangularReductionKeepsItsLiveExtentAndTypedProjection(string authored, string native, string reduction,
        bool keepsErrors)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE({authored};[.$D$2:.$E$5])", "float", "61"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var ns = SpreadsheetFilterTests.S;
        var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("Expected a live formula.");
        Assert.Null(formula.Attribute("t"));
        Assert.StartsWith($"IF(IFERROR(ISTEXT(_xlfn.BASE(2^53,2)),FALSE()),_xlfn.AGGREGATE({native},INDEX($D$2:$E$5,1,1):INDEX($D$2:$E$5,ROWS($D$2:$E$5),COLUMNS($D$2:$E$5))),", formula.Value);
        Assert.Contains("ROWS($D$2:$E$5)", formula.Value);
        Assert.Contains("COLUMNS($D$2:$E$5)", formula.Value);
        Assert.Contains("_xlfn.MAP(_xlfn.SEQUENCE(_xlpm.aggsize,1,0)", formula.Value);
        Assert.Contains("INDEX($D$2:$E$5,_xlpm.aggrow,_xlpm.aggcolumn):INDEX($D$2:$E$5,_xlpm.aggrow,_xlpm.aggcolumn)", formula.Value);
        Assert.DoesNotContain("OFFSET(", formula.Value);
        Assert.Contains(reduction, formula.Value);
        Assert.Equal(keepsErrors, formula.Value.Contains("MATCH(1,--ISERROR(_xlpm.aggdata),0)", StringComparison.Ordinal));
        Assert.Equal("61", cell.Element(ns + "v")?.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Theory]
    [InlineData("AGGREGATE(9;6;[.D2:.D5])", "Unsupported formula function")]
    [InlineData("COM.MICROSOFT.AGGREGATE([.D1];6;[.D2:.D5])", "literal AVERAGE")]
    [InlineData("COM.MICROSOFT.AGGREGATE(14;6;[.D2:.D5];2)", "direct rank cell")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;[.D1];[.D2:.D5])", "literal integer option")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;6.5;[.D2:.D5])", "literal integer option")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;6;[.D2:.D5];[.D8:.D9])", "exactly one")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;6;[.D2:.D5]*2)", "ordered rectangle")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;6;[.D2])", "ordered rectangle")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;6;[.D5:.D2])", "ordered rectangle")]
    [InlineData("COM.MICROSOFT.AGGREGATE(1;7;[.D2:.D5])", "AVERAGE requires option 6")]
    [InlineData("1+COM.MICROSOFT.AGGREGATE(1;6;[.D2:.D5])", "AVERAGE requires a complete")]
    [InlineData("COM.MICROSOFT.AGGREGATE(12;5;[.D2:.D5])", "MEDIAN requires option 6")]
    [InlineData("ABS(COM.MICROSOFT.AGGREGATE(12;6;[.D2:.D5]))", "MEDIAN requires a complete")]
    [InlineData("COM.MICROSOFT.AGGREGATE(17;7;[.D2:.D5];2)", "QUARTILE.INC requires option 6")]
    [InlineData("COM.MICROSOFT.AGGREGATE(17;6;[.D2:.D5];[.F1]+1)", "qualified quartile cell selector")]
    [InlineData("COM.MICROSOFT.AGGREGATE(17;6;[.D2:.D5];[.F1:.F1])", "qualified quartile cell selector")]
    [InlineData("COM.MICROSOFT.AGGREGATE(17;6;[.D2:.D5];IF(ISBLANK([.F1]);3;[.F1]))", "qualified quartile cell selector")]
    [InlineData("COM.MICROSOFT.AGGREGATE(17;6;[.D2:.D5];IF(ISBLANK([.F1]);3;[.F1])+0)", "qualified quartile cell selector")]
    [InlineData("COM.MICROSOFT.AGGREGATE(17;6;[#REF!];[.F1]+1)", "qualified quartile cell selector")]
    [InlineData("COM.MICROSOFT.AGGREGATE(18;6;#REF!;[.F1])", "ordered rectangle")]
    [InlineData("COM.MICROSOFT.AGGREGATE(16;6;[#REF!];[.F1]+0)", "saved sample requires")]
    [InlineData("COM.MICROSOFT.AGGREGATE(18;6;[#REF!];IF(ISBLANK([.F1]);0.5;[.F1]))", "saved sample requires")]
    [InlineData("COM.MICROSOFT.AGGREGATE(19;6;[#REF!];[.F1]+1)", "qualified scalar quartile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(17;6;#REF!;[.F1])", "ordered rectangle")]
    [InlineData("COM.MICROSOFT.AGGREGATE(17;6;[.D2:.D5];1.5)", "literal integer quartile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(17;6;[.D2:.D5];5)", "literal integer quartile")]
    [InlineData("1+COM.MICROSOFT.AGGREGATE(17;6;[.D2:.D5];3)", "QUARTILE.INC requires a complete")]
    [InlineData("COM.MICROSOFT.AGGREGATE(16;7;[.D2:.D5];0.5)", "PERCENTILE.INC requires option 6")]
    [InlineData("COM.MICROSOFT.AGGREGATE(18;6;[.D2:.D5])", "PERCENTILE.EXC requires option 6 and one")]
    [InlineData("COM.MICROSOFT.AGGREGATE(18;6;[.D2:.D5];[.F1:.F2])", "requires a qualified scalar percentile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(16;6;[.D2:.D5];IF(ISBLANK([.F1]);0.5;[.G1]))", "requires a qualified scalar percentile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(16;6;[.D2:.D5];IF(ISBLANK([.F1]);0.5;[.F1])+1)", "requires a qualified scalar percentile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(16;6;[.D2:.D5];ABS(IF(ISBLANK([.F1]);0.5;[.F1])))", "requires a qualified scalar percentile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(18;6;[.D2:.D5];IF(TRUE();0;IF(ISBLANK([.F1]);0.5;[.F1])))", "requires a qualified scalar percentile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(18;6;[.D2:.D5];0.5)+1", "PERCENTILE.EXC requires a complete")]
    [InlineData("COM.MICROSOFT.AGGREGATE(16;6;[.D2:.D5];)", "requires a qualified scalar percentile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(19;7;[.D2:.D5];2)", "QUARTILE.EXC requires option 6")]
    [InlineData("ABS(COM.MICROSOFT.AGGREGATE(19;6;[.D2:.D5];2))", "QUARTILE.EXC requires a complete")]
    [InlineData("COM.MICROSOFT.AGGREGATE(19;6;[.D2:.D5];[.F1]+1)", "qualified scalar quartile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(19;6;[.D2:.D5];[.F1:.F1]+0)", "qualified scalar quartile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(19;6;[.D2:.D5];IF(ISBLANK([.F1]);2;[.G1]))", "qualified scalar quartile")]
    [InlineData("COM.MICROSOFT.AGGREGATE(19;6;[.D2:.E1048576];2)", "within the XLSX vector height")]
    public async Task UnqualifiedReductionReportsItsLossAndRetainsItsCache(string formula, string diagnostic)
    {
        var cell = SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "61");
        var neighbor = SpreadsheetFormulaTests.Cell("of:=COM.MICROSOFT.AGGREGATE(9;6;[.D2:.D5])", "float", "62");
        using var input = SpreadsheetFormulaTests.Input([cell, neighbor], "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var strict = new MemoryStream();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, strict, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message);

        input.Position = 0;
        sink.Diagnostics.Clear();
        using var lossy = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(failure.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip);
        var ns = SpreadsheetFilterTests.S;
        Assert.Equal("61", cells[0].Element(ns + "v")?.Value);
        Assert.Null(cells[0].Element(ns + "f"));
        Assert.Contains("_xlfn.AGGREGATE(9,6,INDEX(D2:D5,1,1):INDEX(", cells[1].Element(ns + "f")?.Value);
    }

    [Theory]
    [InlineData("[.$D$2:.$D$2]", "$D$2:$D$2")]
    [InlineData("[.$D$2:.$E$5]", "$D$2:$E$5")]
    public async Task LiveInclusiveQuartileGuardsSelectorAndSampleIndependently(string authored, string data)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE(17;6;{authored};[.$F$1])", "float", "61"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = Assert.Single(cell.Elements(ns + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("61", cell.Element(ns + "v")?.Value);
        Assert.Contains($"IF(ISREF($F$1),IF(ISREF({data}),_xlfn.AGGREGATE(17,6,INDEX({data},1,1)", formula.Value);
        Assert.Contains("IF(ISERROR($F$1),$F$1,_xlfn.AGGREGATE(17,6,INDEX({0},2,1),$F$1))", formula.Value);
        Assert.Contains("IF(ISERROR(_xlpm.aqik),_xlpm.aqik,", formula.Value);
        Assert.Contains("MIN(5,MAX(0,_xlpm.aqik))", formula.Value);
        Assert.Contains("OR(SIGN(_xlpm.aqik)<0,_xlpm.aqiordinalwhole>4)", formula.Value);
        Assert.Contains("(_xlpm.aqicount-1)*_xlpm.aqiordinalwhole/4", formula.Value);
        Assert.Contains("IF(_xlpm.aqiordinalwhole=2,", formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Fact]
    public async Task AddZeroInclusiveQuartileGuardsTheSourceCellAndCoercesBeforeAdding()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=COM.MICROSOFT.AGGREGATE(17;6;[.$D$2:.$E$5];[.$F$1]+0)", "float", "61"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = Assert.Single(cell.Elements(ns + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("61", cell.Element(ns + "v")?.Value);
        Assert.Contains("IF(ISREF($F$1),IF(ISREF($D$2:$E$5),_xlfn.AGGREGATE(17,6,INDEX($D$2:$E$5,1,1)", formula.Value);
        Assert.Contains("IF(ISERROR($F$1+0),$F$1+0,_xlfn.AGGREGATE(17,6,INDEX({0},2,1),$F$1+0))", formula.Value);
        Assert.Contains("IF(ISREF($F$1),_xlfn.LET(_xlpm.aqiarg,$F$1,_xlpm.aqik,IF(ISTEXT(_xlpm.aqiarg)", formula.Value);
        Assert.Contains("_xlpm.aqiarg*1)+0,IF(ISERROR(_xlpm.aqik),_xlpm.aqik,", formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Theory]
    [InlineData("[.$F$1]", "$F$1", "")]
    [InlineData("[.$F$1]+0", "$F$1+0", "+0")]
    public async Task SavedInclusiveQuartileReferenceKeepsTheEditableOrdinal(string authored, string selector, string addition)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE(17;6;[#REF!];{authored})", "float", "61"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = Assert.Single(cell.Elements(ns + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("61", cell.Element(ns + "v")?.Value);
        Assert.Contains($"_xlfn.AGGREGATE(17,6,INDEX({{0}},2,1),{selector})", formula.Value);
        Assert.Contains($"_xlpm.aqiarg*1){addition},IF(ISERROR(_xlpm.aqik),INDEX({{0}},2,1),", formula.Value);
        Assert.Contains("IF(OR(SIGN(_xlpm.aqik)<0,_xlpm.aqiordinalwhole>4),#VALUE!,INDEX({0},2,1))", formula.Value);
        Assert.DoesNotContain("ISREF(", formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Fact]
    public async Task SavedInclusiveQuartileReferenceWithLiteralOrdinalRemainsAnErrorFormula()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=COM.MICROSOFT.AGGREGATE(17;6;[#REF!];0)", "float", "61"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(zip).Single().Elements(SpreadsheetFilterTests.S + "f"));
        Assert.Equal("INDEX({0},2,1)", formula.Value);
        Assert.Null(formula.Attribute("t"));
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Theory]
    [InlineData(16, "[.$F$1]", "$F$1", "ap", "$F$1", false)]
    [InlineData(18, "[.$F$1]", "$F$1", "ap", "$F$1", false)]
    [InlineData(19, "[.$F$1]+0", "$F$1+0", "aqe", "$F$1", true)]
    [InlineData(16, "1.25", "1.25", "ap", null, false)]
    [InlineData(18, "0", "0", "ap", null, false)]
    [InlineData(19, "4", "4", "aqe", null, false)]
    [InlineData(18, "NA()", "NA()", "ap", null, false)]
    public async Task SavedQuantilesPreserveTheirOwnOrdinalAndErrorRules(int code, string authored, string selector,
        string prefix, string? guardedCell, bool addZero)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE({code};6;[#REF!];{authored})", "float", "61"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(zip).Single().Elements(ns + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        const string referenceError = "INDEX({0},2,1)";
        const string firstBranch = "IF(IFERROR(ISTEXT(_xlfn.BASE(2^53,2)),FALSE()),";
        Assert.StartsWith(guardedCell is null ? firstBranch : $"IF(ISREF({guardedCell}),{firstBranch}", formula.Value);
        Assert.Contains($"_xlfn.AGGREGATE({code},6,{referenceError},{selector})", formula.Value);
        var value = $"_xlpm.{prefix}k";
        var expectedError = code == 16 ? referenceError : value;
        Assert.Contains($"IF(ISERROR({value}),{expectedError},", formula.Value);
        var invalid = code switch
        {
            16 => $"OR({value}<0,SIGN(STANDARDIZE({value},1,1))>0)",
            18 => $"OR({value}<=0,SIGN(STANDARDIZE({value},1,1))>=0)",
            _ => "OR(_xlpm.aqeordinalwhole<1,_xlpm.aqeordinalwhole>3)"
        };
        Assert.Contains($"IF({invalid},#VALUE!,{referenceError})", formula.Value);
        if (addZero) { Assert.Contains("_xlpm.aqearg*1)+0,IF(ISERROR(", formula.Value); }
        Assert.DoesNotContain("ROWS(", formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Fact]
    public async Task SavedQuantilesRequireTheSelectorCellOnTheFormulaWorksheet()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=COM.MICROSOFT.AGGREGATE(18;6;[#REF!];[Other.F1])", "float", "61"), "", "Other");
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Contains("saved sample requires a direct same-sheet selector", error.Message);
    }

    [Fact]
    public async Task MedianSelectsTwoCentralValuesOnlyForAnEvenSample()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=COM.MICROSOFT.AGGREGATE(12;6;[.$D$2:.$D$3])", "float", "-7"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("Expected a live reduction formula.");
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("-7", cell.Element(ns + "v")?.Value);
        const string data = "$D$2:$D$3";
        const string numeric = $"ISNUMBER({data})+ISLOGICAL({data})";
        Assert.Contains($"_xlfn.AGGREGATE(12,6,INDEX({data},1,1):INDEX({data},ROWS({data}),COLUMNS({data})))", formula.Value);
        Assert.Contains($"IF(_xlpm.agxsize=1,IF({numeric},{data}*1,#VALUE!),", formula.Value);
        Assert.Contains($"_xlpm.agxcount,SUMPRODUCT({numeric}),IF(_xlpm.agxcount=0,#VALUE!,", formula.Value);
        Assert.Contains($"_xlpm.agxvalues,IF({numeric},{data}*1,#VALUE!),", formula.Value);
        Assert.Contains("_xlpm.agxfirst,_xlfn.AGGREGATE(15,6,_xlpm.agxvalues,_xlpm.agxposition),"
            + "IF(MOD(_xlpm.agxcount,2),_xlpm.agxfirst,(_xlpm.agxfirst+_xlfn.AGGREGATE(15,6,_xlpm.agxvalues,_xlpm.agxposition+1))/2)",
            formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Fact]
    public async Task AverageKeepsOneColumnMajorFoldAndCountsZerosWithoutReplacingThePendingTerm()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=COM.MICROSOFT.AGGREGATE(1;6;[.$D$2:.$E$5])", "float", "2.5"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("Expected a live average formula.");
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("2.5", cell.Element(ns + "v")?.Value);
        const string data = "$D$2:$E$5";
        Assert.Contains($"IF(ISREF({data}),_xlfn.AGGREGATE(1,6,INDEX({data},1,1):INDEX({data},ROWS({data}),COLUMNS({data}))),ROWS({data}))", formula.Value);
        Assert.Equal(2, formula.Value.Split("_xlfn.REDUCE(", StringSplitOptions.None).Length);
        Assert.Contains("_xlfn.REDUCE(_xlfn.HSTACK(0,0,0,0),_xlfn.SEQUENCE(_xlpm.agfsize,1,0)", formula.Value);
        Assert.Contains($"ISBLANK(INDEX({data},MOD(_xlpm.agfi,_xlpm.agfrows)+1,INT(_xlpm.agfi/_xlpm.agfrows)+1))", formula.Value);
        Assert.Contains("IF(_xlpm.agfitem*1=0,_xlfn.HSTACK(_xlpm.agftotal,_xlpm.agferror,_xlpm.agflast,_xlpm.agfn+1)", formula.Value);
        Assert.Contains("IF(_xlpm.agfn=0,#DIV/0!,IF(_xlpm.agflast=0,0,", formula.Value);
        Assert.Contains("_xlpm.agfg,IF((_xlpm.agfa<1E-280)*(_xlpm.agfb<1E-280),POWER(2,128),1)", formula.Value);
        Assert.Contains("_xlpm.agft,IF(_xlpm.agfg=1,0,38),_xlpm.agfk,POWER(10,_xlpm.agfe+_xlpm.agft)*5E-15", formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task InclusiveQuartilesRetainTheirLiteralAndUseTheCorrectReduction(int quartile)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE(17;6;[.$D$2:.$D$2];{quartile})", "float", "-7"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("Expected a live quartile formula.");
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("-7", cell.Element(ns + "v")?.Value);
        const string data = "$D$2:$D$2";
        Assert.Contains($"_xlfn.AGGREGATE(17,6,INDEX({data},1,1):INDEX({data},ROWS({data}),COLUMNS({data})),{quartile})", formula.Value);
        Assert.Contains($"IF(_xlpm.aqtsize=1,IF(ISNUMBER({data})+ISLOGICAL({data}),{data}*1,#VALUE!),", formula.Value);
        if (quartile == 2)
        { Assert.Contains("IF(MOD(_xlpm.aqtcount,2),_xlpm.aqtfirst,(_xlpm.aqtfirst+", formula.Value); }
        else
        {
            Assert.Contains($"_xlpm.aqtrank,(_xlpm.aqtcount-1)*{quartile}/4", formula.Value);
            Assert.Contains("IF(_xlpm.aqtfrac=0,_xlpm.aqtfirst,_xlpm.aqtfirst+_xlpm.aqtfrac*STANDARDIZE(", formula.Value);
        }
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Theory]
    [InlineData(16, "0.5", "0.5")]
    [InlineData(18, "[.$F$1]", "$F$1")]
    [InlineData(18, "IF(ISBLANK([.$F$1]);0.5;[.$F$1])", "IF(ISBLANK($F$1),0.5,$F$1)")]
    [InlineData(16, "NA()", "NA()")]
    [InlineData(16, "TRUE()", "TRUE()")]
    [InlineData(18, "\"0.5\"", "\"0.5\"")]
    [InlineData(18, "1/3", "1/3")]
    public async Task PercentilesKeepTypedLiveSelectorsAndStructuralErrorOrder(int code, string authored, string selector)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE({code};6;[.$D$2:.$D$2];{authored})", "float", "-7"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("Expected a live percentile formula.");
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("-7", cell.Element(ns + "v")?.Value);
        const string data = "$D$2:$D$2";
        const string typed = $"ISNUMBER({data})+ISLOGICAL({data})";
        Assert.Contains($"IF(ISREF({data}),_xlfn.AGGREGATE({code},6,INDEX({data},1,1):INDEX({data},ROWS({data}),COLUMNS({data})),{selector}),"
            + $"_xlfn.AGGREGATE({code},6,{data},{selector}))", formula.Value);
        Assert.Contains($"_xlpm.aparg,{selector},_xlpm.apk,IF(ISTEXT(_xlpm.aparg)", formula.Value);
        Assert.Contains("IF(ISERROR(_xlpm.apk),_xlpm.apk,IF(OR(_xlpm.apk<", formula.Value);
        Assert.Contains($"#VALUE!,IF(NOT(ISREF({data})),#REF!,", formula.Value);
        Assert.Contains($"_xlpm.apcount,SUMPRODUCT({typed})", formula.Value);
        Assert.Contains($"_xlpm.apvals,IF({typed},{data}*1,#VALUE!)", formula.Value);
        Assert.Contains("_xlpm.apordinalwhole,", formula.Value);
        Assert.Contains("AGGREGATE(15,6,_xlpm.apvals,_xlpm.apordinalwhole+1)", formula.Value);
        Assert.Contains("_xlpm.apsize>1048576", formula.Value);
        Assert.Contains(code == 16 ? "IF(_xlpm.apfrac<=0," : "IF(_xlpm.apfrac=0,", formula.Value);
        Assert.Equal(code == 18, formula.Value.Contains("SIGN(STANDARDIZE(_xlpm.aprank,_xlpm.apcount,1))>0", StringComparison.Ordinal));
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Theory]
    [InlineData("1.75", "1.75", "1.75", false)]
    [InlineData("[.$F$1]", "$F$1", "$F$1", false)]
    [InlineData("IF(ISBLANK([.$F$1]);2;[.$F$1])", "IF(ISBLANK($F$1),2,$F$1)", "IF(ISBLANK($F$1),2,$F$1)", false)]
    [InlineData("[.$F$1]+0", "$F$1+0", "$F$1", true)]
    [InlineData("\"2.25\"", "\"2.25\"", "\"2.25\"", false)]
    [InlineData("1/0", "1/0", "1/0", false)]
    public async Task ExclusiveQuartilesKeepTheirSelectorAndDistinguishTheMedianFromEdgeRanks(string authored, string selector,
        string operand, bool addZero)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            $"of:=COM.MICROSOFT.AGGREGATE(19;6;[.$D$2:.$D$2];{authored})", "float", "-7"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var ns = SpreadsheetFilterTests.S;
        var cell = SpreadsheetFormulaTests.Cells(zip).Single();
        var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("Expected a live quartile formula.");
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Equal("-7", cell.Element(ns + "v")?.Value);
        const string data = "$D$2:$D$2";
        Assert.Contains($"IF(ISREF({data}),_xlfn.AGGREGATE(19,6,INDEX({data},1,1):INDEX({data},ROWS({data}),COLUMNS({data})),{selector}),"
            + $"_xlfn.AGGREGATE(19,6,{data},{selector}))", formula.Value);
        Assert.Contains($"_xlpm.aqearg,{operand},_xlpm.aqek,IF(ISTEXT(_xlpm.aqearg)", formula.Value);
        Assert.Contains($"_xlpm.aqearg*1){(addZero ? "+0" : "")},IF(ISERROR(_xlpm.aqek),_xlpm.aqek,", formula.Value);
        Assert.Contains("_xlpm.aqesafe,MIN(4,MAX(0,_xlpm.aqek))", formula.Value);
        Assert.Contains($"IF(OR(_xlpm.aqeordinalwhole<1,_xlpm.aqeordinalwhole>3),#VALUE!,IF(NOT(ISREF({data})),#REF!,", formula.Value);
        Assert.Contains("_xlpm.aqesize>1048576", formula.Value);
        Assert.Contains("_xlpm.aqesize=1,IF(_xlpm.aqeordinalwhole=2,", formula.Value);
        Assert.Contains("IF(MOD(_xlpm.aqecount,2),_xlpm.aqelower,(_xlpm.aqelower+_xlfn.AGGREGATE(15,6,_xlpm.aqevalues,_xlpm.aqecenter+1))/2)", formula.Value);
        Assert.Contains("(_xlpm.aqecount+1)*_xlpm.aqeordinalwhole/4", formula.Value);
        Assert.Contains("IF(_xlpm.aqefrac=0,_xlpm.aqefirst,_xlpm.aqefirst+_xlpm.aqefrac*STANDARDIZE(", formula.Value);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Fact]
    public async Task RepeatedPercentileSelectorObeysTheExpandedFormulaBound()
    {
        var selector = "0.5" + string.Concat(Enumerable.Repeat("+0", 1350));
        var expression = $"of:=COM.MICROSOFT.AGGREGATE(16;6;[.D2:.E5];{selector})";
        Assert.True(expression.Length < 8192);
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(expression, "float", "61"), "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Contains("8192-character bound", error.Diagnostic.Message);
    }

    [Fact]
    public async Task ExplicitSingletonRetainsAreaSemanticsInBothBranches()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=COM.MICROSOFT.AGGREGATE(3;2;[.D2:.D2])", "float", "0"), "");
        using var target = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read, true);
        var formula = SpreadsheetFormulaTests.Cells(zip).Single().Element(SpreadsheetFilterTests.S + "f")?.Value
            ?? throw new InvalidDataException("Expected a live singleton formula.");
        Assert.Contains("_xlfn.AGGREGATE(3,2,INDEX(D2:D2,1,1):INDEX(D2:D2,ROWS(D2:D2),COLUMNS(D2:D2)))", formula);
        Assert.Contains("_xlfn.AGGREGATE(3,2,INDEX(D2:D2,_xlpm.aggrow,_xlpm.aggcolumn):INDEX(D2:D2,_xlpm.aggrow,_xlpm.aggcolumn))", formula);
        await SpreadsheetFormulaTests.Validate(target);
    }

    [Fact]
    public async Task ExpandedWorksheetFormulaRetainsTheNativeCharacterLimit()
    {
        const string aggregate = "of:=COM.MICROSOFT.AGGREGATE(9;4;[.D2:.E5])";
        var suffix = string.Concat(Enumerable.Repeat("+1", 3900));
        Assert.True(aggregate.Length + suffix.Length < 8192);
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            aggregate + suffix, "float", "61"), "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Contains("8192-character bound", error.Diagnostic.Message);
    }

    [Fact]
    public async Task RectangleBoundUsesActualPositionsRatherThanTheReferenceText()
    {
        using var admitted = SpreadsheetFormulaTests.Input(
            SpreadsheetFormulaTests.Cell("of:=COM.MICROSOFT.AGGREGATE(2;0;[.D1:.E524288])", "float", "0"), "");
        using var output = await SpreadsheetFormulaTests.Convert(admitted);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Contains("IF(_xlpm.aggsize>1048576,#VALUE!", SpreadsheetFormulaTests.Cells(zip).Single()
            .Element(SpreadsheetFilterTests.S + "f")?.Value);

        using var oversized = SpreadsheetFormulaTests.Input(
            SpreadsheetFormulaTests.Cell("of:=COM.MICROSOFT.AGGREGATE(2;0;[.D1:.E524289])", "float", "0"), "");
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            oversized, strict, new(UnsupportedContentHandling.Strict), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("vector height", failure.Diagnostic.Message);
    }
}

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
    [InlineData("COM.MICROSOFT.AGGREGATE([.D1];6;[.D2:.D5])", "literal COUNT")]
    [InlineData("COM.MICROSOFT.AGGREGATE(14;6;[.D2:.D5];2)", "direct rank cell")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;[.D1];[.D2:.D5])", "literal integer option")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;6.5;[.D2:.D5])", "literal integer option")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;6;[.D2:.D5];[.D8:.D9])", "exactly one")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;6;[.D2:.D5]*2)", "ordered rectangle")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;6;[.D2])", "ordered rectangle")]
    [InlineData("COM.MICROSOFT.AGGREGATE(9;6;[.D5:.D2])", "ordered rectangle")]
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

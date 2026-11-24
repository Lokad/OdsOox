using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class ModeFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("MODE(6;2;6;2)", "MIN(_xlfn.MODE.MULT(6,2,6,2))")]
    [InlineData("MODE(0;;9)", "MIN(_xlfn.MODE.MULT(0,0,9))")]
    [InlineData("MODE([.A2:.D2])", "A2:D2")]
    [InlineData("MODE([.A2:.B3])", "_xlfn.SEQUENCE(")]
    [InlineData("MODE([.A2:.B2]~[.C2:.D2])", "C2:D2")]
    [InlineData("MODE({0;FALSE|\"0\";3})", "{0,FALSE;\"0\",3}")]
    [InlineData("MODE(IF([.A2:.D2]=6;\"skip\";2))", "IF(A2:D2=6,\"skip\",2)")]
    [InlineData("MODE(MODE(6;2;6;2);2;9)", "MIN(_xlfn.MODE.MULT(6,2,6,2))")]
    public async Task ModeRemainsLiveWithAOneCellResultAndItsSavedCache(string source, string operand)
    {
        using var input = Input(Cell("of:=" + source, "float", "123"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("123", cell.Element(S + "v")?.Value);
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("MIN(_xlfn.MODE.MULT(", formula.Value, StringComparison.Ordinal);
        Assert.Contains(operand, formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyModeCallIsMalformed()
    {
        using var input = Input(Cell("of:=MODE()", "float", "123"), "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task ModePacks255LiteralsIntoOneNativeSample()
    {
        var arguments = string.Join(';', Enumerable.Repeat("6;2", 127)) + ";9";
        using var input = Input(Cell("of:=MODE(" + arguments + ")", "float", "2"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(Cells(zip)).Element(S + "f")?.Value;
        Assert.Equal("MIN(_xlfn.MODE.MULT({" + arguments.Replace(';', ',') + "}))", formula);
    }
}

using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class XorFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("XOR(0;;TRUE())", "MOD(")]
    [InlineData("XOR([.A2:.E2])", "SUMPRODUCT(")]
    [InlineData("XOR([.A2:.E2]+0)", "INDEX(A2:E2,")]
    [InlineData("XOR([.A2:.B3])", "_xlfn.AGGREGATE(")]
    [InlineData("XOR([.A2:.B2]~[.C2:.D2])", "C2:D2")]
    [InlineData("XOR({TRUE;\"TRUE\"|FALSE;3})", "{TRUE,\"TRUE\";FALSE,3}")]
    [InlineData("XOR(INDEX([.A2:.E2];1;2))", "INDEX(A2:E2,1,2)")]
    [InlineData("XOR(1;\"TRUE\")", "#VALUE!")]
    public async Task XorKeepsLiveOperandsAndTheSavedLogicalCache(string source, string operand)
    {
        using var input = Input(Cell("of:=" + source, "boolean", "true"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("b", (string?)cell.Attribute("t"));
        Assert.Equal("1", cell.Element(S + "v")?.Value);
        Assert.Null(formula.Attribute("t"));
        Assert.Contains(operand, formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyXorCallIsMalformed()
    {
        using var input = Input(Cell("of:=XOR()", "boolean", "true"), "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task XorAccepts255NumericArguments()
    {
        var arguments = string.Join(';', Enumerable.Repeat("1", 255));
        using var input = Input(Cell("of:=XOR(" + arguments + ")", "boolean", "true"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Contains("765", Assert.Single(Cells(zip)).Element(S + "f")?.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task XorProjectsOrdinaryArithmeticAlongsideAnArrayArgument()
    {
        using var input = Input(Cell("of:=XOR(SUMPRODUCT([.A2:.E2]);[.A2:.E2]+0)", "boolean", "true"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Assert.Single(Cells(zip)).Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("INDEX(A2:E2,", formula.Value, StringComparison.Ordinal);
    }
}

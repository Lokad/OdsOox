using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class ZTestFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task ARepeatedUnionIncludesEachSampleAreaOccurrence()
    {
        var formula = await Formula("ZTEST([.A2:.A4]~[.B2:.B4]~[.A2:.A4];2)");
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal(3, formula.Value.Split("A2:A4", StringSplitOptions.None).Length);
        Assert.Equal(2, formula.Value.Split("B2:B4", StringSplitOptions.None).Length);
        Assert.Contains("SUMSQ(", formula.Value);
        Assert.Contains("_xlfn.NORM.S.DIST(-", formula.Value);
        Assert.Equal("0.25", (string?)formula.Parent?.Element(S + "v"));
    }

    [Fact]
    public async Task ARangeInOrdinarySampleArithmeticUsesTheFormulaCellIntersection()
    {
        var formula = await Formula("ZTEST([.A2:.A4]+1;3;2)");
        Assert.Contains("ROW()-ROW(", formula.Value);
        Assert.Contains("INDEX(A2:A4,", formula.Value);
    }

    [Fact]
    public async Task TwoZTestsShareOneScopeInWorksheetArithmetic()
    {
        var formula = await Formula("ZTEST([.A2:.A4];2)+COM.MICROSOFT.Z.TEST([.B2:.B4];3;1)");
        const string let = "_xlfn.LET(";
        Assert.StartsWith(let, formula.Value);
        Assert.DoesNotContain(let, formula.Value[let.Length..]);
        Assert.Equal(3, formula.Value.Split("_xlfn.NORM.S.DIST(", StringSplitOptions.None).Length);
    }

    private static async Task<XElement> Formula(string source)
    {
        using var input = Input(Cell("of:=" + source, "float", "0.25"), "");
        using var output = await Convert(input);
        await Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(package), candidate => candidate.Element(S + "f") is not null);
        return Assert.IsType<XElement>(cell.Element(S + "f"));
    }
}

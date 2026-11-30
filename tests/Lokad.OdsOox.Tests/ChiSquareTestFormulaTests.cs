using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class ChiSquareTestFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task AChiSquareTestRetainsSubnormalExpectedLiteralsAndTheSavedProbability()
    {
        const string source = "COM.MICROSOFT.CHISQ.TEST({1;TRUE();3};{1E-308;2;3})";
        using var input = Input(Cell("of:=" + source, "float", "0.25"), "");
        using var output = await Convert(input);
        await Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(package), candidate => candidate.Element(S + "f") is not null);
        var formula = cell.Element(S + "f");
        Assert.NotNull(formula);
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("{1,TRUE,3}", formula.Value);
        Assert.Contains("1E-308", formula.Value);
        Assert.Contains("FALSE(),IFERROR(SIGN(", formula.Value);
        Assert.Equal("0.25", (string?)cell.Element(S + "v"));
    }

    [Fact]
    public async Task TwoChiSquareTestsShareOneScopeInWorksheetArithmetic()
    {
        const string source = "LEGACY.CHITEST([.A2:.A4];[.B2:.B4])+COM.MICROSOFT.CHISQ.TEST([.C2:.C4];[.D2:.D4])";
        using var input = Input(Cell("of:=" + source, "float", "0.25"), "");
        using var output = await Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(package), candidate => candidate.Element(S + "f") is not null);
        var formula = (string?)cell.Element(S + "f");
        Assert.NotNull(formula);
        Assert.StartsWith("_xlfn.LET(", formula);
        Assert.DoesNotContain("_xlfn.LET(", formula["_xlfn.LET(".Length..]);
        Assert.Equal(3, formula.Split("CHIDIST(", StringSplitOptions.None).Length);
    }
}

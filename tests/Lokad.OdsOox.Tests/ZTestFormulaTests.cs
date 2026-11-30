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

    [Fact]
    public async Task ARepeatedNamedSheetSpanKeepsItsNameAndReusesItsSample()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="First">
              <table:table-row>
                <table:table-cell table:formula="of:=ZTEST(Span_Sample~Span_Sample;3;1)" office:value-type="float" office:value="0.25"/>
              </table:table-row>
            </table:table>
            <table:table table:name="Last"/>
            <table:named-expressions>
              <table:named-range table:name="Span_Sample" table:base-cell-address="$First.$A$1" table:cell-range-address="$First.$B$1:$Last.$B$3"/>
            </table:named-expressions>
            """);
        using var output = await Convert(input);
        await Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(Assert.Single(Cells(package)).Element(S + "f"));
        Assert.Equal(2, formula.Value.Split("_xlfn.HSTACK(Span_Sample)", StringSplitOptions.None).Length);
        Assert.Equal(2, formula.Value.Split("SMALL(Span_Sample,", StringSplitOptions.None).Length);
        var name = Assert.Single(Read(package, "xl/workbook.xml").Descendants(S + "definedName"));
        Assert.Equal("'First:Last'!$B$1:$B$3", name.Value);
    }

    [Fact]
    public async Task AConditionalUnionMemberChecksItsReferenceInTheSampleScope()
    {
        var formula = await Formula("ZTEST([.A2:.A4]~IF([.B1]>2;[.B2:.B4];7);2;3)");
        const string let = "_xlfn.LET(";
        Assert.StartsWith(let, formula.Value);
        Assert.DoesNotContain(let, formula.Value[let.Length..]);
        Assert.Contains(",TRUE(),FALSE())", formula.Value);
    }

    [Theory]
    [InlineData("ZTEST([.A2:.A4];0;1)+ZTEST([.A2:.A4];0;1)")]
    [InlineData("ZTEST([.A2:.A4];0;1)+ZTEST([.B2:.B4];0;1)")]
    public async Task TwoSuppliedDeviationTestsFitWithOneExactAccumulator(string source)
    {
        var formula = await Formula(source);
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Equal(3, formula.Value.Split("FREQUENCY(", StringSplitOptions.None).Length);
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

using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDelimiterFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("TEXTBEFORE")]
    [InlineData("TEXTAFTER")]
    public async Task ResolvesNegativeInstancesFromForwardMatches(string function)
    {
        var formula = await Formula("COM.MICROSOFT." + function + "([.D1];[.D2];-1)");
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("D1", formula.Value, StringComparison.Ordinal);
        Assert.Contains("D2", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn." + function + "(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("NOT(ISNA(_xlfn.TEXTAFTER(", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RectangularDelimitersUseAuthoredColumnOrder()
    {
        var formula = await Formula("""COM.MICROSOFT.TEXTBEFORE("leftabrightabaend";IF([.D1]>0;{"x";"ab"|"a";"z"};{"a";"ab"});2)""");
        Assert.Contains("""{"x","ab";"a","z"}""", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.TOROW(", formula.Value, StringComparison.Ordinal);
        Assert.Contains(",0,TRUE())", formula.Value, StringComparison.Ordinal);
        Assert.Contains("MATCH(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.CHOOSEROWS(", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WorksheetDelimitersPreserveTheOriginalRange()
    {
        var formula = await Formula("""COM.MICROSOFT.TEXTAFTER("a:b/c";[.D2:.E3];[.G1];[.G2];;[.G3])""");
        Assert.Contains("D2:E3", formula.Value, StringComparison.Ordinal);
        Assert.Contains("G1", formula.Value, StringComparison.Ordinal);
        Assert.Contains("G2", formula.Value, StringComparison.Ordinal);
        Assert.Contains("G3", formula.Value, StringComparison.Ordinal);
        Assert.Contains("ISTEXT(", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ScalarOccurrenceRangeUsesTheFormulaCellForIntersection()
    {
        var formula = await Formula("""COM.MICROSOFT.TEXTAFTER("a:b:c";":";[.A2:.C2])""");
        Assert.Contains("COLUMN()-COLUMN(INDEX(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("A2:C2", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyTextKeepsTheLiveMissingDelimiterResult()
    {
        var formula = await Formula("""COM.MICROSOFT.TEXTBEFORE("abc")""");
        Assert.Contains(""""abc"""", formula.Value, StringComparison.Ordinal);
        Assert.Contains("NA()", formula.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.TEXTAFTER()", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.TEXTAFTER(\"a\";\":\";1;0;0;\"x\";1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.TEXTBEFORE({\"a:b\"|\"c:d\"};\":\")", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.TEXTBEFORE(\"a:b\";[.$D$1:$Other.$D$2])", ConversionFailure.UnsupportedContent)]
    public async Task ValidatesArityAndScalarControls(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }

    private static async Task<XElement> Formula(string source)
    {
        XElement? formula = null;
        using var input = Input(Cell("of:=" + source, "string", "stored"), "");
        await SpreadsheetCommentTests.Check(input,
            zip => formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f")));
        return Assert.IsType<XElement>(formula);
    }
}

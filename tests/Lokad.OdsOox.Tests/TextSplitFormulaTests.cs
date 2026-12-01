using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextSplitFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task KeepsAuthoredArrayGeometryAndLivePadding()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.TEXTSPLIT(&quot;a,b/c/d,e,f&quot;;&quot;,&quot;;&quot;/&quot;;;;[.G1])"
                  table:number-matrix-columns-spanned="5" table:number-matrix-rows-spanned="4"
                  office:value-type="string" office:string-value="a"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("A1:E4", (string?)formula.Attribute("ref"));
            Assert.Contains("_xlfn.WRAPROWS(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("G1", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task UsesBothWorksheetDelimiterRanges()
    {
        var formula = await Formula(Cell("of:=COM.MICROSOFT.TEXTSPLIT([.F1];[.G1:.H2];[.I1:.J2])", "string", "alpha"));
        Assert.Contains("F1", formula.Value, StringComparison.Ordinal);
        Assert.Contains("G1:H2", formula.Value, StringComparison.Ordinal);
        Assert.Contains("I1:J2", formula.Value, StringComparison.Ordinal);
        Assert.InRange(formula.Value.Length, 1, 8192);
    }

    [Theory]
    [InlineData("[.G1:.G2]", "", true)]
    [InlineData("", "[.G1:.G2]", false)]
    public async Task PlacesASingleAxisInItsAuthoredOrientation(string columnDelimiter, string rowDelimiter, bool horizontal)
    {
        var formula = await Formula(Cell($"""of:=COM.MICROSOFT.TEXTSPLIT("left::right";{columnDelimiter};{rowDelimiter})""", "string", "left"));
        Assert.Equal(horizontal, formula.Value.Contains("TRANSPOSE(", StringComparison.Ordinal));
        Assert.DoesNotContain("WRAPROWS(", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetainsComputedMatrixThroughAnIndexConsumer()
    {
        var formula = await Formula(Cell("""of:=INDEX(COM.MICROSOFT.TEXTSPLIT("a,b/c,d";",";"/");2;2)""", "string", "d"));
        Assert.Contains("INDEX(", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.WRAPROWS(", formula.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RepeatedFormulasHaveIndependentBindings()
    {
        const string source = """of:=COM.MICROSOFT.TEXTSPLIT("alpha[beta]/gamma[delta]";{"[";"]"};"/")""";
        using var input = Input(new[] { Cell(source, "string", "alpha"), Cell(source, "string", "alpha") }, "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formulas = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f").Select(f => f.Value).ToArray();
            Assert.Equal(2, formulas.Length);
            Assert.Equal(formulas[0], formulas[1]);
            Assert.Contains("CHAR(91)", formulas[0], StringComparison.Ordinal);
            Assert.Contains("CHAR(93)", formulas[0], StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("COM.MICROSOFT.TEXTSPLIT()", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.TEXTSPLIT(\"a\";;;;;;1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.TEXTSPLIT({\"a,b\"|\"c,d\"};\",\")", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.TEXTSPLIT(\"a,b\";[.$D$1:$Other.$D$2])", ConversionFailure.UnsupportedContent)]
    public async Task ValidatesArityAndOperandShape(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }

    private static async Task<XElement> Formula(XElement source)
    {
        XElement? formula = null;
        using var input = Input(source, "");
        await SpreadsheetCommentTests.Check(input,
            zip => formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f")));
        return Assert.IsType<XElement>(formula);
    }
}

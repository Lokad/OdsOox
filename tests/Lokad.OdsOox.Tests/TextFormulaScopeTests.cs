using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class TextFormulaScopeTests
{
    [Fact]
    public async Task ComposesConditionalTextAndNumericOffsetWithALogicalResult()
    {
        const string authored = "EXACT(MID(IF([.A1]>3;\"x🍑😀a\";\"x🍑a\");[.A1]-IF([.A1]>3;4;0);1);IF([.A1]>3;\"😀\";\"🍑\"))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "boolean", "true"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.StartsWith("(_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains("EXACT(MID(", formula, StringComparison.Ordinal);
            Assert.Contains("A1-(IF(", formula, StringComparison.Ordinal);
            Assert.EndsWith(")*1=1)", formula, StringComparison.Ordinal);
            Assert.Equal("b", cell.Attribute("t")?.Value);
            Assert.Equal("1", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Theory]
    [InlineData("LEFT(IF([.A1]>3;\"🍑x\";\"😀y\");1)&RIGHT(IF([.A1]>3;\"xaa\";\"ybb\");2)", ")&(RIGHT(")]
    [InlineData("SUM(LEN(IF([.A1]>3;\"a\";\"bc\"));LEN(IF([.A1]>3;\"xyz\";\"p\")))", "SUM(LEN(")]
    public async Task EagerTextConsumersCanShareSiblingScopes(string authored, string calculation)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "42"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f")).Value;
            Assert.StartsWith("_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.Equal(2, formula.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains(calculation, formula, StringComparison.Ordinal);
        });
    }
}

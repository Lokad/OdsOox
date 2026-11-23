using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Theory]
    [InlineData("(", ")", "( { a over b } )")]
    [InlineData("[", "]", "[ { a over b } ]")]
    [InlineData("{", "}", "lbrace { a over b } rbrace")]
    public async Task FixedFenceRetainsItsEdgesAndGroupedFraction(string open, string close, string notation)
    {
        using var source = OperatorInput("<mrow>" + FixedEdge(open, "prefix") + Fraction("a", "b") + FixedEdge(close, "postfix") + "</mrow>", notation);
        var delimiter = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "d"));
        var properties = delimiter.Element(Math + "dPr");
        Assert.Equal(open, (string?)properties?.Element(Math + "begChr")?.Attribute(Math + "val"));
        Assert.Equal(close, (string?)properties?.Element(Math + "endChr")?.Attribute(Math + "val"));
        Assert.Equal("0", (string?)properties?.Element(Math + "grow")?.Attribute(Math + "val"));
        Assert.Equal("ab", delimiter.Element(Math + "e")?.Element(Math + "f")?.Value);
    }

    [Fact]
    public async Task NestedFencesKeepTheGrowthOfEachPair()
    {
        var inner = "<mrow>" + Operator("[", "prefix") + Fraction("a", "b") + Operator("]", "postfix") + "</mrow>";
        using var source = OperatorInput("<mrow>" + FixedEdge("(", "prefix") + inner + FixedEdge(")", "postfix") + "</mrow>",
            "( left [ { a over b } right ] )");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var outer = Assert.Single(equation.Elements(Math + "d"));
        var nested = Assert.Single(outer.Element(Math + "e")!.Elements(Math + "d"));
        Assert.Equal("0", (string?)outer.Element(Math + "dPr")?.Element(Math + "grow")?.Attribute(Math + "val"));
        Assert.Null(nested.Element(Math + "dPr")?.Element(Math + "grow"));
        Assert.Equal("ab", nested.Element(Math + "e")?.Element(Math + "f")?.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AsymmetricMathMlFencesKeepEachEdgeAndItsOwnGrowth(bool openingGrows)
    {
        var opening = openingGrows ? Operator("(", "prefix") : FixedEdge("(", "prefix");
        var closing = openingGrows ? FixedEdge(")", "postfix") : Operator(")", "postfix");
        using var source = OperatorInput("<mrow>" + opening + Fraction("a", "b") + closing + "</mrow>", null);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var outer = Assert.Single(equation.Elements(Math + "d"));
        var inner = Assert.Single(outer.Element(Math + "e")!.Elements(Math + "d"));
        var outerProps = outer.Element(Math + "dPr");
        var innerProps = inner.Element(Math + "dPr");
        Assert.Equal(openingGrows ? "(" : "", (string?)outerProps?.Element(Math + "begChr")?.Attribute(Math + "val"));
        Assert.Equal(openingGrows ? "" : ")", (string?)outerProps?.Element(Math + "endChr")?.Attribute(Math + "val"));
        Assert.Equal(openingGrows ? "" : "(", (string?)innerProps?.Element(Math + "begChr")?.Attribute(Math + "val"));
        Assert.Equal(openingGrows ? ")" : "", (string?)innerProps?.Element(Math + "endChr")?.Attribute(Math + "val"));
        Assert.Null(outerProps?.Element(Math + "grow"));
        Assert.Equal("0", (string?)innerProps?.Element(Math + "grow")?.Attribute(Math + "val"));
        Assert.Equal("ab", inner.Element(Math + "e")?.Element(Math + "f")?.Value);
    }

    [Theory]
    [InlineData(true, "left ( x right )")]
    [InlineData(false, "( x )")]
    public async Task StarMathDelimitersMustAgreeOnGrowth(bool fixedSize, string notation)
    {
        var opening = fixedSize ? FixedEdge("(", "prefix") : Operator("(", "prefix");
        var closing = fixedSize ? FixedEdge(")", "postfix") : Operator(")", "postfix");
        using var source = OperatorInput("<mrow>" + opening + "<mi>x</mi>" + closing + "</mrow>", notation);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", failure.Diagnostic.Message);
    }

    private static string FixedEdge(string value, string form)
        => $"""<mo fence="true" form="{form}" stretchy="false">{value}</mo>""";
}

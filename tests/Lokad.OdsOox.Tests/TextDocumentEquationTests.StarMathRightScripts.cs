using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    private const string PairedScripts = "<msubsup><mi>x</mi><mn>1</mn><mn>2</mn></msubsup>";

    [Theory]
    [InlineData("x_1^2")]
    [InlineData("x^2_1")]
    [InlineData("x^2rsub1")]
    [InlineData("x_1rsup2")]
    [InlineData("x rsup2 RSUB1")]
    [InlineData("x SUB1 sup2")]
    public async Task RightScriptsUseTheSameNativeSlotsInEitherSourceOrder(string notation)
    {
        using var source = OperatorInput(PairedScripts, notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var scripts = Assert.Single(equation.Elements(Math + "sSubSup"));
        Assert.Collection(scripts.Elements(),
            node => { Assert.Equal(Math + "e", node.Name); Assert.Equal("x", node.Value); },
            node => { Assert.Equal(Math + "sub", node.Name); Assert.Equal("1", node.Value); },
            node => { Assert.Equal(Math + "sup", node.Name); Assert.Equal("2", node.Value); });
    }

    [Theory]
    [InlineData("x RSUB1", "msub", "sSub", "sub")]
    [InlineData("x SUP1", "msup", "sSup", "sup")]
    public async Task ASingleWordScriptMarkerKeepsItsNativePosition(string notation, string sourceTag, string targetTag, string argument)
    {
        using var source = OperatorInput($"<{sourceTag}><mi>x</mi><mn>1</mn></{sourceTag}>", notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var script = Assert.Single(equation.Elements(Math + targetTag));
        Assert.Equal("x", script.Element(Math + "e")?.Value);
        Assert.Equal("1", script.Element(Math + argument)?.Value);
    }

    [Fact]
    public async Task CompactRunsRemainInTheirAssignedScriptsAndSpaceEndsThePair()
    {
        const string markup = "<mrow><msubsup><mi>x</mi><mrow><mn>1</mn><mi>y</mi></mrow><mrow><mn>2</mn><mi>n</mi></mrow></msubsup><mi>z</mi></mrow>";
        using var source = OperatorInput(markup, "x rsup 2n rsub 1y z");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var scripts = Assert.Single(equation.Elements(Math + "sSubSup"));
        Assert.Equal(["1", "y"], scripts.Element(Math + "sub")!.Elements(Math + "r").Select(run => run.Value));
        Assert.Equal(["2", "n"], scripts.Element(Math + "sup")!.Elements(Math + "r").Select(run => run.Value));
        Assert.Equal("z", Assert.Single(equation.Elements(Math + "r")).Value);
    }

    [Fact]
    public async Task AWordMarkerAfterABracedDegreeAppliesInsideTheRadical()
    {
        const string markup = "<mroot><msubsup><mi>x</mi><mn>3</mn><mn>4</mn></msubsup><msup><mi>n</mi><mn>2</mn></msup></mroot>";
        using var source = OperatorInput(markup, "nroot {n} RSUP2 x^4_3");
        var radical = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "rad"));
        Assert.Equal("2", radical.Element(Math + "deg")?.Element(Math + "sSup")?.Element(Math + "sup")?.Value);
        var radicand = radical.Element(Math + "e")?.Element(Math + "sSubSup");
        Assert.Equal("3", radicand?.Element(Math + "sub")?.Value);
        Assert.Equal("4", radicand?.Element(Math + "sup")?.Value);
    }

    [Theory]
    [InlineData("x ^ sqrt y rsub2", "<msqrt><msub><mi>y</mi><mn>2</mn></msub></msqrt>", "rad")]
    [InlineData("x ^ -y_2", "<mrow><mo>−</mo><msub><mi>y</mi><mn>2</mn></msub></mrow>", "sSup")]
    public async Task AFollowingMarkerStaysWithAnUnbracedRadicandOrSignedOperand(string notation, string upper, string expectedParent)
    {
        using var source = OperatorInput("<msup><mi>x</mi>" + upper + "</msup>", notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var outer = Assert.Single(equation.Elements(Math + "sSup"));
        var inner = Assert.Single(outer.Descendants(Math + "sSub"));
        Assert.Equal("y", inner.Element(Math + "e")?.Value);
        Assert.Equal("2", inner.Element(Math + "sub")?.Value);
        Assert.Single(inner.Ancestors(Math + expectedParent));
    }

    [Fact]
    public async Task ABracedRadicalEndsTheUpperArgumentBeforeTheLowerMarker()
    {
        using var source = OperatorInput("<msubsup><mi>x</mi><mn>2</mn><msqrt><mi>y</mi></msqrt></msubsup>", "x ^ {sqrt y} rsub2");
        var scripts = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "sSubSup"));
        Assert.Equal("2", scripts.Element(Math + "sub")?.Value);
        Assert.Equal("y", scripts.Element(Math + "sup")?.Element(Math + "rad")?.Element(Math + "e")?.Value);
    }

    [Theory]
    [InlineData(PairedScripts, "x^1_2")]
    [InlineData(PairedScripts, "x^2_1^3")]
    [InlineData(PairedScripts, "x^2rsubb1")]
    [InlineData(PairedScripts, "x^2sup1")]
    [InlineData("<msubsup><mi>x</mi><mn>2</mn><mrow><mn>1</mn><mi>n</mi></mrow></msubsup>", "x^1 n rsub2")]
    [InlineData("<msubsup><mi>x</mi><mn>2</mn><msqrt><mi>y</mi></msqrt></msubsup>", "x ^ sqrt y rsub2")]
    [InlineData("<msubsup><mi>x</mi><mn>2</mn><mrow><mo>−</mo><mi>y</mi></mrow></msubsup>", "x^-y_2")]
    public async Task RightScriptsRequireMatchingSlotsAndBoundaries(string markup, string notation)
    {
        using var source = OperatorInput(markup, notation);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
    }
}

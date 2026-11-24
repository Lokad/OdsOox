using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Theory]
    [InlineData("nroot 3 x")]
    [InlineData("nroot {3} {x}")]
    [InlineData("NROOT3 x")]
    public async Task StarMathReadsTheDegreeBeforeTheRadicand(string notation)
    {
        using var source = OperatorInput("<mroot><mi>x</mi><mn>3</mn></mroot>", notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var radical = Assert.Single(equation.Elements(Math + "rad"));
        Assert.Equal(["deg", "e"], radical.Elements().Select(child => child.Name.LocalName));
        Assert.Equal("3", radical.Element(Math + "deg")?.Value);
        Assert.Equal("x", radical.Element(Math + "e")?.Value);
    }

    [Theory]
    [InlineData("sqrt {x}^2")]
    [InlineData("sqrt {x^2}")]
    [InlineData("sqrt x^2")]
    public async Task AStarMathPowerCanStayInsideTheSquareRoot(string notation)
    {
        using var source = OperatorInput("<msqrt><msup><mi>x</mi><mn>2</mn></msup></msqrt>", notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var radical = Assert.Single(equation.Elements(Math + "rad"));
        Assert.Equal("1", (string?)radical.Element(Math + "radPr")?.Element(Math + "degHide")?.Attribute(Math + "val"));
        Assert.Empty(Assert.Single(radical.Elements(Math + "deg")).Elements());
        var power = Assert.Single(radical.Descendants(Math + "sSup"));
        Assert.Equal("x", power.Element(Math + "e")?.Value);
        Assert.Equal("2", power.Element(Math + "sup")?.Value);
    }

    [Fact]
    public async Task ABracedRadicalCanBeTheBaseOfAnExteriorPower()
    {
        using var source = OperatorInput("<msup><msqrt><mi>x</mi></msqrt><mn>2</mn></msup>", "{sqrt x}^2");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var power = Assert.Single(equation.Elements(Math + "sSup"));
        var radical = Assert.Single(Assert.Single(power.Elements(Math + "e")).Elements(Math + "rad"));
        Assert.Equal("x", radical.Element(Math + "e")?.Value);
        Assert.Equal("2", power.Element(Math + "sup")?.Value);
    }

    [Fact]
    public async Task TheDegreeAndRadicandCanCarryDifferentScripts()
    {
        const string expression = "<mroot><msub><mi>x</mi><mn>2</mn></msub><msup><mi>n</mi><mn>3</mn></msup></mroot>";
        using var source = OperatorInput(expression, "nroot {n}^3 {x}_2");
        var radical = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "rad"));
        var degree = Assert.Single(Assert.Single(radical.Elements(Math + "deg")).Elements(Math + "sSup"));
        var radicand = Assert.Single(Assert.Single(radical.Elements(Math + "e")).Elements(Math + "sSub"));
        Assert.Equal(["n", "3"], degree.Elements().Select(child => child.Value));
        Assert.Equal(["x", "2"], radicand.Elements().Select(child => child.Value));
    }

    [Fact]
    public async Task ACompactDegreeAndRadicandLeaveTheNextTermOutside()
    {
        using var source = OperatorInput("<mrow><mroot><mi>n</mi><mn>2</mn></mroot><mi>x</mi></mrow>", "nroot 2n x");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var radical = Assert.Single(equation.Elements(Math + "rad"));
        Assert.Equal("2", radical.Element(Math + "deg")?.Value);
        Assert.Equal("n", radical.Element(Math + "e")?.Value);
        Assert.Equal("x", Assert.Single(equation.Elements(Math + "r")).Value);
    }

    [Fact]
    public async Task RadicalsKeepTheirOperandsOnEachSideOfTheFractionBar()
    {
        using var source = OperatorInput("<mfrac><msqrt><mi>x</mi></msqrt><mroot><mi>y</mi><mn>3</mn></mroot></mfrac>",
            "sqrt x over nroot 3 y");
        var fraction = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "f"));
        var numerator = Assert.Single(Assert.Single(fraction.Elements(Math + "num")).Elements(Math + "rad"));
        var denominator = Assert.Single(Assert.Single(fraction.Elements(Math + "den")).Elements(Math + "rad"));
        Assert.Equal("x", numerator.Element(Math + "e")?.Value);
        Assert.Equal("3", denominator.Element(Math + "deg")?.Value);
        Assert.Equal("y", denominator.Element(Math + "e")?.Value);
    }

    [Fact]
    public async Task AFollowingRadicalCommandEndsThePreviousCompactScript()
    {
        using var source = OperatorInput("<mroot><msqrt><mi>y</mi></msqrt><msub><mi>x</mi><mn>2</mn></msub></mroot>",
            "nroot x_2sqrt y");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var indexed = Assert.Single(equation.Elements(Math + "rad"));
        Assert.Equal("2", indexed.Element(Math + "deg")?.Element(Math + "sSub")?.Element(Math + "sub")?.Value);
        Assert.Equal("y", indexed.Element(Math + "e")?.Element(Math + "rad")?.Element(Math + "e")?.Value);
    }

    [Theory]
    [InlineData("<mroot><mn>3</mn><mi>x</mi></mroot>", "nroot 3 x")]
    [InlineData("<msup><msqrt><mi>x</mi></msqrt><mn>2</mn></msup>", "sqrt {x}^2")]
    [InlineData("<msqrt><mrow><mi>x</mi><mo>+</mo><mi>y</mi></mrow></msqrt>", "sqrt x+y")]
    [InlineData("<msqrt><mfrac><mi>x</mi><mi>y</mi></mfrac></msqrt>", "sqrt x over y")]
    [InlineData("<msqrt><mrow><mn>2</mn><mi>n</mi></mrow></msqrt>", "sqrt 2n")]
    [InlineData("<msqrt><mi>x</mi></msqrt>", "sqrtx")]
    public async Task TheAnnotationMustAgreeOnRadicalOperandsAndScope(string expression, string notation)
    {
        using var source = OperatorInput(expression, notation);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
    }
}

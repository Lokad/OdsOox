using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Theory]
    [InlineData("12.5")]
    [InlineData(".5")]
    [InlineData("2.")]
    [InlineData("2e3")]
    [InlineData("2E+3")]
    [InlineData("1,234.5")]
    [InlineData("12,34")]
    [InlineData("00.5000e+003")]
    [InlineData("1e9999")]
    [InlineData("2e3.5")]
    [InlineData("2e3e4")]
    [InlineData("2e3,4")]
    public async Task StarMathNumbersKeepTheirSpellingAndUprightStyle(string number)
    {
        using var source = OperatorInput($"<mn>{number}</mn>", number);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var run = Assert.Single(equation.Elements(Math + "r"));
        Assert.Equal(number, run.Element(Math + "t")?.Value);
        Assert.Equal("p", (string?)run.Descendants(Math + "sty").Single().Attribute(Math + "val"));
    }

    [Fact]
    public async Task UnaryMinusAndExponentMinusKeepTheirDistinctScopes()
    {
        using var source = OperatorInput("<mrow><mo>−</mo><mn>2e-3</mn></mrow>", "-2e-3");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        Assert.Equal(["−", "2e-3"], equation.Elements(Math + "r").Select(run => run.Value));
    }

    [Theory]
    [InlineData("x_2e3n", "x", "<mn>2e3</mn><mi>n</mi>", "2e3", "n")]
    [InlineData("n_x.5", "n", "<mi>x</mi><mn>.5</mn>", "x", ".5")]
    public async Task ACompactScriptKeepsTheCompleteNumberAndItsNeighbor(
        string notation, string basis, string scriptMarkup, string first, string second)
    {
        using var source = OperatorInput($"<msub><mi>{basis}</mi><mrow>{scriptMarkup}</mrow></msub>", notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var script = Assert.Single(equation.Elements(Math + "sSub"));
        Assert.Equal(basis, script.Element(Math + "e")?.Value);
        Assert.Equal([first, second], script.Element(Math + "sub")!.Elements().Select(run => run.Value));
    }

    [Theory]
    [InlineData("2e", "<mn>2</mn><mi>e</mi>", "2", "e")]
    [InlineData("1.2.3", "<mn>1.2</mn><mn>.3</mn>", "1.2", ".3")]
    public async Task NumbersStopAtTheNextDistinctTerm(string notation, string terms, string first, string second)
    {
        using var source = OperatorInput("<mrow>" + terms + "</mrow>", notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        Assert.Equal([first, second], equation.Elements(Math + "r").Select(run => run.Value));
    }

    [Theory]
    [InlineData("<mrow><mn>2e3</mn><mi>e</mi><mn>4</mn></mrow>", "2e3e4")]
    [InlineData("<mrow><mn>12</mn><mn>.5</mn></mrow>", "12.5")]
    [InlineData("<mrow><mn>2</mn><mi>e</mi><mo>+</mo><mi>x</mi></mrow>", "2e+x")]
    [InlineData("<msub><mi>x</mi><mrow><mn>2e3</mn><mi>n</mi></mrow></msub>", "x_2e3 n")]
    [InlineData("<mrow><msub><mi>n</mi><mi>x</mi></msub><mn>.5</mn></mrow>", "n_x.5")]
    public async Task StarMathNumbersRequireTheAuthoredTokenAndScriptBoundaries(string presentation, string notation)
    {
        using var source = OperatorInput(presentation, notation);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
    }
}

using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Theory]
    [InlineData("arccos")]
    [InlineData("arccot")]
    [InlineData("arcosh")]
    [InlineData("arcoth")]
    [InlineData("arcsin")]
    [InlineData("arctan")]
    [InlineData("arsinh")]
    [InlineData("artanh")]
    [InlineData("cos")]
    [InlineData("cosh")]
    [InlineData("cot")]
    [InlineData("coth")]
    [InlineData("exp")]
    [InlineData("ln")]
    [InlineData("log")]
    [InlineData("sin")]
    [InlineData("sinh")]
    [InlineData("tan")]
    [InlineData("tanh")]
    public async Task BuiltInFunctionsKeepTheirCanonicalUprightName(string name)
    {
        using var source = OperatorInput($"<mrow><mi>{name}</mi><mi>x</mi></mrow>", name.ToUpperInvariant() + " x");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var runs = equation.Elements(Math + "r").ToArray();
        Assert.Equal([name, "x"], runs.Select(run => run.Value));
        Assert.Equal(["p", "i"], runs.Select(run => (string?)run.Element(Math + "rPr")?.Element(Math + "sty")?.Attribute(Math + "val")));
    }

    [Theory]
    [InlineData("func velocity x", "velocity")]
    [InlineData("func F x", "F")]
    [InlineData("FUNC CoS x", "cos")]
    [InlineData("func \"Speed Label\" x", "Speed Label")]
    [InlineData("func func x", "func")]
    public async Task ExplicitFunctionsKeepAnUprightEditableName(string notation, string name)
    {
        using var source = OperatorInput($"<mrow><mi mathvariant=\"normal\">{name}</mi><mi>x</mi></mrow>", notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var runs = equation.Elements(Math + "r").ToArray();
        Assert.Equal([name, "x"], runs.Select(run => run.Value));
        Assert.Equal("p", (string?)runs[0].Descendants(Math + "sty").Single().Attribute(Math + "val"));
    }

    [Theory]
    [InlineData("sin x + y")]
    [InlineData("sin { x + y }")]
    public async Task AFunctionNameLeavesTheAdjacentSumEditable(string notation)
    {
        using var source = OperatorInput("<mrow><mi>sin</mi><mrow><mi>x</mi><mo>+</mo><mi>y</mi></mrow></mrow>", notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        Assert.Equal("sin", Assert.Single(equation.Elements(Math + "r")).Value);
        Assert.Equal("x+y", Assert.Single(equation.Elements(Math + "box")).Element(Math + "e")?.Value);
    }

    [Theory]
    [InlineData("x_2sin y", "<mn>2</mn>", "<mi>sin</mi><mi>y</mi>", "2", "sin", "y")]
    [InlineData("x_sin2 y", "<mi>sin</mi>", "<mn>2</mn><mi>y</mi>", "sin", "2", "y")]
    [InlineData("x_2func velocity y", "<mn>2</mn>", "<mi>velocity</mi><mi>y</mi>", "2", "velocity", "y")]
    public async Task FunctionTokensEndACompactScript(string notation, string script, string body, string sub, string first, string second)
    {
        using var source = OperatorInput("<mrow><msub><mi>x</mi>" + script + "</msub>" + body + "</mrow>", notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        Assert.Equal(sub, Assert.Single(equation.Elements(Math + "sSub")).Element(Math + "sub")?.Value);
        Assert.Equal([first, second], equation.Elements(Math + "r").Select(run => run.Value));
    }

    [Fact]
    public async Task ALogarithmBaseStaysOnTheFunctionName()
    {
        using var source = OperatorInput("<mrow><msub><mi>log</mi><mn>2</mn></msub><mi>x</mi></mrow>", "log_2 x");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var log = Assert.Single(equation.Elements(Math + "sSub"));
        Assert.Equal("log", log.Element(Math + "e")?.Value);
        Assert.Equal("2", log.Element(Math + "sub")?.Value);
        Assert.Equal("x", Assert.Single(equation.Elements(Math + "r")).Value);
    }

    [Theory]
    [InlineData("<mi mathvariant=\"italic\">sin</mi>", "sin")]
    [InlineData("<mi>velocity</mi>", "velocity")]
    [InlineData("<mrow><mi>sin</mi><mi>x</mi></mrow>", "sinx")]
    [InlineData("<mi>SIN</mi>", "SIN")]
    [InlineData("<mi>SUM</mi>", "func SUM")]
    [InlineData("<mi>Speed Label</mi>", "func \"speed label\"")]
    [InlineData("<msub><mi>x</mi><mrow><mn>2</mn><mi>sin</mi></mrow></msub>", "x_2sin")]
    public async Task FunctionsRequireTheAuthoredSpellingStyleAndScope(string presentation, string notation)
    {
        using var source = OperatorInput(presentation, notation);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
    }
}

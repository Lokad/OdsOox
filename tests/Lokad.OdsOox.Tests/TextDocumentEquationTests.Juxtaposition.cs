using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Theory]
    [InlineData(false, "a b + c", "b+c", "a")]
    [InlineData(true, "{ a b } + c", "ab", "+c")]
    public async Task JuxtapositionPreservesTheScopeOfTheAdjacentSum(bool groupedLeft, string notation, string group, string outer)
    {
        var presentation = groupedLeft
            ? "<mrow><mrow><mi>a</mi><mi>b</mi></mrow><mo>+</mo><mi>c</mi></mrow>"
            : "<mrow><mi>a</mi><mrow><mi>b</mi><mo>+</mo><mi>c</mi></mrow></mrow>";
        using var source = OperatorInput(presentation, notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var box = Assert.Single(equation.Elements(Math + "box"));
        Assert.Equal(group, box.Element(Math + "e")?.Value);
        Assert.Equal(outer, string.Concat(equation.Elements(Math + "r").Select(run => run.Value)));
        Assert.Equal(groupedLeft, equation.Elements().First() == box);
    }

    [Theory]
    [InlineData("<mrow><mrow><mi>a</mi><mi>b</mi></mrow><mo>+</mo><mi>c</mi></mrow>", "a b + c")]
    [InlineData("<mrow><mi>a</mi><mrow><mo>−</mo><mi>b</mi></mrow></mrow>", "a - b")]
    [InlineData("<mrow><mn>2</mn><mi>e</mi><mn>3</mn></mrow>", "2e3")]
    [InlineData("<mrow><msup><mi>x</mi><mn>2</mn></msup><mi>y</mi></mrow>", "x^2y")]
    public async Task JuxtapositionVerificationRequiresTheAuthoredTermBoundaries(string presentation, string notation)
    {
        using var source = OperatorInput(presentation, notation);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
    }

    [Theory]
    [InlineData(true, "f ( { a over b } ) dx")]
    [InlineData(false, "f left ( { a over b } right ) dx")]
    public async Task TheIntegralKeepsItsCompleteJuxtaposedOperand(bool fixedSize, string operand)
    {
        var open = fixedSize ? FixedEdge("(", "prefix") : Operator("(", "prefix");
        var close = fixedSize ? FixedEdge(")", "postfix") : Operator(")", "postfix");
        var body = "<mrow><mi>f</mi><mrow>" + open + Fraction("a", "b") + close + "</mrow><mi mathvariant=\"italic\">dx</mi></mrow>";
        using var source = OperatorInput("<mrow><munderover><mo>∫</mo><mn>0</mn><mn>1</mn></munderover>" + body + "</mrow>",
            "int from 0 to 1 { " + operand + " }");
        var integral = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "func"));
        var terms = integral.Element(Math + "e")!.Elements().ToArray();
        Assert.Equal(["r", "d", "r"], terms.Select(node => node.Name.LocalName));
        Assert.Equal("f", terms[0].Value);
        Assert.Equal(fixedSize ? "0" : null, (string?)terms[1].Descendants(Math + "grow").SingleOrDefault()?.Attribute(Math + "val"));
        Assert.Equal("ab", terms[1].Element(Math + "e")?.Element(Math + "f")?.Value);
        Assert.Equal("dx", terms[2].Value);
        Assert.Equal("i", (string?)terms[2].Descendants(Math + "sty").Single().Attribute(Math + "val"));
    }

    [Fact]
    public async Task AParenthesizedAdjacentTermCanCarryItsOwnPower()
    {
        var term = "<mrow>" + FixedEdge("(", "prefix") + "<mi>x</mi>" + FixedEdge(")", "postfix") + "</mrow>";
        var presentation = "<mrow><mi>f</mi><msup>" + term + "<mn>2</mn></msup><mi mathvariant=\"italic\">dy</mi></mrow>";
        using var source = OperatorInput(presentation, "f(x)^2 dy");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var power = Assert.Single(equation.Elements(Math + "sSup"));
        Assert.Equal("x", power.Element(Math + "e")?.Element(Math + "d")?.Value);
        Assert.Equal("2", power.Element(Math + "sup")?.Value);
        Assert.Equal(["f", "dy"], equation.Elements(Math + "r").Select(run => run.Value));
    }

    [Fact]
    public async Task DigitsAndAdjacentIdentifiersStaySeparateTerms()
    {
        using var source = OperatorInput("<mrow><mn>2</mn><mi>x</mi><mn>1</mn></mrow>", "2x1");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        Assert.Equal(["2", "x", "1"], equation.Elements(Math + "r").Select(run => run.Value));
    }

    [Fact]
    public async Task ContiguousAtomsStayInsideTheScript()
    {
        using var source = OperatorInput("<msub><mi>x</mi><mrow><mn>2</mn><mi>n</mi></mrow></msub>", "x_2n");
        var script = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "sSub"));
        Assert.Equal(["2", "n"], script.Element(Math + "sub")!.Elements().Select(run => run.Value));
    }

    [Theory]
    [InlineData("- a b", true, "−a")]
    [InlineData("- { a b }", false, "ab")]
    public async Task ASignKeepsItsScopeAcrossAdjacentAtoms(string notation, bool signInGroup, string grouped)
    {
        var presentation = signInGroup
            ? "<mrow><mrow><mo>−</mo><mi>a</mi></mrow><mi>b</mi></mrow>"
            : "<mrow><mo>−</mo><mrow><mi>a</mi><mi>b</mi></mrow></mrow>";
        using var source = OperatorInput(presentation, notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var box = Assert.Single(equation.Elements(Math + "box"));
        Assert.Equal(grouped, box.Element(Math + "e")?.Value);
        Assert.Equal(signInGroup ? "b" : "−", Assert.Single(equation.Elements(Math + "r")).Value);
        Assert.Equal(signInGroup, equation.Elements().First() == box);
    }
}

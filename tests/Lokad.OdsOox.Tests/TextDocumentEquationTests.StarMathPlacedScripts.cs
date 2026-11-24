using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    private const string LeftLower = "<mmultiscripts><mi>x</mi><mprescripts/><mn>1</mn><none/></mmultiscripts>";
    private const string MixedSlots = """
        <mmultiscripts><munderover><mi>x</mi><mi>c</mi><mi>d</mi></munderover>
        <mi>e</mi><mi>f</mi><mprescripts/><mi>a</mi><mi>b</mi></mmultiscripts>
        """;

    [Theory]
    [InlineData("x lsub1", "<mn>1</mn><none/>", "1", "")]
    [InlineData("x LSUP2", "<none/><mn>2</mn>", "", "2")]
    [InlineData(null, "<none/><mn>2</mn>", "", "2")]
    public async Task EachSinglePrescriptRetainsAnEmptyOppositeSlot(string? notation, string scripts, string lower, string upper)
    {
        using var source = OperatorInput("<mmultiscripts><mi>x</mi><mprescripts/>" + scripts + "</mmultiscripts>", notation);
        var pre = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "sPre"));
        Assert.Equal(["sub", "sup", "e"], pre.Elements().Select(child => child.Name.LocalName));
        Assert.Equal([lower, upper, "x"], pre.Elements().Select(child => child.Value));
    }

    [Theory]
    [InlineData("x lsub a lsup b csub c csup d rsub e rsup f")]
    [InlineData("x rsup f csup d lsup b rsub e lsub a csub c")]
    public async Task SixScriptsStayInTheirNativePositionsRegardlessOfSourceOrder(string notation)
    {
        using var source = OperatorInput(MixedSlots, notation);
        var right = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "sSubSup"));
        Assert.Equal("e", right.Element(Math + "sub")?.Value);
        Assert.Equal("f", right.Element(Math + "sup")?.Value);
        var left = Assert.Single(right.Descendants(Math + "sPre"));
        Assert.Equal("a", left.Element(Math + "sub")?.Value);
        Assert.Equal("b", left.Element(Math + "sup")?.Value);
        var lower = Assert.Single(Assert.Single(left.Elements(Math + "e")).Elements(Math + "limLow"));
        var upper = Assert.Single(Assert.Single(lower.Elements(Math + "e")).Elements(Math + "limUpp"));
        Assert.Equal("c", lower.Element(Math + "lim")?.Value);
        Assert.Equal("d", upper.Element(Math + "lim")?.Value);
        Assert.Equal("x", upper.Element(Math + "e")?.Value);
    }

    [Theory]
    [InlineData("{a+b} csub1 lsup2", "<mrow><mi>a</mi><mo>+</mo><mi>b</mi></mrow>", "a+b")]
    [InlineData("{x csub1} lsup2", "<mi>x</mi>", "x")]
    [InlineData("{{a+b} csub1} lsup2", "<mrow><mi>a</mi><mo>+</mo><mi>b</mi></mrow>", "a+b")]
    public async Task ABraceMayEncloseTheBaseOrTheCenteredExpression(string notation, string basisMarkup, string basisText)
    {
        using var source = OperatorInput("<mmultiscripts><munder>" + basisMarkup
            + "<mn>1</mn></munder><mprescripts/><none/><mn>2</mn></mmultiscripts>", notation);
        var left = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "sPre"));
        var center = Assert.Single(Assert.Single(left.Elements(Math + "e")).Elements(Math + "limLow"));
        Assert.Equal("2", left.Element(Math + "sup")?.Value);
        Assert.Equal("1", center.Element(Math + "lim")?.Value);
        Assert.Equal(basisText, center.Element(Math + "e")?.Value);
    }

    [Fact]
    public async Task ALeftMarkerAfterABracedDegreeStaysOnTheDegree()
    {
        using var source = OperatorInput("<mroot><mi>y</mi>" + LeftLower + "</mroot>", "nroot {x} lsub1 y");
        var radical = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "rad"));
        var pre = Assert.Single(Assert.Single(radical.Elements(Math + "deg")).Elements(Math + "sPre"));
        Assert.Equal("1", pre.Element(Math + "sub")?.Value);
        Assert.Equal("x", pre.Element(Math + "e")?.Value);
        Assert.Equal("y", radical.Element(Math + "e")?.Value);
    }

    [Fact]
    public async Task ACompactNumberCanEndAtANamedCenterMarker()
    {
        using var source = OperatorInput("<munderover><mi>x</mi><mn>1</mn><mn>2</mn></munderover>", "x csub1CSUP2");
        var lower = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "limLow"));
        var upper = Assert.Single(lower.Descendants(Math + "limUpp"));
        Assert.Equal("1", lower.Element(Math + "lim")?.Value);
        Assert.Equal("2", upper.Element(Math + "lim")?.Value);
        Assert.Equal("x", upper.Element(Math + "e")?.Value);
    }

    [Theory]
    [InlineData(LeftLower, "x lsup1")]
    [InlineData(LeftLower, "x lsub1 lsub2")]
    [InlineData(LeftLower, "x csub1")]
    [InlineData(MixedSlots, "x lsub a lsup b csub d csup c rsub e rsup f")]
    [InlineData("<mmultiscripts><munder><mrow><mi>a</mi><mo>+</mo><mi>b</mi></mrow><mn>1</mn></munder><mprescripts/><none/><mn>2</mn></mmultiscripts>",
        "{a+b csub1} lsup2")]
    public async Task SourceAndPresentationMustAgreeOnScriptPlacementAndGroup(string markup, string notation)
    {
        using var source = OperatorInput(markup, notation);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
    }

    [Theory]
    [InlineData("<mmultiscripts><mprescripts/><mn>1</mn><none/></mmultiscripts>")]
    [InlineData("<mmultiscripts><mi>x</mi><mprescripts/><mn>1</mn></mmultiscripts>")]
    [InlineData("<mmultiscripts><mi>x</mi><mprescripts/><mprescripts/><none/></mmultiscripts>")]
    [InlineData("<mmultiscripts><mi>x</mi><mprescripts/><mn>1</mn><none>text</none></mmultiscripts>")]
    [InlineData("<mrow><mi>x</mi><none/></mrow>")]
    public async Task InvalidMultiscriptStructureFailsBeforeProducingNativeMath(string markup)
    {
        using var source = OperatorInput(markup, null);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
    }

    [Fact]
    public async Task MultiplePairsOnOneSideRequireLossPermission()
    {
        using var source = OperatorInput("<mmultiscripts><mi>x</mi><mprescripts/><mn>1</mn><none/><mn>2</mn><none/></mmultiscripts>", null);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("More than one MathML script pair", error.Diagnostic.Message);
    }
}

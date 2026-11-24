using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    private const string VariableX = "<mi>x</mi>";
    private const string AnnotationA = "<mi>a</mi>";

    [Theory]
    [InlineData(false, true, "x OVERBRACE a")]
    [InlineData(true, true, "x underbrace a")]
    [InlineData(false, false, "x overbrace {}")]
    [InlineData(true, false, null)]
    public async Task GroupingBraceAndAnnotationKeepTheirNativePositions(bool below, bool explicitStretch, string? notation)
    {
        var label = notation?.EndsWith("{}", StringComparison.Ordinal) == true ? "<mrow/>" : AnnotationA;
        var tag = below ? "munder" : "mover";
        using var source = OperatorInput($"<{tag}>{BraceMark(VariableX, below, explicitStretch)}{label}</{tag}>", notation);
        var limit = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + (below ? "limLow" : "limUpp")));
        var group = Assert.Single(Assert.Single(limit.Elements(Math + "e")).Elements(Math + "groupChr"));
        AssertBrace(group, below, "x");
        Assert.Equal(label == "<mrow/>" ? "" : "a", Assert.Single(limit.Elements(Math + "lim")).Value);
    }

    [Fact]
    public async Task AnExplicitMathMlGroupingBraceCanStandAlone()
    {
        using var source = OperatorInput("<mover accent=\"true\"><mi>x</mi><mo>⏞</mo></mover>", null);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        AssertBrace(Assert.Single(equation.Elements(Math + "groupChr")), false, "x");
    }

    [Theory]
    [InlineData("x overbrace a underbrace b")]
    [InlineData("{x overbrace a} underbrace b")]
    public async Task NestedBracesKeepTheirOwnExpressionsAndAnnotations(string notation)
    {
        var inner = $"<mover>{BraceMark(VariableX, false, true)}{AnnotationA}</mover>";
        using var source = OperatorInput($"<munder>{BraceMark(inner, true, true)}<mi>b</mi></munder>", notation);
        var outer = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "limLow"));
        var outerBrace = Assert.Single(Assert.Single(outer.Elements(Math + "e")).Elements(Math + "groupChr"));
        var innerBrace = Assert.Single(outerBrace.Descendants(Math + "groupChr"));
        AssertBrace(innerBrace, false, "x");
        Assert.Equal("a", Assert.Single(outerBrace.Descendants(Math + "lim")).Value);
        Assert.Equal("b", Assert.Single(outer.Elements(Math + "lim")).Value);
    }

    [Fact]
    public async Task ABracedBaseCanCarryAnIndependentSideScript()
    {
        var group = $"<munder>{BraceMark(VariableX, true, true)}{AnnotationA}</munder>";
        using var source = OperatorInput($"<msup>{group}<mn>2</mn></msup>", "{x underbrace a}^2");
        var script = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "sSup"));
        var lower = Assert.Single(Assert.Single(script.Elements(Math + "e")).Elements(Math + "limLow"));
        AssertBrace(Assert.Single(lower.Descendants(Math + "groupChr")), true, "x");
        Assert.Equal("a", Assert.Single(lower.Elements(Math + "lim")).Value);
        Assert.Equal("2", Assert.Single(script.Elements(Math + "sup")).Value);
    }

    [Theory]
    [InlineData("x underbrace a")]
    [InlineData("x overbrace b")]
    [InlineData("x csub a")]
    [InlineData("x overbrace a+b")]
    public async Task StarMathMustAgreeWithTheBraceAndAnnotation(string notation)
    {
        using var source = OperatorInput($"<mover>{BraceMark(VariableX, false, true)}{AnnotationA}</mover>", notation);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", failure.Diagnostic.Message);
    }

    [Theory]
    [InlineData("⏟", "true")]
    [InlineData("⏞", "false")]
    public async Task ReversedOrFixedMarksAreDiagnosed(string glyph, string stretchy)
    {
        using var source = OperatorInput($"<mover><mi>x</mi><mo stretchy=\"{stretchy}\">{glyph}</mo></mover>", null);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("no qualified accent or limit mapping", failure.Diagnostic.Message);
    }

    private static string BraceMark(string basis, bool below, bool explicitStretch)
    {
        var tag = below ? "munder" : "mover";
        return $"<{tag}>{basis}<mo{(explicitStretch ? " stretchy=\"true\"" : "")}>{(below ? "⏟" : "⏞")}</mo></{tag}>";
    }

    private static void AssertBrace(XElement group, bool below, string baseText)
    {
        var properties = Assert.Single(group.Elements(Math + "groupChrPr"));
        Assert.Equal(below ? "⏟" : "⏞", properties.Element(Math + "chr")?.Attribute(Math + "val")?.Value);
        Assert.Equal(below ? "bot" : "top", properties.Element(Math + "pos")?.Attribute(Math + "val")?.Value);
        Assert.Equal(below ? "top" : "bot", properties.Element(Math + "vertJc")?.Attribute(Math + "val")?.Value);
        Assert.Equal(baseText, Assert.Single(group.Elements(Math + "e")).Value);
    }
}

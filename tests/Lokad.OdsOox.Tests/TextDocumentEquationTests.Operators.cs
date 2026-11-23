using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Fact]
    public async Task VerifiedWriterSumKeepsCenteredBoundsWithoutTakingTheAdjacentTerm()
    {
        const string sum = "<mrow><munderover><mo>∑</mo><mi>i</mi><mi>n</mi></munderover><mi>x</mi></mrow>";
        using var source = OperatorInput("<mrow>" + sum + "<mo>+</mo><mi>y</mi></mrow>", "sum from i to n { x } + y");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        Assert.Equal(["func", "r", "r"], equation.Elements().Select(node => node.Name.LocalName));
        var function = Assert.Single(equation.Elements(Math + "func"));
        var upper = Assert.Single(function.Descendants(Math + "limUpp"));
        var lower = Assert.Single(upper.Element(Math + "e")!.Elements(Math + "limLow"));
        Assert.Equal("∑", lower.Element(Math + "e")?.Value);
        Assert.Equal("i", lower.Element(Math + "lim")?.Value);
        Assert.Equal("n", upper.Element(Math + "lim")?.Value);
        Assert.Equal("x", function.Element(Math + "e")?.Value);
        Assert.Equal(["+", "y"], equation.Elements(Math + "r").Select(node => node.Value));
    }

    [Theory]
    [InlineData("msubsup", "<mi>i</mi><mi>n</mi>", "rsub i rsup n ", "i", "n")]
    [InlineData("msub", "<mi>i</mi>", "rsub i ", "i", "")]
    [InlineData("msup", "<mi>n</mi>", "rsup n ", "", "n")]
    [InlineData(null, "", "", "", "")]
    public async Task SideBoundsAndMissingBoundsUseNativeNaryArguments(
        string? wrapper, string bounds, string notation, string lower, string upper)
    {
        const string symbol = "<mo stretchy=\"false\">∬</mo>";
        var @operator = wrapper is null ? symbol : $"<{wrapper}>{symbol}{bounds}</{wrapper}>";
        using var source = OperatorInput("<mrow>" + @operator + Fraction("a", "b") + "</mrow>", "iint " + notation + "{ a over b }");
        var nary = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "nary"));
        var properties = nary.Element(Math + "naryPr")!;
        Assert.Equal("∬", (string?)properties.Element(Math + "chr")?.Attribute(Math + "val"));
        Assert.Equal("subSup", (string?)properties.Element(Math + "limLoc")?.Attribute(Math + "val"));
        Assert.Equal(lower, nary.Element(Math + "sub")?.Value);
        Assert.Equal(upper, nary.Element(Math + "sup")?.Value);
        Assert.Equal(lower == "" ? "1" : null, (string?)properties.Element(Math + "subHide")?.Attribute(Math + "val"));
        Assert.Equal(upper == "" ? "1" : null, (string?)properties.Element(Math + "supHide")?.Attribute(Math + "val"));
        Assert.Single(nary.Element(Math + "e")!.Elements(Math + "f"));
    }

    [Theory]
    [InlineData("∏", "", "nary")]
    [InlineData("∏", """ movablelimits="false" """, "func")]
    [InlineData("∫", "", "func")]
    [InlineData("∫", """ movablelimits="true" """, "nary")]
    public async Task InlineMathMlUsesTheOperatorDictionaryAndExplicitLimitPlacement(
        string glyph, string attributes, string target)
    {
        using var source = OperatorInput($"<mrow><mover><mo{attributes}>{glyph}</mo><mn>1</mn></mover><mi>x</mi></mrow>", null);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var application = Assert.Single(equation.Elements(Math + target));
        Assert.Equal("x", application.Element(Math + "e")?.Value);
        Assert.Equal("1", target == "nary" ? application.Element(Math + "sup")?.Value
            : application.Descendants(Math + "lim").Single().Value);
    }

    [Theory]
    [InlineData("lim", "lim")]
    [InlineData("lim inf", "liminf")]
    [InlineData("lim sup", "limsup")]
    public async Task NamedLimitKeepsItsConditionAndFractionInsideTheFunction(string name, string command)
    {
        var condition = $"""<munder><mi>{name}</mi><mrow><mi>x</mi><mo stretchy="false">→</mo><mn>0</mn></mrow></munder>""";
        using var source = OperatorInput("<mrow>" + condition + Fraction("a", "b") + "</mrow>", command + " from { x toward 0 } { a over b }");
        var function = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "func"));
        var limit = Assert.Single(function.Element(Math + "fName")!.Elements(Math + "limLow"));
        var identifier = Assert.Single(limit.Element(Math + "e")!.Elements(Math + "r"));
        Assert.Equal(name, identifier.Element(Math + "t")?.Value);
        Assert.Equal("p", (string?)identifier.Element(Math + "rPr")?.Element(Math + "sty")?.Attribute(Math + "val"));
        Assert.Equal("x→0", limit.Element(Math + "lim")?.Value);
        Assert.Equal("ab", Assert.Single(function.Element(Math + "e")!.Elements(Math + "f")).Value);
    }

    [Theory]
    [InlineData(true, "csub i rsup n")]
    [InlineData(true, "rsup n csub i")]
    [InlineData(false, "rsub i csup n")]
    [InlineData(false, "csup n rsub i")]
    public async Task AVerifiedMixedOperatorKeepsBothBoundPositions(bool lowerCentered, string script)
    {
        var head = lowerCentered
            ? "<msup><munder><mo>∑</mo><mi>i</mi></munder><mi>n</mi></msup>"
            : "<msub><mover><mo>∑</mo><mi>n</mi></mover><mi>i</mi></msub>";
        using var source = OperatorInput("<mrow>" + head + Fraction("a", "b") + "</mrow>", "sum " + script + " { a over b }");
        var function = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "func"));
        var side = Assert.Single(function.Element(Math + "fName")!.Elements(Math + (lowerCentered ? "sSup" : "sSub")));
        var vertical = Assert.Single(side.Element(Math + "e")!.Elements(Math + (lowerCentered ? "limLow" : "limUpp")));
        Assert.Equal("∑", vertical.Element(Math + "e")?.Value);
        Assert.Equal(lowerCentered ? "i" : "n", vertical.Element(Math + "lim")?.Value);
        Assert.Equal(lowerCentered ? "n" : "i", side.Element(Math + (lowerCentered ? "sup" : "sub"))?.Value);
        Assert.Equal("ab", Assert.Single(function.Element(Math + "e")!.Elements(Math + "f")).Value);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", true)]
    public async Task MathMlMixedBoundsRespectMovableLimitsWithoutAnAnnotation(string? movableLimits, bool centered)
    {
        var attributes = movableLimits is null ? "" : $" movablelimits=\"{movableLimits}\"";
        using var source = OperatorInput($"<mrow><msup><munder><mo{attributes}>∑</mo><mi>i</mi></munder><mi>n</mi></msup><mi>x</mi></mrow>", null);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var side = Assert.Single(equation.Descendants(Math + "sSup"));
        Assert.Equal("n", side.Element(Math + "sup")?.Value);
        if (centered)
        {
            Assert.Equal("i", side.Descendants(Math + "lim").Single().Value);
            Assert.Equal("x", equation.Element(Math + "func")?.Element(Math + "e")?.Value);
        }
        else
        {
            Assert.Equal("i", side.Descendants(Math + "nary").Single().Element(Math + "sub")?.Value);
            Assert.Equal("x", equation.Element(Math + "r")?.Value);
        }
    }

    [Fact]
    public async Task MixedBoundAnnotationsMustAgreeOnEachPlacement()
    {
        const string expression = "<mrow><msup><munder><mo>∑</mo><mi>i</mi></munder><mi>n</mi></msup><mi>x</mi></mrow>";
        using var source = OperatorInput(expression, "sum csub i to n x");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
    }

    [Fact]
    public async Task StarMathVerifiesUpperFirstBoundsAndUnbracedScriptedArguments()
    {
        const string sourceMath = """
            <mrow>
              <munderover><mo>∫</mo><msub><mi>a</mi><mi>i</mi></msub><msub><mi>b</mi><mi>i</mi></msub></munderover>
              <msup><mi>x</mi><mn>2</mn></msup>
            </mrow>
            """;
        using var source = OperatorInput(sourceMath, "int to b_i from a_i x^2");
        var function = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "func"));
        var upper = Assert.Single(function.Descendants(Math + "limUpp"));
        Assert.Equal("bi", upper.Element(Math + "lim")?.Element(Math + "sSub")?.Value);
        Assert.Equal("ai", upper.Descendants(Math + "limLow").Single().Element(Math + "lim")?.Element(Math + "sSub")?.Value);
        Assert.Equal("x2", function.Element(Math + "e")?.Element(Math + "sSup")?.Value);
    }

    [Theory]
    [InlineData("prod from i to n { x + y }")]
    [InlineData("sum from j to n { x + y }")]
    [InlineData("sum rsub i rsup n { x + y }")]
    [InlineData("sum from i to n x + y")]
    public async Task StarMathOperatorMustAgreeOnSymbolBoundsPlacementAndScope(string notation)
    {
        const string expression = """
            <mrow>
              <munderover><mo stretchy="false">∑</mo><mi>i</mi><mi>n</mi></munderover>
              <mrow><mi>x</mi><mo>+</mo><mi>y</mi></mrow>
            </mrow>
            """;
        using var source = OperatorInput(expression, notation);
        var sink = new DiagnosticSink();
        var target = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("StarMath authoring expression", Assert.Single(sink.Diagnostics).Message);
        Assert.Empty(target.Descendants(Math + "oMath"));
        Assert.Equal("Left Right", Text(target));
    }

    [Fact]
    public async Task ADefaultAccentRequiresAQualifiedAccentMapping()
    {
        const string expression = "<mover><mo>∑</mo><mrow><mo stretchy=\"false\">^</mo></mrow></mover>";
        using var source = OperatorInput(expression, null);
        var sink = new DiagnosticSink();
        var target = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("unqualified operator or accent", Assert.Single(sink.Diagnostics).Message);
        Assert.Empty(target.Descendants(Math + "oMath"));
    }

    [Fact]
    public async Task AnExplicitlyMovableInlineLimitMustAgreeWithStarMath()
    {
        const string expression = """
            <mrow><munder><mo movablelimits="true">∑</mo><mi>i</mi></munder><mi>x</mi></mrow>
            """;
        using var source = OperatorInput(expression, "sum from i x");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
    }

    private static MemoryStream OperatorInput(string expression, string? notation)
        => Linked(Paragraph(LinkedObject, "as-char"), Formula(notation is null ? expression : Annotated(expression, notation)), "text/xml");
}

using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    private const string Binomial = "<mtable><mtr><mtd><mi>n</mi></mtd></mtr><mtr><mtd><mi>k</mi></mtd></mtr></mtable>";

    [Theory]
    [InlineData("linethickness=\"0\"", "noBar")]
    [InlineData("linethickness=\"-.000pt\"", "noBar")]
    [InlineData("linethickness=\"00.0%\"", "noBar")]
    [InlineData("bevelled=\"true\"", "skw")]
    public async Task NativeFractionFormPreservesBothEditableArguments(string attributes, string type)
    {
        using var source = MatrixInput(FractionForm(attributes, "<msup><mi>n</mi><mn>2</mn></msup>", "<mi>k</mi>"));
        var fraction = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "f"));
        Assert.Equal(type, (string?)fraction.Element(Math + "fPr")?.Element(Math + "type")?.Attribute(Math + "val"));
        Assert.Equal("2", fraction.Element(Math + "num")?.Element(Math + "sSup")?.Element(Math + "sup")?.Value);
        Assert.Equal("k", fraction.Element(Math + "den")?.Value);
    }

    [Fact]
    public async Task ExplicitFractionDefaultsUseTheSameNativeBar()
    {
        using var baseline = MatrixInput(Fraction("n", "k"));
        using var source = MatrixInput(FractionForm("bevelled=\"false\" linethickness=\"medium\" numalign=\"center\" denomalign=\"center\"",
            "<mi>n</mi>", "<mi>k</mi>"));
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(source));
    }

    [Theory]
    [InlineData("linethickness=\"2pt\"", "rule thickness")]
    [InlineData("linethickness=\"0.0000000000000000000000000000001pt\"", "rule thickness")]
    [InlineData("numalign=\"left\"", "argument alignment")]
    public async Task UnmappedFractionMetricsRequireLossPermission(string attributes, string expected)
    {
        using var source = MatrixInput(FractionForm(attributes, "<mi>n</mi>", "<mi>k</mi>"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(expected, error.Diagnostic.Message);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var output = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        using var baseline = MatrixInput(Fraction("n", "k"));
        Assert.Equal(await ConvertBytes(baseline), output);
    }

    [Theory]
    [InlineData("bevelled=\"yes\"")]
    [InlineData("denomalign=\"middle\"")]
    public async Task InvalidFractionAttributesFailInLossyMode(string attributes)
    {
        using var source = MatrixInput(FractionForm(attributes, "<mi>n</mi>", "<mi>k</mi>"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source,
            UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
    }

    [Fact]
    public async Task StarMathBinomialUsesAnArrayUnderTheAuthoredScript()
    {
        using var source = MatrixInput(Annotated($"<msup>{Binomial}<mn>2</mn></msup>", "{binom n k}^2"));
        var script = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "sSup"));
        var array = Assert.Single(script.Descendants(Math + "eqArr"));
        Assert.Equal(Math + "e", array.Parent?.Name);
        Assert.Equal(["n", "k"], array.Elements(Math + "e").Select(operand => operand.Value));
        Assert.Equal("2", script.Element(Math + "sup")?.Value);
    }

    [Fact]
    public async Task PrefixFractionKeepsItsGroupedRelationAndTakesTheSecondSum()
    {
        const string sourceMath = "<msqrt><mfrac><mrow><mi>a</mi><mo>=</mo><mi>b</mi></mrow>"
            + "<mrow><mi>c</mi><mo>−</mo><mi>d</mi></mrow></mfrac></msqrt>";
        using var source = MatrixInput(Annotated(sourceMath, "sqrt frac {a=b} c - d"));
        var radical = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "rad"));
        var fraction = Assert.Single(radical.Descendants(Math + "f"));
        Assert.Equal(Math + "e", fraction.Parent?.Name);
        Assert.Equal("a=b", fraction.Element(Math + "num")?.Value);
        Assert.Equal("c−d", fraction.Element(Math + "den")?.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StarMathBeveledAndBarFractionsFoldFromTheLeft(bool outerSkewed)
    {
        var numerator = FractionForm(outerSkewed ? "" : "bevelled=\"true\"", "<mi>a</mi>", "<mi>b</mi>");
        var presentation = FractionForm(outerSkewed ? "bevelled=\"true\"" : "", numerator, "<mi>c</mi>");
        using var source = MatrixInput(Annotated(presentation, outerSkewed ? "a over b wideslash c" : "a wideslash b over c"));
        var fractions = ReadParagraph(await ConvertBytes(source)).Descendants(Math + "f").ToArray();
        Assert.Equal(2, fractions.Length);
        Assert.Equal(outerSkewed ? new[] { "skw", null } : new[] { null, "skw" }, fractions.Select(f =>
            (string?)f.Element(Math + "fPr")?.Element(Math + "type")?.Attribute(Math + "val")));
        Assert.Equal("c", fractions[0].Element(Math + "den")?.Value);
        Assert.Equal("a", fractions[1].Element(Math + "num")?.Value);
    }

    [Theory]
    [InlineData("binom k n", "binomial")]
    [InlineData("binom n k + z", "sibling")]
    [InlineData("n over k", "beveled")]
    [InlineData("n wideslash k", "barless")]
    public async Task FractionAuthoringMustAgreeOnItsArgumentsGroupingAndForm(string notation, string form)
    {
        var presentation = form switch
        {
            "sibling" => $"<mrow>{Binomial}<mo>+</mo><mi>z</mi></mrow>",
            "beveled" => FractionForm("bevelled=\"true\"", "<mi>n</mi>", "<mi>k</mi>"),
            "barless" => FractionForm("linethickness=\"0\"", "<mi>n</mi>", "<mi>k</mi>"),
            _ => Binomial
        };
        using var source = MatrixInput(Annotated(presentation, notation));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Empty(output.Descendants(Math + "oMath"));
        Assert.Equal("Left Right", Text(output));
    }

    private static string FractionForm(string attributes, string numerator, string denominator)
        => $"<mfrac {attributes}>{numerator}{denominator}</mfrac>";
}

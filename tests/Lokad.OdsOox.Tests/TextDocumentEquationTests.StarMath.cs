using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Theory]
    [InlineData("∞", "normal", "infinity", "p")]
    [InlineData("∞", "normal", "infty", "p")]
    [InlineData("ι", null, "%iota", "i")]
    [InlineData("ι", null, "%iiota", "i")]
    [InlineData("ϵ", null, "%epsilon", "i")]
    [InlineData("ε", null, "%varepsilon", "i")]
    [InlineData("Ω", "normal", "%OMEGA", "p")]
    [InlineData("Ω", null, "%iOMEGA", "i")]
    public async Task NamedStarMathSymbolsKeepTheQualifiedGlyphAndStyle(
        string glyph, string? variant, string notation, string style)
    {
        var attributes = variant is null ? "" : $" mathvariant=\"{variant}\"";
        using var source = OperatorInput($"<mi{attributes}>{glyph}</mi>", notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var run = Assert.Single(equation.Elements(Math + "r"));
        Assert.Equal(glyph, run.Element(Math + "t")?.Value);
        Assert.Equal(style, (string?)run.Element(Math + "rPr")?.Element(Math + "sty")?.Attribute(Math + "val"));
    }

    [Theory]
    [InlineData("θ", null, "%vartheta")]
    [InlineData("Ω", "normal", "%iOMEGA")]
    [InlineData("α", null, "%alphabet")]
    [InlineData("∞", null, "infinity")]
    public async Task AStarMathSymbolRequiresMatchingNameGlyphAndStyle(string glyph, string? variant, string notation)
    {
        var attributes = variant is null ? "" : $" mathvariant=\"{variant}\"";
        using var source = OperatorInput($"<mi{attributes}>{glyph}</mi>", notation);
        var sink = new DiagnosticSink();
        var paragraph = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("StarMath authoring expression", Assert.Single(sink.Diagnostics).Message);
        Assert.Empty(paragraph.Descendants(Math + "oMath"));
        Assert.Equal("Left Right", Text(paragraph));
    }

    [Theory]
    [InlineData("- x^2", true)]
    [InlineData("{ - x }^2", false)]
    public async Task AUnarySignAndPowerKeepTheirAuthoredScope(string notation, bool signOutside)
    {
        const string sign = "<mo stretchy=\"false\">−</mo>";
        var expression = signOutside
            ? "<mrow>" + sign + "<msup><mi>x</mi><mn>2</mn></msup></mrow>"
            : "<msup><mrow>" + sign + "<mi>x</mi></mrow><mn>2</mn></msup>";
        using var source = OperatorInput(expression, notation);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var power = Assert.Single(equation.Elements(Math + "sSup"));
        Assert.Equal("2", power.Element(Math + "sup")?.Value);
        Assert.Equal(signOutside ? "x" : "−x", power.Element(Math + "e")?.Value);
        if (signOutside) { Assert.Equal("−", Assert.Single(equation.Elements(Math + "r")).Value); }
    }

    [Fact]
    public async Task AnUnbracedUnarySignLeavesTheFollowingSumOutsideItsScope()
    {
        const string expression = "<mrow><mo>−</mo><mrow><mi>x</mi><mo>+</mo><mi>y</mi></mrow></mrow>";
        using var source = OperatorInput(expression, "- x + y");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
    }
}

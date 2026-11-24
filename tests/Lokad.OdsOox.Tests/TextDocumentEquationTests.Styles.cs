using System.Xml.Linq;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Fact]
    public async Task MathMlScopeSuppliesDefaultsAndHonorsInnerScopesAndTokenOverrides()
    {
        const string source = """
            <mrow><mstyle mathvariant="bold"><mi>a</mi><mi mathvariant="italic">b</mi>
            <mstyle mathvariant="normal"><mi>c</mi></mstyle><mn>2</mn></mstyle><mi>d</mi></mrow>
            """;
        using var input = MatrixInput(source);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "oMath"));
        Assert.Equal([("a", "b"), ("b", "i"), ("c", "p"), ("2", "b"), ("d", "i")], MathRunStyles(equation));
    }

    [Theory]
    [InlineData("nitalic", """<mi mathvariant="normal">b</mi>""", "b")]
    [InlineData("nbold", "<mi>b</mi>", "i")]
    public async Task StarMathResetsOnlyTheAuthoredStyleAxis(string reset, string inner, string expected)
    {
        var presentation = $"""
            <mstyle mathvariant="bold"><mrow><mi>a</mi><mo>+</mo><mstyle mathvariant="normal">{inner}</mstyle></mrow></mstyle>
            """;
        using var input = MatrixInput(Annotated(presentation, $"bold {{a + {reset} b}}"));
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "oMath"));
        Assert.Equal([("a", "bi"), ("+", "p"), ("b", expected)], MathRunStyles(equation));
    }

    [Theory]
    [InlineData("bold ital a", "bold-italic", "bi")]
    [InlineData("italic bold a", "bold-italic", "bi")]
    [InlineData("bold nbold a", "normal", "i")]
    public async Task ConsecutiveStarMathDirectivesShareOnePresentationScope(string source, string variant, string expected)
    {
        using var input = MatrixInput(Annotated($"""<mstyle mathvariant="{variant}"><mi>a</mi></mstyle>""", source));
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "oMath"));
        Assert.Equal([("a", expected)], MathRunStyles(equation));
    }

    [Theory]
    [InlineData("bold a^2", """<mstyle mathvariant="bold"><msup><mi>a</mi><mn>2</mn></msup></mstyle>""", "b")]
    [InlineData("{bold a}^2", """<msup><mstyle mathvariant="bold"><mi>a</mi></mstyle><mn>2</mn></msup>""", "p")]
    public async Task AStyleCanCoverTheScriptOrOnlyItsBase(string source, string presentation, string exponentStyle)
    {
        using var input = MatrixInput(Annotated(presentation, source));
        var script = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "sSup"));
        Assert.Equal([("a", "bi")], MathRunStyles(script.Element(Math + "e")!));
        Assert.Equal([("2", exponentStyle)], MathRunStyles(script.Element(Math + "sup")!));
    }

    [Fact]
    public async Task ItalicFunctionNameAndDifferentialRemainEditable()
    {
        const string presentation = """
            <mstyle mathvariant="italic"><mrow><mi mathvariant="italic">sin</mi><mi>x</mi><mi mathvariant="italic">dx</mi></mrow></mstyle>
            """;
        using var input = MatrixInput(Annotated(presentation, "italic {sin x dx}"));
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "oMath"));
        Assert.Equal([("sin", "i"), ("x", "i"), ("dx", "i")], MathRunStyles(equation));
    }

    [Theory]
    [InlineData("mtext", "word", "bold \"word\"", "bold", "1", "0")]
    [InlineData("mn", "2", "italic 2", "italic", "0", "1")]
    [InlineData("mn", "2", "bold italic 2", "bold-italic", "1", "1")]
    public async Task NormalMathTextRunsRetainQuotedTextAndSlantedNumbers(
        string element, string value, string starMath, string variant, string bold, string italic)
    {
        using var input = MatrixInput(Annotated($"""<mstyle mathvariant="{variant}"><{element}>{value}</{element}></mstyle>""", starMath));
        var run = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "r"));
        Assert.NotNull(run.Element(Math + "rPr")?.Element(Math + "nor"));
        Assert.Equal(value, run.Element(Math + "t")?.Value);
        var properties = run.Element(W + "rPr");
        Assert.Equal(bold, (string?)properties?.Element(W + "b")?.Attribute(W + "val"));
        Assert.Equal(italic, (string?)properties?.Element(W + "i")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("  where   café  ", "\"  where   café  \"")]
    [InlineData("one \"quoted\" { }", "\"one \\\"quoted\\\" { }\"")]
    [InlineData("C:\\path quote \\\" text", "\"C:\\path quote \\\\\" text\"")]
    public async Task UnstyledQuotedTextKeepsItsLiteralPayload(string value, string notation)
    {
        using var input = MatrixInput(Annotated($"<mtext>{value}</mtext>", notation));
        var run = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "r"));
        Assert.NotNull(run.Element(Math + "rPr")?.Element(Math + "nor"));
        var text = Assert.Single(run.Elements(Math + "t"));
        Assert.Equal(value, text.Value);
        Assert.Equal("preserve", (string?)text.Attribute(XNamespace.Xml + "space"));
    }

    [Fact]
    public async Task AnEscapedQuoteDoesNotExposeAClosingBraceInsideAFractionOperand()
    {
        const string presentation = """
            <mfrac><mrow><mtext>quote " }</mtext><mo>+</mo><mi>a</mi></mrow><mi>b</mi></mfrac>
            """;
        using var input = MatrixInput(Annotated(presentation, """{"quote \" }" + a} over b"""));
        var fraction = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "f"));
        Assert.Equal(["quote \" }", "+", "a"], fraction.Element(Math + "num")!.Descendants(Math + "t").Select(t => t.Value));
        Assert.Equal("b", fraction.Element(Math + "den")?.Value);
    }

    [Fact]
    public async Task AnEscapedQuoteDoesNotExposeALineBreakInsideAnEquationLabel()
    {
        const string presentation = """
            <mtable><mtr><mtd><mtext>quote " newline }</mtext></mtd></mtr><mtr><mtd><mi>a</mi></mtd></mtr></mtable>
            """;
        const string notation = """
            "quote \" newline }" newline a
            """;
        using var input = MatrixInput(Annotated(presentation, notation));
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "eqArr"));
        Assert.Equal(["quote \" newline }", "a"], equation.Elements(Math + "e").Select(e => e.Value));
    }

    [Theory]
    [InlineData("\"word\"", "Word")]
    [InlineData("\"word\"", "  word  ")]
    [InlineData("\"word", "word")]
    [InlineData("\"word\\\"", "word\\")]
    [InlineData("\"word\"\"extra\"", "word")]
    public async Task DifferentOrIncompleteQuotedTextCannotAuthorizeAnEquation(string notation, string value)
    {
        using var input = MatrixInput(Annotated($"<mtext>{value}</mtext>", notation));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("StarMath authoring expression", failure.Diagnostic.Message);

        input.Position = 0;
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(failure.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Empty(output.Descendants(Math + "oMath"));
    }

    [Theory]
    [InlineData("italic a")]
    [InlineData("nitalic a")]
    [InlineData("bold b")]
    [InlineData("a")]
    public async Task ContradictoryStyleOrContentCannotAuthorizeAnEquation(string source)
    {
        using var input = MatrixInput(Annotated("""<mstyle mathvariant="bold"><mi>a</mi></mstyle>""", source));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("StarMath authoring expression", failure.Diagnostic.Message);

        input.Position = 0;
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(failure.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Empty(output.Descendants(Math + "oMath"));
    }

    [Fact]
    public async Task ScopedSlantMustAgreeWithTheWriterIdentifierStyle()
    {
        using var input = MatrixInput(Annotated("""<mstyle mathvariant="normal"><mi>a</mi></mstyle>""", "nitalic a"));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("StarMath authoring expression", failure.Diagnostic.Message);
    }

    private static IEnumerable<(string Text, string? Style)> MathRunStyles(XElement equation)
        => equation.Descendants(Math + "r")
            .Select(run => (run.Value, (string?)run.Element(Math + "rPr")?.Element(Math + "sty")?.Attribute(Math + "val")));
}

using System.Xml.Linq;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Theory]
    [InlineData("font sans a", "sans-serif", true, "Arial", "0", "1")]
    [InlineData("font sans nitalic a", "sans-serif", false, "Arial", "0", "0")]
    [InlineData("bold font fixed italic a", "monospace", true, "Courier New", "1", "1")]
    [InlineData("font serif a", "normal", true, "Times New Roman", "0", "1")]
    [InlineData("font sans font fixed a", "monospace", true, "Courier New", "0", "1")]
    public async Task StarMathFamilyCommandsKeepTheAuthoredWeightAndSlant(string source, string variant,
        bool styledIdentifier, string font, string bold, string italic)
    {
        var identifier = styledIdentifier ? "<mi>a</mi>" : """<mi mathvariant="normal">a</mi>""";
        using var input = MatrixInput(Annotated($"""<mstyle mathvariant="{variant}">{identifier}</mstyle>""", source));
        var run = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "r"));
        Assert.Equal("a", run.Value);
        Assert.NotNull(run.Element(Math + "rPr")?.Element(Math + "nor"));
        var properties = run.Element(W + "rPr");
        Assert.Equal(font, WordEquationFont(run));
        Assert.Equal(bold, (string?)properties?.Element(W + "b")?.Attribute(W + "val"));
        Assert.Equal(italic, (string?)properties?.Element(W + "i")?.Attribute(W + "val"));
    }

    [Fact]
    public async Task WriterFamilyScopesLeaveGreekAndOperatorsInTheMathFontAndRestoreOuterFamilies()
    {
        const string presentation = """
            <mrow><mstyle mathvariant="sans-serif"><mi>a</mi><mo>+</mo><mi>α</mi><mo>+</mo>
                <mstyle mathvariant="monospace"><mn>2</mn><mo>+</mo><mstyle mathvariant="normal"><mtext>word</mtext></mstyle></mstyle>
                <mo>+</mo><mi>d</mi></mstyle><mo>+</mo><mi>e</mi></mrow>
            """;
        using var input = MatrixInput(Annotated(presentation, """font sans {a + %alpha + font fixed {2 + font serif "word"} + d} + e"""));
        var equation = ReadParagraph(await ConvertBytes(input));
        Assert.Equal([("a", "Arial"), ("+", null), ("α", null), ("+", null), ("2", "Courier New"), ("+", null),
            ("word", "Times New Roman"), ("+", null), ("d", "Arial"), ("+", null), ("e", null)], FamilyRuns(equation));
    }

    [Fact]
    public async Task PresentationFamiliesUseMathAlphabetsAndHonorTokenOverrides()
    {
        const string presentation = """
            <mstyle mathvariant="sans-serif-italic"><mi>a</mi><mi mathvariant="monospace">b</mi>
                <mi mathvariant="normal">c</mi><mn>2</mn><mtext>label</mtext><mi mathvariant="bold-sans-serif">α</mi></mstyle>
            """;
        using var input = MatrixInput(presentation);
        var eq = ReadParagraph(await ConvertBytes(input));
        Assert.Equal([("a", null), ("b", null), ("c", null), ("2", "Arial"), ("label", "Arial"), ("α", null)], FamilyRuns(eq));
        Assert.Equal(["sans-serif", "monospace", null, null, null, "sans-serif"], eq.Descendants(Math + "r")
            .Select(run => (string?)run.Element(Math + "rPr")?.Element(Math + "scr")?.Attribute(Math + "val")));
        Assert.Equal([("a", "i"), ("b", "p"), ("c", "p"), ("2", null), ("label", null), ("α", "b")], MathRunStyles(eq));
    }

    [Fact]
    public async Task DeclaredFormulaFamilyAndSizeComposeWithinOneOperand()
    {
        const string presentation = """
            <mrow><mstyle mathvariant="monospace"><mstyle mathsize="200%"><mi>a</mi></mstyle></mstyle><mo>+</mo><mi>b</mi></mrow>
            """;
        using var input = Linked(Paragraph(LinkedObject, "as-char"), Formula(Annotated(presentation, "font fixed {size * 2 a} + b")), "text/xml");
        AddFormulaSettings(input, """
            <config:config-item config:name="BaseFontHeight" config:type="short">20</config:config-item>
            <config:config-item config:name="CustomFontNameFixed" config:type="string">DejaVu Sans Mono</config:config-item>
            """);
        var sink = new DiagnosticSink();
        var equation = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal("Local Equation/settings.xml", Assert.Single(sink.Diagnostics).Part);
        Assert.Equal([("a", "DejaVu Sans Mono"), ("+", null), ("b", null)], FamilyRuns(equation));
        Assert.Equal([("a", "80"), ("+", "40"), ("b", "40")], MathSizes(equation));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    public async Task EmbeddedFormulaUsesTheWordRunFontNameBound(int length)
    {
        const string presentation = """<mstyle mathvariant="monospace"><mi>a</mi></mstyle>""";
        using var input = Linked(Paragraph(LinkedObject, "as-char"), Formula(Annotated(presentation, "font fixed a")), "text/xml");
        var family = new string('X', length);
        AddFormulaSettings(input, $"""
            <config:config-item config:name="CustomFontNameFixed" config:type="string">{family}</config:config-item>
            """);
        var sink = new DiagnosticSink();
        if (length == 31)
        {
            var equation = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
            Assert.Equal([("a", family)], FamilyRuns(equation));
            return;
        }

        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Same(error.Diagnostic, sink.Diagnostics.Last());
    }

    [Fact]
    public async Task AFontCommandInsideQuotedTextLeavesItsSettingsUnused()
    {
        const string presentation = """<mstyle mathvariant="bold"><mtext>font fixed</mtext></mstyle>""";
        using var input = Linked(Paragraph(LinkedObject, "as-char"), Formula(Annotated(presentation, "bold \"font fixed\"")), "text/xml");
        AddFormulaSettings(input, """
            <config:config-item config:name="CustomFontNameFixed" config:type="short">37</config:config-item>
            """);
        var sink = new DiagnosticSink();
        var equation = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal("Local Equation/settings.xml", Assert.Single(sink.Diagnostics).Part);
        Assert.Equal([("font fixed", null)], FamilyRuns(equation));
    }

    [Theory]
    [InlineData("font fixed a", """<mstyle mathvariant="sans-serif"><mi>a</mi></mstyle>""")]
    [InlineData("font sans nitalic a", """<mstyle mathvariant="sans-serif"><mi>a</mi></mstyle>""")]
    [InlineData("a", """<mi mathvariant="sans-serif-italic">a</mi>""")]
    public async Task StarMathFontDirectivesMustAgreeWithThePresentation(string notation, string presentation)
    {
        using var input = MatrixInput(Annotated(presentation, notation));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("StarMath authoring expression", failure.Diagnostic.Message);
        input.Position = 0;
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(failure.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Empty(output.Descendants(Math + "oMath"));
    }

    private static IEnumerable<(string Text, string? Font)> FamilyRuns(XElement equation)
        => equation.Descendants(Math + "r").Select(run => (run.Value, WordEquationFont(run)));

    private static string? WordEquationFont(XElement run)
        => (string?)run.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii");
}

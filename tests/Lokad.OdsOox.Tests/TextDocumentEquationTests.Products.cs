using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    private const string SlashRow = "<mrow><mi>a</mi><mo>/</mo><mi>b</mi></mrow>";
    private const string ReverseSlashRow = "<mrow><mi>a</mi><mo>∖</mo><mi>b</mi></mrow>";

    [Theory]
    [InlineData("a / b / c", "num", "a", "b")]
    [InlineData("a / {b / c}", "den", "b", "c")]
    public async Task FlatPresentationUsesAuthoredSlashGrouping(string notation, string nestedIn, string numerator, string denominator)
    {
        const string presentation = "<mrow><mi>a</mi><mo>/</mo><mi>b</mi><mo>/</mo><mi>c</mi></mrow>";
        using var source = MatrixInput(Annotated(presentation, notation));
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var outer = Assert.Single(equation.Elements(Math + "f"));
        var inner = Assert.Single(outer.Descendants(Math + "f"));
        Assert.Equal(Math + nestedIn, inner.Parent?.Name);
        Assert.Equal("lin", (string?)outer.Element(Math + "fPr")?.Element(Math + "type")?.Attribute(Math + "val"));
        Assert.Equal("lin", (string?)inner.Element(Math + "fPr")?.Element(Math + "type")?.Attribute(Math + "val"));
        Assert.Equal(numerator, inner.Element(Math + "num")?.Value);
        Assert.Equal(denominator, inner.Element(Math + "den")?.Value);
    }

    [Fact]
    public async Task ProductBeforeAndAfterSlashKeepsTheSlashOperandBoundary()
    {
        const string presentation = "<mrow><mi>a</mi><mo>×</mo><mi>b</mi><mo>/</mo><mi>c</mi><mo>⋅</mo><mi>d</mi></mrow>";
        using var source = MatrixInput(Annotated(presentation, "a times b slash c cdot d"));
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var fraction = Assert.Single(equation.Elements(Math + "f"));
        Assert.Equal("a×b", fraction.Element(Math + "num")?.Value);
        Assert.Equal("c", fraction.Element(Math + "den")?.Value);
        Assert.Equal(["⋅", "d"], equation.Elements(Math + "r").Select(run => run.Value));
    }

    [Fact]
    public async Task StoredBarAndInfixSlashKeepBothFractionForms()
    {
        const string presentation = "<mrow><mfrac><mrow><mi>a</mi><mo>+</mo><mi>b</mi></mrow><mi>c</mi></mfrac><mo>/</mo><mi>d</mi></mrow>";
        using var source = MatrixInput(Annotated(presentation, "{a+b} over c / d"));
        var outer = Assert.Single(Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath")).Elements(Math + "f"));
        var inner = Assert.Single(outer.Descendants(Math + "f"));
        Assert.Equal(Math + "num", inner.Parent?.Name);
        Assert.Null(inner.Element(Math + "fPr"));
        Assert.Equal("d", outer.Element(Math + "den")?.Value);
    }

    [Fact]
    public async Task AWholeBracedSumCanSupplyAnOperandButBracingTheWholeProductCannot()
    {
        const string presentation = "<mrow><mrow><mi>a</mi><mo>+</mo><mi>b</mi></mrow><mo>/</mo><mi>c</mi></mrow>";
        using var grouped = MatrixInput(Annotated(presentation, "{a+b} / c"));
        var fraction = Assert.Single(ReadParagraph(await ConvertBytes(grouped)).Descendants(Math + "f"));
        Assert.Equal("a+b", fraction.Element(Math + "num")?.Value);

        using var mismatched = MatrixInput(Annotated(presentation, "{a+b / c}"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(mismatched));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
    }

    [Fact]
    public async Task PresentationOnlySlashStaysLiteral()
    {
        using var source = MatrixInput(SlashRow);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        Assert.Equal(["a", "/", "b"], equation.Elements(Math + "r").Select(run => run.Value));
    }

    [Theory]
    [InlineData("a bslash b")]
    [InlineData("a setminus b")]
    public async Task FixedReverseSlashKeepsItsGlyphAndOperands(string notation)
    {
        using var source = MatrixInput(Annotated(ReverseSlashRow, notation));
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        Assert.Equal(["a", "∖", "b"], equation.Elements(Math + "r").Select(run => run.Value));
    }

    [Fact]
    public async Task WideReverseSlashRequiresLossPermissionAndKeepsTheGlyph()
    {
        using var source = MatrixInput(Annotated(ReverseSlashRow, "a widebslash b"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("wide reverse slash", error.Diagnostic.Message);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        var equation = Assert.Single(output.Descendants(Math + "oMath"));
        Assert.Equal(["a", "∖", "b"], equation.Elements(Math + "r").Select(run => run.Value));
    }

    [Theory]
    [InlineData("a div b")]
    [InlineData("a / {b / c}")]
    [InlineData("a / {b")]
    public async Task MisalignedProductAnnotationDoesNotEmitAnEditableEquation(string notation)
    {
        using var source = MatrixInput(Annotated(SlashRow, notation));
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("StarMath authoring expression", Assert.Single(sink.Diagnostics).Message);
        Assert.Empty(output.Descendants(Math + "oMath"));
        Assert.Equal("Left Right", Text(output));
    }

    [Fact]
    public async Task FlatSlashChainThatExceedsTheMathDepthUsesTheOmissionPolicy()
    {
        var operands = Enumerable.Repeat("x", 90).ToArray();
        var row = string.Join("<mo>/</mo>", operands.Select(operand => $"<mi>{operand}</mi>"));
        using var source = MatrixInput(Annotated($"<mrow>{row}</mrow>", string.Join(" / ", operands)));
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("StarMath authoring expression", Assert.Single(sink.Diagnostics).Message);
        Assert.Empty(output.Descendants(Math + "oMath"));
    }
}

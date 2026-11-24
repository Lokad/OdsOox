using System.IO.Compression;
using System.Xml.Linq;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    private static readonly XNamespace Word2010 = "http://schemas.microsoft.com/office/word/2010/wordml";

    [Fact]
    public async Task ColorInheritsThroughNativeControlsAndCanResetOneOperand()
    {
        const string source = """
            <mrow><mstyle mathcolor="#abc"><mfenced><mfrac><msqrt><mi>x</mi></msqrt>
            <mi mathcolor="black">y</mi></mfrac></mfenced></mstyle><mi>z</mi></mrow>
            """;
        using var input = MatrixInput(source);
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "oMath"));
        foreach (var name in new[] { "dPr", "fPr", "radPr" })
        {
            var control = Assert.Single(equation.Descendants(Math + name)).Element(Math + "ctrlPr");
            Assert.Equal("AABBCC", ColorOf(control));
        }
        Assert.Equal([("x", "AABBCC"), ("y", "000000"), ("z", null)], ColoredRuns(equation));
    }

    [Theory]
    [InlineData("color green a", "green", "008000")]
    [InlineData("CoLoR limE a", "lime", "00FF00")]
    [InlineData("color hex 123456 a", "#123456", "123456")]
    [InlineData("color rgb 18 52 86 a", "#123456", "123456")]
    public async Task VerifiedStarMathColorUsesItsExactSrgbValue(string notation, string value, string native)
    {
        using var input = MatrixInput(Annotated($"""<mstyle mathcolor="{value}"><mi>a</mi></mstyle>""", notation));
        Assert.Equal([("a", native)], ColoredRuns(ReadParagraph(await ConvertBytes(input))));
    }

    [Fact]
    public async Task ColorAndWeightHaveIndependentNestedScopes()
    {
        const string presentation = """
            <mstyle mathvariant="bold"><mstyle mathcolor="red"><mrow><mi>a</mi><mo>+</mo>
            <mstyle mathcolor="blue"><mi>b</mi></mstyle></mrow></mstyle></mstyle>
            """;
        using var input = MatrixInput(Annotated(presentation, "bold color red {a + color blue b}"));
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "oMath"));
        Assert.Equal([("a", "FF0000"), ("+", "FF0000"), ("b", "0000FF")], ColoredRuns(equation));
        Assert.Equal([("a", "bi"), ("+", "p"), ("b", "bi")], MathRunStyles(equation));
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(64, "25098")]
    [InlineData(255, "100000")]
    public async Task WriterRgbaPreservesTransparencyFromTheVerifiedAuthoringSource(int transparency, string? alpha)
    {
        const string presentation = """<mstyle mathcolor="#123456"><mfrac><mi>a</mi><mi>b</mi></mfrac></mstyle>""";
        using var input = MatrixInput(Annotated(presentation, $"color rgba 18 52 86 {transparency} {{a over b}}"));
        var bytes = await ConvertBytes(input);
        var equation = Assert.Single(ReadParagraph(bytes).Descendants(Math + "oMath"));
        var rule = Assert.Single(equation.Descendants(Math + "ctrlPr"));
        Assert.Equal("123456", ColorOf(rule));
        Assert.Equal([("a", "123456"), ("b", "123456")], ColoredRuns(equation));
        var fills = equation.Descendants(Word2010 + "alpha").ToArray();
        Assert.Equal(alpha is null ? [] : [alpha, alpha, alpha], fills.Select(f => (string?)f.Attribute(Word2010 + "val")));
        using var package = new ZipArchive(new MemoryStream(bytes));
        if (alpha is null) { Assert.Null(package.GetEntry("word/settings.xml")); }
        else
        {
            var settings = Read(package, "word/settings.xml");
            var mode = Assert.Single(settings.Descendants(W + "compatSetting"), e => (string?)e.Attribute(W + "name") == "compatibilityMode");
            Assert.Equal("14", (string?)mode.Attribute(W + "val"));
        }
    }

    [Fact]
    public async Task AnAccentMarkAndItsOperandCanHaveDifferentColors()
    {
        using var input = MatrixInput("""<mover accent="true" mathcolor="blue"><mi>x</mi><mo stretchy="false" mathcolor="red">^</mo></mover>""");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "oMath"));
        Assert.Equal("FF0000", ColorOf(Assert.Single(equation.Descendants(Math + "ctrlPr"))));
        Assert.Equal([("x", "0000FF")], ColoredRuns(equation));
    }

    [Fact]
    public async Task CombiningAnOperatorWithItsFollowingOperandKeepsTheOriginalHeadScope()
    {
        const string presentation = """
            <mrow><msub mathcolor="red"><mo stretchy="false">∑</mo><mi mathcolor="blue">i</mi></msub><mi>x</mi></mrow>
            """;
        using var input = MatrixInput(presentation);
        var sum = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "nary"));
        Assert.Equal("FF0000", ColorOf(Assert.Single(sum.Descendants(Math + "ctrlPr"))));
        Assert.Equal([("i", "0000FF"), ("x", null)], ColoredRuns(sum));
    }

    [Fact]
    public async Task AColoredMatrixRowDoesNotSetTheNextRowsColor()
    {
        const string presentation = """
            <mtable mathcolor="green"><mtr mathcolor="red"><mtd><mi>a</mi></mtd><mtd><mi mathcolor="blue">b</mi></mtd></mtr>
            <mtr><mtd><mi>c</mi></mtd></mtr></mtable>
            """;
        using var input = MatrixInput(presentation);
        var matrix = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "m"));
        Assert.Equal([("a", "FF0000"), ("b", "0000FF"), ("c", "008000")], ColoredRuns(matrix));
    }

    [Fact]
    public async Task SystemColorNamesRequireLossPermissionAndRetainInheritedSrgb()
    {
        using var input = MatrixInput("""<mstyle mathcolor="red"><mi mathcolor="Window">a</mi></mstyle>""");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("foreground color", error.Diagnostic.Message);
        input.Position = 0;
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal([("a", "FF0000")], ColoredRuns(output));
    }

    [Fact]
    public async Task UniformExpandedDelimiterPaintBelongsOnlyToTheMarks()
    {
        using var input = MatrixInput("""<mrow><mo mathcolor="red">(</mo><mi>x</mi><mo mathcolor="red">)</mo></mrow>""");
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "oMath"));
        Assert.Equal("FF0000", ColorOf(Assert.Single(equation.Descendants(Math + "ctrlPr"))));
        Assert.Equal([("x", null)], ColoredRuns(equation));
    }

    [Fact]
    public async Task IndependentlyColoredDelimiterMarksRequireLossPermissionAndKeepTheirColors()
    {
        using var input = MatrixInput("""<mrow><mo mathcolor="red">(</mo><mi>x</mi><mo mathcolor="blue">)</mo></mrow>""");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("delimiter marks", error.Diagnostic.Message);
        input.Position = 0;
        var sink = new DiagnosticSink();
        var equation = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Empty(equation.Descendants(Math + "d"));
        Assert.Equal([("(", "FF0000"), ("x", null), (")", "0000FF")], ColoredRuns(equation));
    }

    [Theory]
    [InlineData("color rgb 18 52 87 a")]
    [InlineData("color rgba 18 52 86 256 a")]
    [InlineData("a")]
    public async Task ConflictingColorAnnotationCannotAuthorizeAnEditableEquation(string notation)
    {
        using var input = MatrixInput(Annotated("""<mstyle mathcolor="#123456"><mi>a</mi></mstyle>""", notation));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
        input.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Empty(ReadParagraph(bytes).Descendants(Math + "oMath"));
    }

    private static IEnumerable<(string Text, string? Rgb)> ColoredRuns(XElement equation)
        => equation.Descendants(Math + "r").Select(run => (run.Value, ColorOf(run)));

    private static string? ColorOf(XElement? node)
        => (string?)node?.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val");
}

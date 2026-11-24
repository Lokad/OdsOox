using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    private const string CenteredLines = "<mtable><mtr><mtd><mi>x</mi></mtd></mtr><mtr><mtd><mi>y</mi></mtd></mtr></mtable>";

    [Fact]
    public async Task MultilineEquationKeepsAGroupedRelationAndItsEmptyRow()
    {
        const string presentation = """
            <mtable>
              <mtr><mtd><mrow><mi>x</mi><mo>=</mo><mi>y</mi></mrow></mtd></mtr>
              <mtr><mtd><mrow/></mtd></mtr>
              <mtr><mtd><mrow><mrow><mi>a</mi><mo>+</mo><mi>b</mi><mo>+</mo><mi>c</mi></mrow><mo>=</mo><mi>d</mi></mrow></mtd></mtr>
            </mtable>
            """;
        using var source = MatrixInput(Annotated(presentation, "x=y newline newline {a+b+c}=d"));
        var array = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "eqArr"));
        Assert.Equal(["x=y", "", "a+b+c=d"], array.Elements(Math + "e").Select(row => row.Value));
    }

    [Theory]
    [InlineData("<mi>x</mi>", "x newline", "x,")]
    [InlineData("<mrow/>", "newline", ",")]
    [InlineData("<mtable><mtr><mtd><mi>x</mi></mtd></mtr><mtr><mtd><mrow/></mtd></mtr></mtable>",
        "x newline newline", "x,,")]
    public async Task StarMathRestoresTheLastBlankLineOmittedByWriter(string presentation, string notation, string expected)
    {
        using var source = MatrixInput(Annotated(presentation, notation));
        var array = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "eqArr"));
        Assert.Equal(expected.Split(','), array.Elements(Math + "e").Select(row => row.Value));
    }

    [Fact]
    public async Task MultilineEquationCanStartWithAnEditableBinomial()
    {
        var presentation = "<mtable><mtr><mtd>" + Binomial + "</mtd></mtr><mtr><mtd>" + Fraction("a", "b") + "</mtd></mtr></mtable>";
        using var source = MatrixInput(Annotated(presentation, "binom n k newline frac a b"));
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "oMath"));
        var rows = Assert.Single(equation.Elements(Math + "eqArr")).Elements(Math + "e").ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Equal(["n", "k"], Assert.Single(rows[0].Elements(Math + "eqArr")).Elements(Math + "e").Select(arg => arg.Value));
        Assert.Equal("b", Assert.Single(rows[1].Elements(Math + "f")).Element(Math + "den")?.Value);
    }

    [Theory]
    [InlineData("left", "alignl")]
    [InlineData("right", "alignr")]
    public async Task UniformSideAlignmentUsesAnEditableColumn(string alignment, string command)
    {
        var presentation = CenteredLines.Replace("<mtd>", $"<mtd columnalign=\"{alignment}\">", StringComparison.Ordinal);
        using var source = MatrixInput(Annotated(presentation, $"{command} x newline {command} y"));
        var matrix = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "m"));
        Assert.Equal(alignment, (string?)Assert.Single(matrix.Descendants(Math + "mcJc")).Attribute(Math + "val"));
        Assert.Equal(["x", "y"], matrix.Elements(Math + "mr").Select(row => Assert.Single(row.Elements(Math + "e")).Value));
    }

    [Fact]
    public async Task MixedLineAlignmentRequiresLossPermissionAndKeepsEveryLine()
    {
        var presentation = CenteredLines.Replace("<mtd><mi>x", "<mtd columnalign=\"left\"><mi>x", StringComparison.Ordinal);
        using var source = MatrixInput(Annotated(presentation, "alignl x newline alignc y"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("Inconsistent MathML cell alignment", error.Diagnostic.Message);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var target = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        var array = Assert.Single(target.Descendants(Math + "eqArr"));
        Assert.Equal(["x", "y"], array.Elements(Math + "e").Select(row => row.Value));
    }

    [Theory]
    [InlineData("y newline x")]
    [InlineData("x newline newline y")]
    [InlineData("x newline alignr y")]
    public async Task MultilineAnnotationMustAgreeOnRowOrderBreaksAndAlignment(string notation)
    {
        using var source = MatrixInput(Annotated(CenteredLines, notation));
        var sink = new DiagnosticSink();
        var target = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("StarMath authoring expression", Assert.Single(sink.Diagnostics).Message);
        Assert.Empty(target.Descendants(Math + "oMath"));
        Assert.Equal("Left Right", Text(target));
    }

    [Fact]
    public async Task AQuotedLineKeywordInAnOrdinaryMatrixIsStillAFunctionName()
    {
        const string presentation = "<mtable><mtr><mtd><mi mathvariant=\"normal\">newline</mi></mtd></mtr><mtr><mtd><mi>k</mi></mtd></mtr></mtable>";
        using var source = MatrixInput(Annotated(presentation, "matrix {func &quot;newline&quot; ## k}"));
        var matrix = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "m"));
        Assert.Equal(["newline", "k"], matrix.Elements(Math + "mr").Select(row => row.Value));
    }

    [Fact]
    public async Task ALineKeywordUsedAsAFunctionNameDoesNotConsumeTheNextSeparator()
    {
        const string presentation = "<mtable><mtr><mtd><mi>newline</mi></mtd></mtr><mtr><mtd><mi>k</mi></mtd></mtr></mtable>";
        using var source = MatrixInput(Annotated(presentation, "func newline newline k"));
        var array = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "eqArr"));
        Assert.Equal(["newline", "k"], array.Elements(Math + "e").Select(row => row.Value));
    }

    [Fact]
    public async Task LineSeparatorCanFollowANumericLiteralWithoutASpace()
    {
        const string presentation = "<mtable><mtr><mtd><mn>1</mn></mtd></mtr><mtr><mtd><mn>2</mn></mtd></mtr></mtable>";
        using var source = MatrixInput(Annotated(presentation, "1newline 2"));
        var array = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "eqArr"));
        Assert.Equal(["1", "2"], array.Elements(Math + "e").Select(row => row.Value));
    }
}

using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Fact]
    public async Task VerifiedStarMathDistinguishesAColumnMatrixFromAStack()
    {
        var presentation = "<mtable><mtr><mtd><mi>a</mi></mtd></mtr><mtr><mtd>" + Fraction("b", "c")
            + "</mtd></mtr><mtr><mtd><mi>d</mi></mtd></mtr></mtable>";
        using var presentationOnly = MatrixInput(presentation);
        using var matrixSource = MatrixInput(Annotated(presentation, "matrix { a ## { b over c } ## d }"));
        var native = await ConvertBytes(presentationOnly);
        Assert.Equal(native, await ConvertBytes(matrixSource));
        var matrix = Assert.Single(ReadParagraph(native).Descendants(Math + "m"));
        var matrixCells = matrix.Elements(Math + "mr").Select(row => Assert.Single(row.Elements(Math + "e"))).ToArray();
        Assert.Equal(["a", "bc", "d"], matrixCells.Select(cell => cell.Value));
        Assert.Equal("c", matrixCells[1].Element(Math + "f")?.Element(Math + "den")?.Value);

        using var stackSource = MatrixInput(Annotated(presentation, "stack { a # { b over c } # d }"));
        var equation = Assert.Single(ReadParagraph(await ConvertBytes(stackSource)).Descendants(Math + "oMath"));
        var stack = Assert.Single(equation.Elements(Math + "eqArr"));
        var arguments = stack.Elements(Math + "e").ToArray();
        Assert.Equal(["a", "bc", "d"], arguments.Select(arg => arg.Value));
        Assert.Equal("b", arguments[1].Element(Math + "f")?.Element(Math + "num")?.Value);
    }

    [Fact]
    public async Task RaggedRowsPadEmptyCellsAndApplyColumnAlignmentAtEachLevel()
    {
        const string presentation = """
            <mtable>
              <mtr columnalign="left right">
                <mtd><mi>a</mi></mtd><mtd><mi>b</mi></mtd><mtd><mi>c</mi></mtd>
              </mtr>
              <mtr columnalign="right">
                <mtd columnalign="left" columnspan="+01"><mi>d</mi></mtd><mtd><mi>e</mi></mtd>
              </mtr>
              <mtr/>
            </mtable>
            """;
        using var source = MatrixInput(presentation);
        var matrix = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "m"));
        Assert.Equal(["1", "2"], matrix.Descendants(Math + "count").Select(e => (string?)e.Attribute(Math + "val")));
        Assert.Equal(["left", "right"], matrix.Descendants(Math + "mcJc").Select(e => (string?)e.Attribute(Math + "val")));
        var rows = matrix.Elements(Math + "mr").Select(row => row.Elements(Math + "e").Select(cell => cell.Value).ToArray()).ToArray();
        Assert.Equal(3, rows.Length);
        Assert.Equal(["a", "b", "c"], rows[0]);
        Assert.Equal(["d", "e", ""], rows[1]);
        Assert.Equal(["", "", ""], rows[2]);
    }

    [Fact]
    public async Task InconsistentCellAlignmentKeepsAllCellsWithTheTableDefault()
    {
        const string presentation = """
            <mtable columnalign="right">
              <mtr><mtd columnalign="left"><mi>a</mi></mtd><mtd><mi>b</mi></mtd></mtr>
              <mtr><mtd><mi>c</mi></mtd><mtd><mi>d</mi></mtd></mtr>
            </mtable>
            """;
        using var source = MatrixInput(presentation);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("Inconsistent MathML cell alignment", error.Diagnostic.Message);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var output = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        var matrix = Assert.Single(ReadParagraph(output).Descendants(Math + "m"));
        Assert.Equal("2", (string?)Assert.Single(matrix.Descendants(Math + "count")).Attribute(Math + "val"));
        Assert.Equal("right", (string?)Assert.Single(matrix.Descendants(Math + "mcJc")).Attribute(Math + "val"));
        Assert.Equal(["ab", "cd"], matrix.Elements(Math + "mr").Select(row => row.Value));
    }

    [Theory]
    [InlineData("matrix { alignl a # b ## alignl d # c }")]
    [InlineData("matrix { alignl a # b # alignl c # d }")]
    [InlineData("matrix { alignr a # b ## alignl c # d }")]
    public async Task StarMathMatrixAnnotationMustAgreeOnCellsRowsAndAlignment(string notation)
    {
        const string presentation = """
            <mtable columnalign="left center">
              <mtr><mtd><mi>a</mi></mtd><mtd><mi>b</mi></mtd></mtr>
              <mtr><mtd><mi>c</mi></mtd><mtd><mi>d</mi></mtd></mtr>
            </mtable>
            """;
        using var source = MatrixInput(Annotated(presentation, notation));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var target = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Empty(target.Descendants(Math + "oMath"));
        Assert.Equal("Left Right", Text(target));
    }

    [Theory]
    [InlineData("<mtd><mi>x</mi></mtd>", "parent or child")]
    [InlineData("""<mtable columnalign="start"><mtr><mtd><mi>x</mi></mtd></mtr></mtable>""", "column alignment")]
    [InlineData("""<mtable><mtr><mtd rowspan="0"><mi>x</mi></mtd></mtr></mtable>""", "cell span")]
    public async Task InvalidMatrixStructureAndValuesAreFatal(string presentation, string message)
    {
        using var source = MatrixInput(presentation);
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(
            source, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Contains(message, error.Diagnostic.Message);
    }

    [Fact]
    public async Task SpanningMatrixCellsAreDiagnosedBeforePlacementCanChange()
    {
        const string presentation = """<mtable><mtr><mtd columnspan="2"><mi>x</mi></mtd></mtr></mtable>""";
        using var source = MatrixInput(presentation);
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("Spanning MathML matrix cells", Assert.Single(sink.Diagnostics).Message);
        Assert.Empty(output.Descendants(Math + "oMath"));
        Assert.Equal("Left Right", Text(output));
    }

    [Fact]
    public Task MatrixAdmissionRefusalRefundsTheSharedAllowance()
        => CheckAdmissionRefusal("<mtable><mtr>" + string.Concat(Enumerable.Repeat("<mtd><mi>x</mi></mtd>", 64)) + "</mtr></mtable>");

    private static MemoryStream MatrixInput(string expression)
        => Linked(Paragraph(LinkedObject, "as-char"), Formula(expression), "text/xml");
}

using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Fact]
    public async Task PhantomKeepsItsInferredRowEditableAndReservesItsDimensions()
    {
        const string contents = "<mi>a</mi><mo>+</mo><mi>b</mi>";
        using var inferred = MatrixInput($"<mphantom>{contents}</mphantom>");
        using var explicitRow = MatrixInput($"<mphantom><mrow>{contents}</mrow></mphantom>");
        var bytes = await ConvertBytes(inferred);
        Assert.Equal(bytes, await ConvertBytes(explicitRow));

        var phantom = Assert.Single(ReadParagraph(bytes).Descendants(Math + "phant"));
        var visibility = Assert.Single(phantom.Element(Math + "phantPr")!.Elements());
        Assert.Equal(Math + "show", visibility.Name);
        Assert.Equal("0", (string?)visibility.Attribute(Math + "val"));
        Assert.Equal(["a", "+", "b"], phantom.Element(Math + "e")!.Elements(Math + "r").Select(run => run.Value));
    }

    [Fact]
    public async Task EmptyPhantomDoesNotReserveSpaceForTheWordPlaceholder()
    {
        using var input = MatrixInput(Annotated("<mrow><mphantom><mrow/></mphantom><mo>+</mo><mi>x</mi></mrow>", "phantom {} + x"));
        var math = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "oMath"));
        var phantom = Assert.Single(math.Elements(Math + "phant"));
        Assert.Equal([(Math + "show", "0"), (Math + "zeroWid", "1"), (Math + "zeroAsc", "1"), (Math + "zeroDesc", "1")],
            phantom.Element(Math + "phantPr")!.Elements().Select(property => (property.Name, (string?)property.Attribute(Math + "val"))));
        Assert.Empty(phantom.Element(Math + "e")!.Elements());
        Assert.Equal(["+", "x"], math.Elements(Math + "r").Select(run => run.Value));
    }

    [Theory]
    [InlineData("phantom a^2 + x", "<mphantom><msup><mi>a</mi><mn>2</mn></msup></mphantom>", "phant", "e", "sSup")]
    [InlineData("{phantom a}^2 + x", "<msup><mphantom><mi>a</mi></mphantom><mn>2</mn></msup>", "sSup", "e", "phant")]
    [InlineData("a^phantom 2 + x", "<msup><mi>a</mi><mphantom><mn>2</mn></mphantom></msup>", "sSup", "sup", "phant")]
    public async Task StarMathPhantomKeepsVisibilityScopedToTheAuthoredPower(
        string source, string firstTerm, string container, string argument, string contained)
    {
        using var input = MatrixInput(Annotated($"<mrow>{firstTerm}<mo>+</mo><mi>x</mi></mrow>", source));
        var math = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "oMath"));
        var outer = Assert.Single(math.Descendants(Math + container));
        var inner = Assert.Single(math.Descendants(Math + contained));
        Assert.Same(outer.Element(Math + argument), inner.Parent);
        Assert.Equal(["+", "x"], math.Elements(Math + "r").Select(run => run.Value));
    }

    [Theory]
    [InlineData("{a+b} + x")]
    [InlineData("phantom a+b + x")]
    [InlineData("phantom {a+c} + x")]
    public async Task AConflictingStarMathPhantomNeverChangesWhichOperandsAreHidden(string source)
    {
        const string presentation = "<mrow><mphantom><mrow><mi>a</mi><mo>+</mo><mi>b</mi></mrow></mphantom><mo>+</mo><mi>x</mi></mrow>";
        using var input = MatrixInput(Annotated(presentation, source));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("StarMath authoring expression", error.Diagnostic.Message);

        input.Position = 0;
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Empty(output.Descendants(Math + "oMath"));
    }
}

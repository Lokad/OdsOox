using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Theory]
    [InlineData("hat", "^", false, "\u02C6")]
    [InlineData("dot", "˙", false, "\u0307")]
    [InlineData("tilde", "~", false, "\u02DC")]
    [InlineData("widevec", "\u20D7", true, "\u20D7")]
    public async Task VerifiedMathAccentsUseNativeCharactersAndKeepTheBase(
        string command, string sourceMark, bool stretchy, string targetMark)
    {
        using var source = AccentInput(
            AccentMarkup("<mi>x</mi>", sourceMark, stretchy), command + " x");
        var paragraph = ReadParagraph(await ConvertBytes(source));
        var accent = Assert.Single(paragraph.Descendants(Math + "acc"));
        Assert.Equal(targetMark, (string?)accent.Element(Math + "accPr")?.Element(Math + "chr")?.Attribute(Math + "val"));
        Assert.Equal("x", accent.Element(Math + "e")?.Value);
        Assert.Equal(["Left ", " Right"], paragraph.Elements(W + "r").Select(Text));
    }

    [Theory]
    [InlineData("overline", "mover", "accent", "¯", "top")]
    [InlineData("underline", "munder", "accentunder", "\u0332", "bot")]
    public async Task EquationBarsKeepTheirPositionAndTheCompleteArgument(
        string command, string element, string attribute, string mark, string position)
    {
        var expression = $"<{element} {attribute}=\"true\">{Fraction("a", "b")}<mo>{mark}</mo></{element}>";
        using var source = AccentInput(expression, command + " { a over b }");
        var bar = Assert.Single(ReadParagraph(await ConvertBytes(source)).Descendants(Math + "bar"));
        Assert.Equal(position, (string?)bar.Element(Math + "barPr")?.Element(Math + "pos")?.Attribute(Math + "val"));
        var fraction = Assert.Single(bar.Element(Math + "e")!.Elements(Math + "f"));
        Assert.Equal("a", fraction.Element(Math + "num")?.Value);
        Assert.Equal("b", fraction.Element(Math + "den")?.Value);
    }

    [Theory]
    [InlineData("widehat", "^", true, "\u0302", "limited accent width")]
    [InlineData("vec", "\u20D7", false, "\u20D7", "stretching accent")]
    public async Task AccentWidthChangesRequirePermissionAndRetainEditableMath(
        string command, string sourceMark, bool stretchy, string targetMark, string message)
    {
        using var source = AccentInput(AccentMarkup("<mrow><mi>a</mi><mo>+</mo><mi>b</mi></mrow>", sourceMark, stretchy),
            command + " { a + b }");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains(message, error.Diagnostic.Message);
        source.Position = 0;
        var sink = new DiagnosticSink();
        var target = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        var accent = Assert.Single(target.Descendants(Math + "acc"));
        Assert.Equal(targetMark, (string?)accent.Element(Math + "accPr")?.Element(Math + "chr")?.Attribute(Math + "val"));
        Assert.Equal("a+b", accent.Element(Math + "e")?.Value);
    }

    [Theory]
    [InlineData("hat x")]
    [InlineData("widehat y")]
    public async Task StarMathAccentMustAgreeOnTheMarkWidthAndBase(string notation)
    {
        using var source = AccentInput(AccentMarkup("<mi>x</mi>", "^", true), notation);
        var sink = new DiagnosticSink();
        var target = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains("StarMath authoring expression", Assert.Single(sink.Diagnostics).Message);
        Assert.Empty(target.Descendants(Math + "oMath"));
        Assert.Equal("Left Right", Text(target));
    }

    [Theory]
    [InlineData("""<mover accent="true"><mi>x</mi></mover>""", "wrong number")]
    [InlineData("""<mover accent="true"><mi>x</mi><mo stretchy="long">^</mo></mover>""", "stretchy value")]
    public async Task InvalidAccentStructureAndValuesAreFatal(string expression, string message)
    {
        using var source = AccentInput(expression);
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(
            source, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Contains(message, error.Diagnostic.Message);
    }

    [Theory]
    [InlineData("""<mover accent="false"><mi>x</mi><mo>^</mo></mover>""", "over- or underscript")]
    [InlineData("""<munder accentunder="true"><mi>x</mi><mi>y</mi></munder>""", "single operator mark")]
    public async Task UnsupportedOverAndUnderscriptsAreDiagnosed(string expression, string message)
    {
        using var source = AccentInput(expression);
        var sink = new DiagnosticSink();
        var target = ReadParagraph(await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message);
        Assert.Empty(target.Descendants(Math + "oMath"));
        Assert.Equal("Left Right", Text(target));
    }

    private static MemoryStream AccentInput(string expression, string? notation = null)
        => Linked(Paragraph(LinkedObject, "as-char"), Formula(notation is null ? expression : Annotated(expression, notation)), "text/xml");

    private static string AccentMarkup(string basis, string mark, bool stretchy)
        => $"""<mover accent="true">{basis}<mo stretchy="{(stretchy ? "true" : "false")}">{mark}</mo></mover>""";
}

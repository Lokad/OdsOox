using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed partial class TextDocumentEquationTests
{
    [Theory]
    [InlineData("*", "200%", "48")]
    [InlineData("/", "200%", "12")]
    [InlineData("/", "50%", "12")]
    public async Task StarMathMultiplicationAndDivisionFollowTheVerifiedDirection(string operation, string stored, string halfPoints)
    {
        using var input = MatrixInput(Annotated($"""<mstyle mathsize="{stored}"><mi>a</mi></mstyle>""", $"size {operation} 2 a"));
        Assert.Equal([("a", halfPoints)], MathSizes(ReadParagraph(await ConvertBytes(input))));
    }

    [Fact]
    public async Task PresentationOnlyPercentagesComposeWithPointSizesAndLeaveTheNextRunAlone()
    {
        const string presentation = """
            <mrow><mstyle mathsize="12.5pt"><mi>a</mi><mi mathsize="200%">b</mi></mstyle><mi>c</mi></mrow>
            """;
        using var input = MatrixInput(presentation);
        Assert.Equal([("a", "25"), ("b", "50"), ("c", null)], MathSizes(ReadParagraph(await ConvertBytes(input))));
    }

    [Fact]
    public async Task AnAbsoluteSizeOverridesTheNativeReductionForOnlyItsOwnOperand()
    {
        const string presentation = """
            <mfrac><mrow><mi>a</mi><mo>+</mo><mi mathsize="18pt">b</mi></mrow><mi>c</mi></mfrac>
            """;
        using var input = MatrixInput(presentation);
        var math = ReadParagraph(await ConvertBytes(input));
        var fraction = Assert.Single(math.Descendants(Math + "f"));
        var box = Assert.Single(fraction.Descendants(Math + "box"));
        Assert.Equal(Math + "num", box.Parent?.Name);
        AssertFullSizeBox(box);
        Assert.Equal([("b", "36")], MathSizes(box));
        Assert.Equal([("a", null), ("+", null), ("b", "36"), ("c", null)], MathSizes(fraction));
    }

    [Fact]
    public async Task AVerifiedFractionKeepsItsRuleAndOperandsAtTheAuthoredSize()
    {
        using var input = MatrixInput(Annotated("""<mstyle mathsize="18pt"><mfrac><mi>a</mi><mi>b</mi></mfrac></mstyle>""", "size 18 {a over b}"));
        var fraction = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "f"));
        Assert.Equal("36", WordFontSize(Assert.Single(fraction.Descendants(Math + "ctrlPr"))));
        Assert.Collection(fraction.Descendants(Math + "box"), AssertFullSizeBox, AssertFullSizeBox);
        Assert.Equal([("a", "36"), ("b", "36")], MathSizes(fraction));
    }

    [Theory]
    [InlineData("size 18 a^2", """<mstyle mathsize="18pt"><msup><mi>a</mi><mn>2</mn></msup></mstyle>""", "36", "22")]
    [InlineData("a^{size 18 2}", """<msup><mi>a</mi><mstyle mathsize="18pt"><mn>2</mn></mstyle></msup>""", null, "36")]
    [InlineData("a^{size + 3 2}", """<msup><mi>a</mi><mstyle mathsize="10.2pt"><mn>2</mn></mstyle></msup>""", null, "20")]
    public async Task ASizeCommandInAnIndexUsesThatIndexSizeBasis(string notation, string expression, string? basis, string exponent)
    {
        using var input = MatrixInput(Annotated(expression, notation));
        var power = Assert.Single(ReadParagraph(await ConvertBytes(input)).Descendants(Math + "sSup"));
        AssertFullSizeBox(Assert.Single(power.Element(Math + "sup")!.Descendants(Math + "box")));
        Assert.Equal([("a", basis), ("2", exponent)], MathSizes(power));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LinkedRelativeSizingUsesTheDeclaredFormulaSizeAndScriptScale(bool textMode)
    {
        var shape = textMode
            ? """<mrow><mstyle mathsize="200%"><mfrac><mi>a</mi><mi>b</mi></mfrac></mstyle><mo>+</mo><mi>c</mi></mrow>"""
            : """<mrow><mstyle mathsize="200%"><msup><mi>a</mi><mn>2</mn></msup></mstyle><mo>+</mo><mi>b</mi></mrow>""";
        var notation = textMode ? "size * 2 {a over b} + c" : "size * 2 a^2 + b";
        using var input = Linked(Paragraph(LinkedObject, "as-char"), Formula(Annotated(shape, notation)), "text/xml");
        AddFormulaSettings(input, $"""
            <config:config-item config:name="BaseFontHeight" config:type="short">20</config:config-item>
            <config:config-item config:name="RelativeFontHeightIndices" config:type="short">75</config:config-item>
            <config:config-item config:name="IsTextMode" config:type="boolean">{(textMode ? "true" : "false")}</config:config-item>
            """);
        var sink = new DiagnosticSink();
        var equation = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal("Local Equation/settings.xml", Assert.Single(sink.Diagnostics).Part);
        Assert.Equal(textMode ? [("a", "60"), ("b", "60"), ("+", "40"), ("c", "40")]
            : [("a", "80"), ("2", "60"), ("+", "40"), ("b", "40")], MathSizes(equation));
    }

    private static void AddFormulaSettings(MemoryStream input, string items)
    {
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var manifest = Read(zip, "META-INF/manifest.xml");
            var ns = manifest.Root!.Name.Namespace;
            manifest.Root.Add(new XElement(ns + "file-entry", new XAttribute(ns + "full-path", "Local Equation/settings.xml"),
                new XAttribute(ns + "media-type", "text/xml")));
            using (var stream = zip.GetEntry("META-INF/manifest.xml")!.Open())
            {
                stream.SetLength(0);
                manifest.Save(stream);
            }
            using var part = zip.CreateEntry("Local Equation/settings.xml").Open();
            part.Write(Encoding.UTF8.GetBytes($"""
                <office:document-settings xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
                    xmlns:config="urn:oasis:names:tc:opendocument:xmlns:config:1.0" office:version="1.3"><office:settings>
                    <config:config-item-set config:name="ooo:configuration-settings">
                        {items}
                    </config:config-item-set>
                </office:settings></office:document-settings>
                """));
        }
        input.Position = 0;
    }

    [Theory]
    [InlineData("size 18 b", "19pt")]
    [InlineData("size + 3 b", "18pt")]
    [InlineData("size / 0 b", "50%")]
    public async Task AStarMathSizeMustMatchTheStoredPresentation(string notation, string stored)
    {
        using var input = MatrixInput(Annotated($"""<mstyle mathsize="{stored}"><mi>b</mi></mstyle>""", notation));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("StarMath authoring expression", failure.Diagnostic.Message);
        input.Position = 0;
        var sink = new DiagnosticSink();
        var output = ReadParagraph(await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Single(sink.Diagnostics);
        Assert.Empty(output.Descendants(Math + "oMath"));
    }

    private static IEnumerable<(string Text, string? HalfPoints)> MathSizes(XElement math)
        => math.Descendants(Math + "r").Select(run => (run.Value, WordFontSize(run)));

    private static string? WordFontSize(XElement parent)
        => (string?)parent.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val");

    private static void AssertFullSizeBox(XElement box)
        => Assert.Equal("1", (string?)box.Element(Math + "e")?.Element(Math + "argPr")?.Element(Math + "argSz")?.Attribute(Math + "val"));
}

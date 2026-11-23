using System.IO.Compression;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentEnhancedRectangleTests
{
    private const string Geometry = """
        <draw:enhanced-geometry draw:type="ooxml-rect" svg:viewBox="0 0 0 0"
            draw:enhanced-path="M 0 0 L ?wide 0 ?wide ?high 0 ?high Z N"
            draw:text-areas="0 0 ?wide ?high" draw:glue-points="?midX 0 0 ?midY ?midX ?high ?wide ?midY">
          <draw:equation draw:name="midY" draw:formula="logheight / 2"/>
          <draw:equation draw:name="high" draw:formula="logheight"/>
          <draw:equation draw:name="wide" draw:formula="logwidth"/>
          <draw:equation draw:name="midX" draw:formula="logwidth/2"/>
        </draw:enhanced-geometry>
        """;

    [Theory]
    [InlineData("literal")]
    [InlineData("guided-mirror")]
    [InlineData("grouped")]
    public async Task EnhancedRectanglesMatchNativePrimitives(string representation)
    {
        var geometry = representation switch
        {
            "literal" => """
                <draw:enhanced-geometry draw:type="rectangle" svg:viewBox="-10 5 40 20"
                    draw:enhanced-path="M -10 5 L -10,25 L 30 25 30 5 -10 5 Z N"/>
                """,
            "guided-mirror" => Geometry.Replace("draw:type=", "draw:mirror-horizontal=\"true\" draw:type=", StringComparison.Ordinal),
            _ => Geometry
        };
        var group = representation == "grouped";
        using var baseline = Document(Shape("rect", "", group), group, representation == "guided-mirror");
        using var input = Document(Shape("custom-shape", geometry, group), group, false);
        Assert.Equal(await ConvertBytes(baseline), await ConvertBytes(input));
    }

    [Theory]
    [InlineData("?wide 0 ?wide ?high 0 ?high", "?wide ?high ?wide 0 0 ?high")]
    [InlineData("draw:formula=\"logheight\"", "draw:formula=\"logwidth\"")]
    [InlineData("draw:text-areas=\"0 0 ?wide ?high\"", "draw:text-areas=\"0 0 ?midX ?high\"")]
    [InlineData("?midX 0 0 ?midY ?midX ?high ?wide ?midY", "?midX 0 0 ?midY ?midX ?high ?midX ?midY")]
    [InlineData("</draw:enhanced-geometry>", "<draw:handle draw:handle-position=\"0 0\"/></draw:enhanced-geometry>")]
    [InlineData("M 0 0", "M 1e-80 0")]
    public async Task DifferentContourOrEditingGeometryRequiresExplicitOmission(string old, string replacement)
    {
        const string label = """
            <text:a xmlns:xlink="http://www.w3.org/1999/xlink" xlink:type="simple" xlink:href="https://example.invalid/shape">Editable label</text:a>
            """;
        var drawing = Shape("custom-shape", Geometry.Replace(old, replacement, StringComparison.Ordinal), false);
        using var input = Document(drawing.Replace("Editable label", label, StringComparison.Ordinal), false, false);
        var strict = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("content.xml", strict.Diagnostic.Part);
        Assert.Contains("enhanced shape geometry", strict.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("drawing and its label are omitted", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var target = new ZipArchive(new MemoryStream(output));
        var paragraph = Assert.Single(Read(target, "word/document.xml").Descendants(W + "p"));
        Assert.Equal("BeforeAfter", Text(paragraph));
        Assert.Empty(paragraph.Descendants(W + "drawing"));
        Assert.DoesNotContain("https://example.invalid/shape", Read(target, "word/_rels/document.xml.rels").ToString(), StringComparison.Ordinal);
    }

    private static string Shape(string type, string geometry, bool grouped)
    {
        var placement = grouped ? "svg:x=\"12pt\"" : "text:anchor-type=\"as-char\"";
        return $"""
            <draw:{type} {placement} draw:name="Badge" draw:style-name="G" svg:width="40pt" svg:height="20pt">
                <svg:title>Badge title</svg:title><text:p>Editable label</text:p>{geometry}
            </draw:{type}>
            """;
    }

    private static MemoryStream Document(string drawing, bool grouped, bool mirror)
    {
        if (grouped) { drawing = "<draw:g text:anchor-type=\"as-char\">" + drawing + "</draw:g>"; }
        var mirroring = mirror ? "style:mirror=\"horizontal\"" : "";
        return Package("<text:p>Before" + drawing + "After</text:p>", $"""
            <style:style style:name="G" style:family="graphic"><style:graphic-properties draw:stroke="none"
              draw:fill="solid" draw:fill-color="#763399" {mirroring}/></style:style>
            """, "");
    }
}

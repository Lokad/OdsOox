using System.IO.Compression;
using System.Xml.Linq;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetShapeDecorativeTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private static readonly XNamespace Adec = "http://schemas.microsoft.com/office/drawing/2017/decorative";
    private const string Uri = "{C183D7F6-B498-43B3-948B-1728B52AA6E4}";
    private const string Alternative = "<svg:title>Alternative title</svg:title><svg:desc>Alternative description</svg:desc>";

    [Fact]
    public async Task DecorativeTextBoxKeepsItsNativeFlagAndEditableLabel()
    {
        using var source = Source("true", "", false);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        var shape = Shape(output);
        var marker = Assert.Single(Identity(shape).Descendants(Adec + "decorative"));
        Assert.Equal(Uri, (string?)marker.Parent!.Attribute("uri"));
        Assert.Equal("1", (string?)marker.Attribute("val"));
        Assert.Equal("Editable label", Assert.Single(shape.Descendants(A + "t")).Value);
    }

    [Fact]
    public async Task ExplicitOrdinaryTextBoxKeepsAlternativeMetadataWithoutAnExtension()
    {
        using var baseline = Source(null, Alternative, false);
        using var source = Source("false", Alternative, false);
        using var expected = await SpreadsheetFormulaTests.Convert(baseline);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        Assert.Equal(expected.ToArray(), output.ToArray());
        var identity = Identity(Shape(output));
        Assert.Equal("Alternative title", (string?)identity.Attribute("title"));
        Assert.Equal("Alternative description", (string?)identity.Attribute("descr"));
        Assert.Empty(identity.Descendants(Adec + "decorative"));
    }

    [Theory]
    [InlineData("true", true, false)]
    [InlineData("true", false, true)]
    [InlineData("false", false, true)]
    public async Task UnsupportedDecorationKeepsItsOriginalDiagnosticAndNativeContent(string value, bool alt, bool note)
    {
        using var baseline = Source(null, alt ? Alternative : "", note);
        using var source = Source(value, alt ? Alternative : "", note);
        var strict = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("content.xml", strict.Diagnostic.Part);
        Assert.Contains("}decorative", strict.Diagnostic.Message, StringComparison.Ordinal);

        source.Position = 0;
        using var expected = await SpreadsheetFormulaTests.Convert(baseline);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(strict.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal(expected.ToArray(), output.ToArray());
    }

    private static XElement Shape(MemoryStream output)
    {
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        return Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(Xdr + "sp"));
    }

    private static XElement Identity(XElement shape) => Assert.Single(shape.Descendants(Xdr + "cNvPr"));

    private static MemoryStream Source(string? value, string alternative, bool note)
    {
        var declaration = value is null ? "" : $"loext:decorative=\"{value}\"";
        var styles = $"""
            <office:automatic-styles xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
              <style:style style:name="Graphic" style:family="graphic">
                <style:graphic-properties draw:fill="solid" draw:fill-color="#FFFFE1" draw:stroke="none" {declaration}/>
              </style:style>
            </office:automatic-styles>
            """;
        var annotation = note ? SpreadsheetCommentTests.Note("<text:p>Note body</text:p>", "draw:style-name=\"Graphic\"") : "";
        return SpreadsheetStyleTests.Package("", styles, $"""
            <table:table table:name="Shapes" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
              <table:shapes><draw:frame draw:style-name="Graphic" svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
                <draw:text-box><text:p>Editable label</text:p></draw:text-box>{alternative}
              </draw:frame></table:shapes>
              <table:table-row><table:table-cell>{annotation}</table:table-cell></table:table-row>
            </table:table>
            """);
    }
}

using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetConnectorTests
{
    private static readonly XNamespace Drawing = SpreadsheetImageTests.D;
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private const string Stroke = """
        <style:style style:name="Route" style:family="graphic">
          <style:graphic-properties draw:stroke="solid" svg:stroke-color="#cc2200" svg:stroke-width="1pt"/>
        </style:style>
        """;
    private const string Rectangles = """
        <draw:rect draw:style-name="G" draw:name="First" xml:id="left" svg:x="50mm" svg:y="50mm" svg:width="20mm" svg:height="20mm"/>
        <draw:rect draw:style-name="G" draw:name="Last" draw:id="right" svg:x="130mm" svg:y="90mm" svg:width="20mm" svg:height="20mm"/>
        """;

    [Theory]
    [InlineData("line", "", "straightConnector1", "", false)]
    [InlineData("standard", "M5000 6000H15000V10000", "bentConnector2", "", false)]
    [InlineData("standard", "M5000 6000H10400V10000H15000", "bentConnector3", "54000", false)]
    [InlineData("standard", "M5000 6000H7800V7300H15000V10000", "bentConnector4", "28000 32500", false)]
    [InlineData("standard", "M5000 6000h-2500v1650h12800v2350h-300", "bentConnector5", "-25000 41250 103000", false)]
    [InlineData("standard", "M5000 6000V7400H10000V8900H15000V10000", "bentConnector5", "35000 50000 72500", true)]
    [InlineData("curve", "M5000 6000C10000 6000 15000 8000 15000 10000", "curvedConnector2", "", false)]
    [InlineData("curve", "M5000 6000C7700 6000 10400 7000 10400 8000S12700 10000 15000 10000", "curvedConnector3", "54000", false)]
    [InlineData("curve", "M5000 6000C6400 6000 7800 6320 7800 6640S9600 7280 11400 7280 15000 8640 15000 10000", "curvedConnector4", "28000 32000", false)]
    [InlineData("curve", "M5000 6000c-1000 0-2000 500-2000 1000s3500 1000 7000 1000 7000 500 7000 1000-1000 1000-2000 1000",
        "curvedConnector5", "-20000 50000 120000", false)]
    public async Task GeometryAndForwardAttachmentsShareLiveDrawingIdentities(string kind, string path, string preset, string guides, bool turned)
    {
        using var source = Source(Connector(kind, path, "right", "1"), Rectangles, false);
        using var output = await Convert(source, UnsupportedContentHandling.Strict, new());
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var connector = Assert.Single(drawing.Descendants(Drawing + "cxnSp"));
        var shapes = drawing.Descendants(Drawing + "cNvPr").ToDictionary(e => (string?)e.Attribute("name") ?? "", e => (string?)e.Attribute("id"));
        Assert.Equal(3, shapes.Count);
        Assert.All(shapes.Values, id => Assert.True(uint.Parse(id ?? "0", System.Globalization.CultureInfo.InvariantCulture) >= 2));
        Assert.Equal(shapes["First"], (string?)Assert.Single(connector.Descendants(A + "stCxn")).Attribute("id"));
        Assert.Equal(shapes["Last"], (string?)Assert.Single(connector.Descendants(A + "endCxn")).Attribute("id"));
        Assert.Equal("1", (string?)Assert.Single(connector.Descendants(A + "stCxn")).Attribute("idx"));
        Assert.Equal("3", (string?)Assert.Single(connector.Descendants(A + "endCxn")).Attribute("idx"));
        var geom = Assert.Single(connector.Descendants(A + "prstGeom"));
        Assert.Equal(preset, (string?)geom.Attribute("prst"));
        Assert.Equal(guides, string.Join(" ", geom.Descendants(A + "gd").Select(e => ((string?)e.Attribute("fmla"))?[4..])));
        Assert.Equal(turned ? "5400000" : null, (string?)Assert.Single(connector.Descendants(A + "xfrm")).Attribute("rot"));
        Assert.Equal("Route description", (string?)Assert.Single(connector.Descendants(Drawing + "cNvPr")).Attribute("descr"));
    }

    [Fact]
    public async Task MissingEndpointRequiresLossAndKeepsTheOtherAttachment()
    {
        const string path = "M5000 6000H10400V10000H15000";
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = Source(Connector("standard", path, "missing", "1"), Rectangles, false);
        await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, diagnostics));
        Assert.Contains("without that attachment", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        diagnostics.Diagnostics.Clear();
        source.Position = 0;
        using var output = await Convert(source, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(diagnostics.Diagnostics).Severity);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var route = Assert.Single(drawing.Descendants(Drawing + "cxnSp"));
        Assert.Single(route.Descendants(A + "stCxn"));
        Assert.Empty(route.Descendants(A + "endCxn"));
        Assert.Equal("bentConnector3", (string?)Assert.Single(route.Descendants(A + "prstGeom")).Attribute("prst"));
    }

    [Theory]
    [InlineData("M5000 6000L10400 7000L15000 10000", false)]
    [InlineData("M5000 6000H10400V10000H15000Z", false)]
    [InlineData("M5000 6000H10400V10000H15000", true)]
    public async Task NonportableRoutesOrAnchorsFailInStrictMode(string path, bool inCell)
    {
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var source = Source(Connector("standard", path, "right", "1"), inCell ? "" : Rectangles, inCell);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.Strict, diagnostics));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("native", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MalformedConnectorViewBoxFailsEvenWithLossPermission()
    {
        var route = Connector("line", "", "right", "1").Replace("0 0 12801 4001", "0 0 12801 -1", StringComparison.Ordinal);
        using var input = Source(route, Rectangles, false);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.AllowLossy, new()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
    }

    [Fact]
    public async Task ACurveOutsidePresetRoundingRequiresLossPermission()
    {
        using var input = Source(Connector("curve", "M5000 6000C10000 6003 15000 8000 15000 10000", "right", "1"), Rectangles, false);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, diagnostics));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("without connector routing or endpoint attachments", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        input.Position = 0;
        diagnostics.Diagnostics.Clear();
        using var output = await Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(diagnostics.Diagnostics).Severity);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Empty(drawing.Descendants(Drawing + "cxnSp"));
        var freeform = Assert.Single(drawing.Descendants(Drawing + "sp"), shape => shape.Descendants(A + "custGeom").Any());
        var path = Assert.Single(freeform.Descendants(A + "path"));
        Assert.Equal("none", (string?)path.Attribute("fill"));
        var control = Assert.Single(path.Elements(A + "cubicBezTo")).Elements(A + "pt").First();
        Assert.Equal("5000", (string?)control.Attribute("x"));
        Assert.Equal("3", (string?)control.Attribute("y"));
        Assert.Equal("Route description", (string?)Assert.Single(freeform.Descendants(Drawing + "cNvPr")).Attribute("descr"));
    }

    [Theory]
    [InlineData("M5000 6000C10000 6000 15000 8000 15000 10000Z")]
    [InlineData("M5000 6000C10000 6000 15000 8000 15000 10000 M15000 10000C16000 10000 15000 10000 15000 10000")]
    public async Task ClosedOrDisconnectedCurvesRemainUnsupported(string path)
    {
        using var input = Source(Connector("curve", path, "right", "1"), Rectangles, false);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = await Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Contains("is omitted", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Empty(drawing.Descendants(A + "custGeom"));
        Assert.Empty(drawing.Descendants(Drawing + "cxnSp"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectorGeometryAndBindingsRefundBorrowedMemory(bool cancellation)
    {
        using var source = Source(Connector("standard", "M5000 6000H10400V10000H15000", "right", "1"), Rectangles, false);
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(),
            (input, output, budget, sink, token) => SpreadsheetConverter.ConvertAsync(input, output,
                new(UnsupportedContentHandling.Strict), budget, sink, token), cancellation, 32 * 1024 * 1024);
    }

    private static string Connector(string kind, string path, string end, string glue)
    {
        var route = path.Length == 0 ? "" : $"svg:d=\"{path}\"";
        return $"""
            <draw:connector draw:name="Connection" draw:type="{kind}" draw:style-name="Route"
                draw:start-shape="left" draw:start-glue-point="3" draw:end-shape="{end}" draw:end-glue-point="{glue}"
                svg:x1="50mm" svg:y1="60mm" svg:x2="150mm" svg:y2="100mm" svg:viewBox="0 0 12801 4001" {route}>
              <svg:desc>Route description</svg:desc>
              <text:p/>
            </draw:connector>
            """;
    }

    private static MemoryStream Source(string route, string rectangles, bool inCell)
        => SpreadsheetShapeConversionTests.Source(route + rectangles, Stroke, inCell);

    private static async Task<MemoryStream> Convert(MemoryStream source, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink diagnostics)
    {
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var output = new MemoryStream();
        try
        {
            await SpreadsheetConverter.ConvertAsync(source, output, new(policy), budget, diagnostics, CancellationToken.None);
            output.Position = 0;
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
        finally { Assert.Equal(0, budget.Current); }
    }
}

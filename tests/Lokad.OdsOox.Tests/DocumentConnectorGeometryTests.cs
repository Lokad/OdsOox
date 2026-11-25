using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentConnectorGeometryTests
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private const string Bends = "M5000 6000h-2500v1650h12800v2350h-300";
    private const string Upright = "M5000 6000V7400H10000V8900H15000V10000";
    private const string Paint = """
        <style:style style:name="G" style:family="graphic">
          <style:graphic-properties draw:fill="solid" draw:fill-color="#ddeeff" draw:stroke="none"/>
        </style:style>
        <style:style style:name="Route" style:family="graphic">
          <style:graphic-properties draw:stroke="solid" svg:stroke-color="#cc2200" svg:stroke-width="1pt"/>
        </style:style>
        """;
    private const string Shapes = """
        <draw:rect draw:name="First" draw:style-name="G" xml:id="start" svg:x="50mm" svg:y="50mm" svg:width="20mm" svg:height="20mm"/>
        <draw:rect draw:name="Last" draw:style-name="G" draw:id="end" svg:x="130mm" svg:y="90mm" svg:width="20mm" svg:height="20mm"/>
        """;

    [Theory]
    [InlineData("line", "", "straightConnector1", "", false)]
    [InlineData("standard", "M5000 6000H10400V10000H15000", "bentConnector3", "54000", false)]
    [InlineData("standard", Bends, "bentConnector5", "-25000 41250 103000", true)]
    [InlineData("standard", Upright, "bentConnector5", "35000 50000 72500", true)]
    public async Task NativeGroupPreservesGeometryAndForwardReferences(string kind, string path, string preset, string guides, bool nested)
    {
        using var input = Input(Route(kind, path, "1"), "", nested);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var member = Assert.Single(document.Descendants(Wps + "cNvCnPr")).Parent;
        Assert.NotNull(member);
        Assert.Equal(nested ? Wpg + "grpSp" : Wpg + "wgp", member.Parent?.Name);
        var siblings = member.Parent?.Elements(Wps + "wsp").Select(e => e.Element(Wps + "cNvPr")).ToArray();
        Assert.NotNull(siblings);
        var names = siblings.ToDictionary(x => (string?)x?.Attribute("name") ?? "", x => (string?)x?.Attribute("id"));
        Assert.Equal(names["First"], (string?)Assert.Single(member.Descendants(A + "stCxn")).Attribute("id"));
        Assert.Equal(names["Last"], (string?)Assert.Single(member.Descendants(A + "endCxn")).Attribute("id"));
        Assert.Equal("1", (string?)Assert.Single(member.Descendants(A + "stCxn")).Attribute("idx"));
        Assert.Equal("3", (string?)Assert.Single(member.Descendants(A + "endCxn")).Attribute("idx"));
        var geometry = Assert.Single(member.Descendants(A + "prstGeom"));
        Assert.Equal(preset, (string?)geometry.Attribute("prst"));
        Assert.Equal(guides, string.Join(" ", geometry.Descendants(A + "gd").Select(g => ((string?)g.Attribute("fmla"))?[4..])));
        Assert.Equal("Connector description", (string?)member.Element(Wps + "cNvPr")?.Attribute("descr"));
        if (path == Bends)
        {
            var transform = Assert.Single(document.Descendants(Wpg + "grpSp").Elements(Wpg + "grpSpPr").Elements(A + "xfrm"));
            Assert.Equal("4608000", (string?)transform.Element(A + "chExt")?.Attribute("cx"));
        }
        if (path == Upright)
        {
            var transform = Assert.Single(member.Descendants(A + "xfrm"));
            Assert.Equal("5400000", (string?)transform.Attribute("rot"));
            Assert.Equal("1080000", (string?)transform.Element(A + "off")?.Attribute("x"));
            Assert.Equal("-720000", (string?)transform.Element(A + "off")?.Attribute("y"));
        }
    }

    [Fact]
    public async Task DocumentRoutingDistancesRemainDiagnosedWhenTheConnectorUsesThem()
    {
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var route = Route("standard", Bends, "1");
        using var input = Input(route, "draw:start-line-spacing-horizontal=\"2.5cm\"", false);
        var denied = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, diagnostics));
        Assert.Equal(ConversionFailure.UnsupportedContent, denied.Failure);
        Assert.Contains("no native edit-time mapping", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        input.Position = 0;
        diagnostics.Diagnostics.Clear();
        var lossy = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(diagnostics.Diagnostics).Severity);
        using var baseline = Input(route, "", false);
        Assert.Equal(await DocumentSettingsTests.Convert(baseline, UnsupportedContentHandling.Strict, new()), lossy);
    }

    [Fact]
    public async Task AnIncompatibleEndpointRequiresLossAndLeavesTheOtherEndAttached()
    {
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var input = Input(Route("standard", Bends, "0"), "", false);
        await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, diagnostics));
        Assert.Contains("without that attachment", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        input.Position = 0;
        diagnostics.Diagnostics.Clear();
        var lossy = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(diagnostics.Diagnostics).Severity);
        using var zip = new ZipArchive(new MemoryStream(lossy));
        var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var connection = Assert.Single(document.Descendants(Wps + "cNvCnPr"));
        Assert.Single(connection.Elements(A + "stCxn"));
        Assert.Empty(connection.Elements(A + "endCxn"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrawingGroupConnectorMemoryIsRefunded(bool cancellation)
    {
        using var input = Input(Route("standard", Bends, "1"), "", true);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(),
            (source, target, budget, sink, token) => TextDocumentConverter.ConvertAsync(source, target,
                new(UnsupportedContentHandling.Strict), budget, sink, token), cancellation, 32 * 1024 * 1024);
    }

    private static string Route(string kind, string path, string endSite)
    {
        var markup = path.Length == 0 ? "" : $"svg:d=\"{path}\"";
        return $"""
            <draw:connector draw:style-name="Route" draw:type="{kind}" draw:name="Route" draw:start-shape="start" draw:start-glue-point="3"
              draw:end-shape="end" draw:end-glue-point="{endSite}" svg:x1="50mm" svg:y1="60mm" svg:x2="150mm" svg:y2="100mm" svg:viewBox="0 0 12801 4001" {markup}>
              <svg:desc>Connector description</svg:desc><text:p/>
            </draw:connector>
            """;
    }

    private static MemoryStream Input(string route, string defaultStyle, bool nested)
    {
        var members = route + Shapes;
        if (nested) { members = "<draw:g draw:name=\"Diagram\">" + members + "</draw:g>"; }
        var body = "<text:p><draw:g text:anchor-type=\"as-char\">" + members + "</draw:g></text:p>";
        var styles = "<office:styles><style:default-style style:family=\"graphic\"><style:graphic-properties " +
            defaultStyle + "/></style:default-style></office:styles>";
        return TextDocumentConversionTests.Package(body, Paint, styles);
    }
}

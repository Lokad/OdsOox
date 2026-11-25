using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentConnectorGeometryTests
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private const string Bends = "M5000 6000h-2500v1650h12800v2350h-300";
    private const string Upright = "M5000 6000V7400H10000V8900H15000V10000";
    private const string VerticalCurve = "M5000 6000C5000 7000 7500 8000 10000 8000S15000 9000 15000 10000";
    private const string OvershootCurve = "M5000 6000C4000 6000 3000 6500 3000 7000S6500 8000 10000 8000 17000 8500 17000 9000 16000 10000 15000 10000";
    private const string FreeformCurve = """
        M5000 6000 C4700.25 5500.25 5500 6300 6000 6500 6300 6700 6600 6200 7000 6300
        7500 6200 7900 6900 8500 7200 8700 7800 9600 8100 10000 8000 10500 8500 14500 9000 15000 10000
        """;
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
    [InlineData("curve", VerticalCurve, "curvedConnector3", "50000", true)]
    [InlineData("curve", OvershootCurve, "curvedConnector5", "-20000 50000 120000", true)]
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
        if (path is Bends or OvershootCurve)
        {
            var transform = Assert.Single(document.Descendants(Wpg + "grpSp").Elements(Wpg + "grpSpPr").Elements(A + "xfrm"));
            Assert.Equal(path == Bends ? "4608000" : "5040000", (string?)transform.Element(A + "chExt")?.Attribute("cx"));
        }
        if (path is Upright or VerticalCurve)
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
    [InlineData("line", "M5000 5999l9998 3998", "straightConnector1")]
    [InlineData("standard", "M5000 5999h-499v2000h10996v1998h-499", "bentConnector5")]
    public async Task ExplicitSitesAllowWriterRoundingWithoutMovingTheSavedRoute(string kind, string path, string preset)
    {
        using var input = RoundedInput(kind, path, "draw:end-glue-point=\"1\"", "3.5433in");
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var connection = Assert.Single(document.Descendants(Wps + "cNvCnPr"));
        Assert.Single(connection.Elements(A + "stCxn"));
        Assert.Single(connection.Elements(A + "endCxn"));
        var properties = connection.Parent?.Element(Wps + "spPr");
        Assert.Equal(preset, (string?)properties?.Element(A + "prstGeom")?.Attribute("prst"));
        var extent = properties?.Element(A + "xfrm")?.Element(A + "ext");
        Assert.Equal("3599280", (string?)extent?.Attribute("cx"));
        Assert.Equal("1439280", (string?)extent?.Attribute("cy"));
    }

    [Theory]
    [InlineData("", "3.5433in")]
    [InlineData("draw:end-glue-point=\"1\"", "3.5463in")]
    public async Task ADisplacedOrInferredSiteStillRequiresLoss(string endSite, string endY)
    {
        using var input = RoundedInput("line", "M5000 5999l9998 3998", endSite, endY);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, diagnostics));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("without that attachment", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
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

    [Fact]
    public async Task CurvedConnectorMemoryIsRefunded()
    {
        using var input = Input(Route("curve", OvershootCurve, "1"), "", true);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(),
            (source, target, budget, sink, token) => TextDocumentConverter.ConvertAsync(source, target,
                new(UnsupportedContentHandling.Strict), budget, sink, token), false, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task FreeformInANestedGroupPreservesAllCubicSegmentsAndFractionalPoints()
    {
        using var input = Input(Route("curve", FreeformCurve, "1"), "", true);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Contains("without connector routing or endpoint attachments", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
        Assert.Empty(doc.Descendants(Wps + "cNvCnPr"));
        var shape = Assert.Single(doc.Descendants(Wps + "wsp"), e => e.Descendants(A + "custGeom").Any());
        Assert.Equal(Wpg + "grpSp", shape.Parent?.Name);
        var path = Assert.Single(shape.Descendants(A + "path"));
        Assert.Equal("41200", (string?)path.Attribute("w"));
        Assert.Equal("18000", (string?)path.Attribute("h"));
        var segments = path.Elements(A + "cubicBezTo").ToArray();
        Assert.Equal(5, segments.Length);
        var first = segments[0].Elements(A + "pt").First();
        var last = segments[^1].Elements(A + "pt").Last();
        Assert.Equal(("1", "1"), ((string?)first.Attribute("x"), (string?)first.Attribute("y")));
        Assert.Equal(("41200", "18000"), ((string?)last.Attribute("x"), (string?)last.Attribute("y")));
        Assert.Equal("Connector description", (string?)shape.Element(Wps + "cNvPr")?.Attribute("descr"));
    }

    [Fact]
    public async Task FreeformPathStorageIsRefundedAfterRefusalAndCancellation()
    {
        using var input = Input(Route("curve", FreeformCurve, "1"), "", true);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(),
            (source, target, budget, sink, token) => TextDocumentConverter.ConvertAsync(source, target,
                new(UnsupportedContentHandling.AllowLossy), budget, sink, token), 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("paragraph", "standard", Bends, "anchor", "margin", "lnTo")]
    [InlineData("as-char", "curve", FreeformCurve, "inline", null, "cubicBezTo")]
    [InlineData("page", "lines", "M5000 6000H8000L15000 10000", "anchor", "page", "lnTo")]
    public async Task StandaloneConnectorPathUsesTheExistingWordAnchor(string anchor, string kind, string path,
        string targetAnchor, string? horizontalReference, string segment)
    {
        using var input = StandaloneInput(anchor, kind, path);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Contains("standalone connector", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var frame = Assert.Single(doc.Descendants(Wp + targetAnchor));
        Assert.Equal(horizontalReference, (string?)frame.Element(Wp + "positionH")?.Attribute("relativeFrom"));
        Assert.Equal("Connector description", (string?)frame.Element(Wp + "docPr")?.Attribute("descr"));
        Assert.Empty(frame.Descendants(Wps + "cNvCnPr"));
        Assert.NotEmpty(Assert.Single(frame.Descendants(A + "path")).Elements(A + segment));
    }

    [Fact]
    public async Task StandaloneFixedLineWithoutAStoredPathRetainsItsDirection()
    {
        using var input = StandaloneInput("paragraph", "line", "");
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Contains("standalone connector", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
        Assert.Equal("line", (string?)Assert.Single(doc.Descendants(A + "prstGeom")).Attribute("prst"));
        Assert.Equal("1", (string?)Assert.Single(doc.Descendants(A + "xfrm")).Attribute("flipH"));
    }

    [Fact]
    public async Task StrictModeRejectsStandaloneConnectorRoutingLoss()
    {
        using var input = StandaloneInput("paragraph", "standard", Bends);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, diagnostics));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("without connector routing or endpoint attachments", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("top", "M0-1201c900 0 1700 1199 2600 1199", "26mm", "11.99mm", "0", "0", "2600", null)]
    [InlineData("bottom", "M0 0c900 0 1700 1199 2600 1199", "26mm", "11.99mm", "0", "0", "2600", "-68")]
    [InlineData("middle", "M2600 600c-900 0-1700-1200-2600-1200", "-26mm", "-12mm", "2600", "1200", "0", "-34")]
    [InlineData("from-top", "M0 600c900 0 1700 1200 2600 1200", "26mm", "12mm", "0", "600", "2600", "-102")]
    public async Task InlineConnectorWithEndOffsetsKeepsItsSavedBaselineAndDirection(string alignment,
        string path, string x2, string y2, string startX, string startY, string endX, string? shift)
    {
        var attributes = $"""
            svg:x2="{x2}" svg:y2="{y2}" svg:d="{path}" svg:viewBox="0 0 2602 1201"
            """;
        using var input = InlineOffsetInput("as-char", alignment, attributes);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Contains("without connector routing or endpoint attachments", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var drawing = Assert.Single(doc.Descendants(Wp + "inline"));
        var position = drawing.Ancestors(W + "r").Single().Element(W + "rPr")?.Element(W + "position");
        Assert.Equal(shift, (string?)position?.Attribute(W + "val"));
        var saved = Assert.Single(drawing.Descendants(A + "path"));
        var move = Assert.Single(saved.Descendants(A + "moveTo").Elements(A + "pt"));
        Assert.Equal(startX, (string?)move.Attribute("x"));
        Assert.Equal(startY, (string?)move.Attribute("y"));
        Assert.Equal(endX, (string?)saved.Element(A + "cubicBezTo")?.Elements(A + "pt").Last().Attribute("x"));
    }

    [Theory]
    [InlineData("as-char", "", "25mm")]
    [InlineData("as-char", "svg:x1=\"0mm\"", "26mm")]
    [InlineData("paragraph", "", "26mm")]
    public async Task MissingStartCoordinatesNeedAConsistentInlineRoute(string anchor, string start, string x2)
    {
        using var input = InlineOffsetInput(anchor, "bottom",
            $"""
            {start} svg:x2="{x2}" svg:y2="12mm" svg:d="M0 0C900 0 1700 1200 2600 1200" svg:viewBox="0 0 2602 1201"
            """);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Contains(diagnostics.Diagnostics, warning => warning.Message.Contains("route has no qualified native geometry", StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
        Assert.Empty(doc.Descendants(W + "drawing"));
    }

    [Theory]
    [InlineData("100mm", false, false, true)]
    [InlineData("100mm", false, true, true)]
    [InlineData("101mm", false, false, false)]
    [InlineData("100mm", true, false, false)]
    public async Task FloatingConnectorUsesOnlyAgreementBetweenSitesInItsParagraph(string endX, bool separateParagraph, bool overhangRight, bool translated)
    {
        using var input = FloatingAttachmentInput(endX, separateParagraph, overhangRight);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Single(diagnostics.Diagnostics, warning => warning.Message.Contains("without connector routing or endpoint attachments", StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var route = Assert.Single(doc.Descendants(Wp + "anchor"),
            frame => (string?)frame.Element(Wp + "docPr")?.Attribute("name") == "Route");
        Assert.NotNull(route.Element(Wp + "wrapSquare"));
        Assert.Empty(route.Descendants(A + "endCxn"));
        var path = Assert.Single(route.Descendants(A + "path"));
        var x = (int?)route.Element(Wp + "positionH")?.Element(Wp + "posOffset");
        var y = (int?)route.Element(Wp + "positionV")?.Element(Wp + "posOffset");
        Assert.Equal(overhangRight ? 720000 : translated ? -914400 : -180000, x);
        Assert.Equal(translated ? 1800000 : 2700000, y);
        var points = path.Descendants(A + "pt").ToArray();
        Assert.Equal(overhangRight ? 18000 : translated ? -460 : 0, (int?)points[1].Attribute("x"));
        if (overhangRight) { Assert.Equal(17050, (int?)path.Attribute("w")); }
        var extent = (int?)route.Element(Wp + "extent")?.Attribute("cx");
        Assert.NotNull(extent);
        var scale = extent.Value / (decimal)((int?)path.Attribute("w") ?? 0);
        Assert.Equal(translated ? 720000m : 1620000m, x + (int?)points[0].Attribute("x") * scale);
        Assert.Equal(translated ? 4320000m : 5220000m, x + (int?)points[^1].Attribute("x") * scale);
    }

    [Fact]
    public async Task FloatingConnectorPlanningRefundsMemoryAfterRefusalAndCancellation()
    {
        using var input = FloatingAttachmentInput("100mm", false, false);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(),
            (source, target, budget, sink, token) => TextDocumentConverter.ConvertAsync(source, target,
                new(UnsupportedContentHandling.AllowLossy), budget, sink, token), 32 * 1024 * 1024);
    }

    private static MemoryStream FloatingAttachmentInput(string endX, bool separateParagraph, bool overhangRight)
    {
        var styles = """
            <style:style style:name="Floating" style:family="graphic">
              <style:graphic-properties draw:stroke="solid" svg:stroke-color="#cc2200" style:wrap="parallel"
                style:horizontal-pos="from-left" style:horizontal-rel="paragraph" style:vertical-pos="from-top"
                style:vertical-rel="paragraph" style:flow-with-text="false"/>
            </style:style>
            """;
        var blockBoundary = separateParagraph ? "</text:p><text:p>" : "";
        var bend = overhangRight ? "22500" : "-500";
        var body = $"""
            <text:p>
              <draw:connector draw:name="Route" draw:style-name="Floating" text:anchor-type="paragraph"
                draw:start-shape="first" draw:start-glue-point="3" draw:end-shape="last" draw:end-glue-point="1"
                svg:x1="45mm" svg:y1="75mm" svg:x2="145mm" svg:y2="115mm"
                svg:viewBox="0 0 18000 4000" svg:d="M4500 7500H{bend}V9000H7000V11500H14500"/>
              <draw:rect draw:style-name="Floating" text:anchor-type="paragraph" xml:id="first"
                svg:x="20mm" svg:y="40mm" svg:width="20mm" svg:height="20mm"/>
              {blockBoundary}
              <draw:rect draw:style-name="Floating" text:anchor-type="paragraph" xml:id="last"
                svg:x="{endX}" svg:y="80mm" svg:width="20mm" svg:height="20mm"/>
            </text:p>
            """;
        return TextDocumentConversionTests.Package(body, styles, "");
    }

    private static MemoryStream InlineOffsetInput(string anchor, string alignment, string geometry)
    {
        var styles = $"""
            <style:style style:name="Route" style:family="graphic">
              <style:graphic-properties draw:stroke="solid" svg:stroke-color="#cc2200" style:vertical-rel="baseline" style:vertical-pos="{alignment}"/>
            </style:style>
            """;
        var body = $"""
            <text:p>Route <draw:connector draw:style-name="Route" draw:type="curve" text:anchor-type="{anchor}" {geometry}/></text:p>
            """;
        return TextDocumentConversionTests.Package(body, styles, "");
    }

    private static MemoryStream StandaloneInput(string anchor, string kind, string path)
    {
        var page = anchor == "page" ? """text:anchor-page-number="1" """ : "";
        var geometry = path.Length == 0
            ? """svg:x1="150mm" svg:y1="60mm" svg:x2="50mm" svg:y2="100mm" """
            : $"""svg:x1="50mm" svg:y1="60mm" svg:x2="150mm" svg:y2="100mm" svg:d="{path}" """;
        var connector = $"""
            <draw:connector draw:name="Route" draw:style-name="Route" draw:type="{kind}" text:anchor-type="{anchor}" {page} {geometry}>
              <svg:desc>Connector description</svg:desc>
            </draw:connector>
            """;
        var body = anchor == "page" ? connector + "<text:p>Body</text:p>" : "<text:p>" + connector + "</text:p>";
        return TextDocumentConversionTests.Package(body, Paint, "");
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

    private static MemoryStream RoundedInput(string kind, string path, string endSite, string endY)
    {
        var body = $"""
            <text:p><draw:g text:anchor-type="as-char">
              <draw:rect draw:name="First" draw:style-name="G" draw:id="id1" svg:x="1.9685in" svg:y="1.9689in" svg:width="0.787in" svg:height="0.787in"/>
              <draw:rect draw:name="Last" draw:style-name="G" draw:id="id2" svg:x="5.1177in" svg:y="{endY}" svg:width="0.787in" svg:height="0.787in"/>
              <draw:connector draw:name="Route" draw:style-name="Route" draw:type="{kind}" draw:start-shape="id1" draw:start-glue-point="3"
                draw:end-shape="id2" {endSite} svg:x1="1.9685in" svg:y1="2.3618in" svg:x2="5.9047in" svg:y2="3.9358in"
                svg:d="{path}" svg:viewBox="0 0 10998 4001"/>
            </draw:g></text:p>
            """;
        return TextDocumentConversionTests.Package(body, Paint, "");
    }
}

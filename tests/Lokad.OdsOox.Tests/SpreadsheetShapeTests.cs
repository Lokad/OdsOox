using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PrimitiveShapeFixture() : SemanticFeatureFixture("basic-shapes.ods.xml", "features/basic-shapes-expectations.json", ["geometry", "content"]);

public sealed class SpreadsheetShapeIntentTests(PrimitiveShapeFixture fixture) : IClassFixture<PrimitiveShapeFixture>
{
    private static readonly XNamespace X = SpreadsheetImageTests.D;
    private static readonly XNamespace A = SpreadsheetImageTests.A;

    [Fact]
    public Task OriginalGeometryPaintTextAndCellsHaveIndependentIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        Assert.Empty(ContentExpectations.Check(path, expected, "geometry"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData("geometry")]
    [InlineData("position")]
    [InlineData("extent")]
    [InlineData("fill")]
    [InlineData("opacity")]
    [InlineData("stroke")]
    [InlineData("line-width")]
    [InlineData("radius")]
    [InlineData("scaled-radius")]
    [InlineData("label")]
    [InlineData("font")]
    [InlineData("weight")]
    [InlineData("inset-default")]
    [InlineData("description")]
    [InlineData("live-drawing")]
    public Task SchemaValidDrawingChangesCannotHideBehindUnchangedCells(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml";
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var first = doc.Root?.Elements().First() ?? throw new InvalidDataException(); var shape = first.Element(X + "sp") ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "geometry": shape.Descendants(A + "prstGeom").Single().SetAttributeValue("prst", "ellipse"); break;
                case "position": first.Element(X + "pos")?.SetAttributeValue("x", "0"); break;
                case "extent": first.Element(X + "ext")?.SetAttributeValue("cx", "1"); break;
                case "fill": shape.Element(X + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.SetAttributeValue("val", "000000"); break;
                case "opacity": shape.Element(X + "spPr")?.Element(A + "solidFill")?.Descendants(A + "alpha").Single().SetAttributeValue("val", "100000"); break;
                case "stroke": shape.Element(X + "spPr")?.Element(A + "ln")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.SetAttributeValue("val", "FF0000"); break;
                case "line-width": shape.Element(X + "spPr")?.Element(A + "ln")?.SetAttributeValue("w", "0"); break;
                case "radius": doc.Descendants(A + "avLst").Elements(A + "gd").Single().SetAttributeValue("fmla", "val 72000"); break;
                case "scaled-radius": doc.Descendants(A + "avLst").Elements(A + "gd").Single().SetAttributeValue("fmla", "*/ w 1 10"); break;
                case "label": case "live-drawing": shape.Descendants(A + "t").First().Value = "Changed "; break;
                case "font": shape.Descendants(A + "rPr").First().Element(A + "latin")?.SetAttributeValue("typeface", "Arial"); break;
                case "weight": shape.Descendants(A + "rPr").Last().SetAttributeValue("b", "0"); break;
                case "inset-default": shape.Descendants(A + "bodyPr").Single().Attribute("lIns")?.Remove(); break;
                case "description": shape.Descendants(X + "cNvPr").Single().SetAttributeValue("descr", "Changed"); break;
            }
            if (mutation == "live-drawing")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/active-shapes.xml", "drawing", doc); }
            else { Write(zip, part, doc); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "geometry"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task CellChangesDoNotAlterIndependentDrawingIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            sheet.Descendants(SpreadsheetPrintTests.S + "t").Single().Value = "Changed"; Write(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        Assert.Empty(ContentExpectations.Check(path, expected, "geometry")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task CoherentIdsAndEquivalentNativeDefaultsPreserveMeaning() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); var index = 100;
            foreach (var id in doc.Descendants(X + "cNvPr")) { id.SetAttributeValue("id", index++); }
            foreach (var transform in doc.Descendants(A + "xfrm").ToArray()) { transform.Remove(); }
            foreach (var color in doc.Descendants(A + "srgbClr")) { color.SetAttributeValue("val", ((string?)color.Attribute("val"))?.ToLowerInvariant()); }
            foreach (var element in doc.Descendants(A + "custGeom").DescendantsAndSelf())
            { foreach (var attribute in element.Attributes()) { attribute.Value = attribute.Value.Replace("OdsOox", "Equivalent", StringComparison.Ordinal); } }
            Write(zip, "xl/drawings/drawing1.xml", doc);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry"));
    });

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var target = zip.CreateEntry(part).Open(); xml.Save(target); }
}

public sealed class SpreadsheetShapeConversionTests
{
    private const string Paint = "<style:style style:name=\"G\" style:family=\"graphic\"><style:graphic-properties draw:fill=\"none\" draw:stroke=\"none\" fo:padding=\"0cm\"/></style:style>";
    internal static MemoryStream Source(string shape, string automatic, bool inCell)
    {
        const string draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        var content = inCell ? "<table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-columns-repeated=\"2\"><text:p>left " + shape + "right</text:p></table:table-cell></table:table-row>" : "<table:shapes>" + shape + "</table:shapes><table:table-column/><table:table-row/>";
        return SpreadsheetStyleTests.Package("<office:styles xmlns:draw=\"" + draw + "\">" + Paint + "</office:styles>", "<office:automatic-styles xmlns:draw=\"" + draw + "\">" + automatic + "</office:automatic-styles>",
            "<table:table xmlns:draw=\"" + draw + "\" table:name=\"Shapes\">" + content + "</table:table>");
    }
    internal static string Rectangle(string text) => "<draw:rect draw:style-name=\"G\" svg:width=\"2cm\" svg:height=\"1cm\"><text:p>" + text + "</text:p></draw:rect>";

    [Theory]
    [InlineData("diamond", true)]
    [InlineData("horizontal", false)]
    [InlineData("contour", false)]
    [InlineData("text-area", false)]
    [InlineData("glue", false)]
    [InlineData("label", false)]
    [InlineData("adjustment", false)]
    public Task CalcEnhancedDiamondRequiresNativeContourAndEmptyLabel(string profile, bool supported)
        => AssertCalcEnhancedPresetAsync("diamond", "diamond", profile, supported,
            "M 10800 0 L 21600 10800 10800 21600 0 10800 10800 0 Z N", "5400 5400 16200 16200",
            "10800 0 0 10800 10800 21600 21600 10800", "");

    [Theory]
    [InlineData("triangle", true)]
    [InlineData("contour", false)]
    [InlineData("horizontal", true)]
    [InlineData("vertical", true)]
    [InlineData("both", true)]
    [InlineData("mirrored-contour", false)]
    [InlineData("mirrored-label", false)]
    [InlineData("label", false)]
    public Task CalcEnhancedRightTriangleRequiresNativeContourAndEmptyLabel(string profile, bool supported)
        => AssertCalcEnhancedPresetAsync("right-triangle", "rtTriangle", profile, supported,
            "M 0 0 L 21600 21600 0 21600 0 0 Z N", "1900 12700 12700 19700",
            "0 0 0 10800 0 21600 10800 21600 21600 21600 10800 10800", "");

    [Theory]
    [InlineData("centered", true)]
    [InlineData("adjustment", false)]
    [InlineData("equation", false)]
    [InlineData("handle", false)]
    [InlineData("label", false)]
    public Task CalcEnhancedIsoscelesTriangleRequiresTheCenteredApex(string profile, bool supported)
    {
        const string geometry = """
            <draw:equation draw:name="f0" draw:formula="$0 "/>
            <draw:equation draw:name="f1" draw:formula="$0 /2"/>
            <draw:equation draw:name="f2" draw:formula="?f1 +10800"/>
            <draw:equation draw:name="f3" draw:formula="$0 *2/3"/>
            <draw:equation draw:name="f4" draw:formula="?f3 +7200"/>
            <draw:equation draw:name="f5" draw:formula="21600-?f0 "/>
            <draw:equation draw:name="f6" draw:formula="?f5 /2"/>
            <draw:equation draw:name="f7" draw:formula="21600-?f6 "/>
            <draw:handle draw:handle-position="$0 top" draw:handle-position-x="$0" draw:handle-position-y="top"
              draw:handle-range-x-minimum="0" draw:handle-range-x-maximum="21600"/>
            """;
        var children = profile switch
        {
            "equation" => geometry.Replace("draw:formula=\"$0 \"", "draw:formula=\"5400\"", StringComparison.Ordinal),
            "handle" => geometry.Replace("draw:handle-range-x-maximum=\"21600\"", "draw:handle-range-x-maximum=\"18000\"", StringComparison.Ordinal),
            _ => geometry
        };
        return AssertCalcEnhancedPresetAsync("isosceles-triangle", "triangle", profile, supported,
            "M ?f0 0 L 21600 21600 0 21600 Z N", "?f1 10800 ?f2 18000 ?f3 7200 ?f4 21600",
            "?f0 0 ?f1 10800 0 21600 10800 21600 21600 21600 ?f7 10800", children);
    }

    private static async Task AssertCalcEnhancedPresetAsync(string sourceType, string nativeType, string profile,
        bool supported, string contour, string textArea, string glue, string geometryChildren)
    {
        var path = profile is "contour" or "mirrored-contour" ? "M 9000 0" + contour[contour.IndexOf(" L ", StringComparison.Ordinal)..] : contour;
        var area = profile == "text-area" ? "5200 5400 16200 16200" : textArea;
        var sites = profile == "glue" ? "10800 0 400 10800 10800 21600 21600 10800" : glue;
        var label = profile is "label" or "mirrored-label" ? "<text:p>Authored label</text:p>" : "<text:p/>";
        var horizontal = profile is "horizontal" or "both" or "mirrored-contour" or "mirrored-label";
        var vertical = profile is "vertical" or "both";
        var mirror = horizontal ? """ draw:mirror-horizontal="true" """ : "";
        if (vertical) { mirror += """ draw:mirror-vertical="true" """; }
        var adjustment = profile == "adjustment" ? " draw:modifiers=\"2400\""
            : geometryChildren.Length != 0 ? " draw:modifiers=\"10800\"" : "";
        var closeGeometry = geometryChildren.Length != 0 ? $">{geometryChildren}</draw:enhanced-geometry>" : "/>";
        using var source = Source($"""
            <draw:custom-shape draw:style-name="G" svg:x="1cm" svg:y="2cm" svg:width="4cm" svg:height="2cm">
              {label}
              <draw:enhanced-geometry draw:type="{sourceType}" svg:viewBox="0 0 21600 21600"
                draw:enhanced-path="{path}" draw:text-areas="{area}" draw:glue-points="{sites}"{adjustment}{mirror}{closeGeometry}
            </draw:custom-shape>
            """, "", false);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (supported)
        {
            await SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None);
            Assert.Empty(sink.Diagnostics);
            await SpreadsheetFormulaTests.Validate(output);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            var a = SpreadsheetImageTests.A;
            var xdr = SpreadsheetImageTests.D;
            Assert.Single(drawing.Descendants(xdr + "absoluteAnchor"));
            Assert.Equal(nativeType, (string?)Assert.Single(drawing.Descendants(a + "prstGeom")).Attribute("prst"));
            Assert.Empty(drawing.Descendants(a + "custGeom"));
            var transform = Assert.Single(drawing.Descendants(a + "xfrm"));
            Assert.Equal(horizontal ? "1" : null, (string?)transform.Attribute("flipH"));
            Assert.Equal(vertical ? "1" : null, (string?)transform.Attribute("flipV"));
        }
        else
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
                source, output, budget, sink, CancellationToken.None));
            const string message = "This worksheet shape has no native preservation mapping and is omitted.";
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Equal(message, Assert.Single(sink.Diagnostics).Message);

            source.Position = 0;
            output.SetLength(0);
            var lossy = new SpreadsheetConversionTests.DiagnosticSink();
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
            Assert.Equal(message, Assert.Single(lossy.Diagnostics).Message);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            Assert.Null(zip.GetEntry("xl/drawings/drawing1.xml"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("positive", "rotate (0.523598775598299) translate (1in 2in)", 19800000, 997938, 1420569)]
    [InlineData("negative", "rotate (-0.523598775598299) translate (1in 2in)", 1800000, 637938, 2140569)]
    [InlineData("boundary", "rotate (0.785398163397448) translate (1in 2in)", 18900000, 958075, 1214242)]
    [InlineData("clockwise boundary", "rotate (-0.785398163397449) translate (1in 2in)", 0, 0, 0)]
    [InlineData("steeper", "rotate (0.785572696322648) translate (1in 2in)", 0, 0, 0)]
    [InlineData("skew", "skewX (0.2) rotate (0.523598775598299) translate (1in 2in)", 0, 0, 0)]
    [InlineData("label", "rotate (0.523598775598299) translate (1in 2in)", 0, 0, 0)]
    [InlineData("cell", "rotate (0.523598775598299) translate (1in 2in)", 0, 0, 0)]
    public Task CalcFixedRectangleKeepsTheQualifiedNativeRotation(string profile, string transformation,
        int angle, int left, int top)
        => AssertCalcFixedShapeRotationAsync("rect", profile, transformation, angle, left, top);

    [Theory]
    [InlineData("counterclockwise", "rotate (0.523598775598299) translate (1in 2in)", 19800000, 997938, 1420569)]
    [InlineData("clockwise", "rotate (-0.523598775598299) translate (1in 2in)", 1800000, 637938, 2140569)]
    [InlineData("boundary", "rotate (0.785398163397448) translate (1in 2in)", 18900000, 958075, 1214242)]
    [InlineData("steeper", "rotate (0.959931088596881) translate (1in 2in)", 0, 0, 0)]
    [InlineData("partial", "rotate (0.523598775598299) translate (1in 2in)", 0, 0, 0)]
    public Task CalcFixedEllipseKeepsTheQualifiedNativeRotation(string profile, string transformation,
        int angle, int left, int top)
        => AssertCalcFixedShapeRotationAsync("ellipse", profile, transformation, angle, left, top);

    private static async Task AssertCalcFixedShapeRotationAsync(string shape, string profile, string transformation,
        int angle, int left, int top)
    {
        var label = profile == "label" ? "Authored label" : "";
        var partial = profile == "partial" ? """ draw:kind="section" draw:start-angle="0deg" draw:end-angle="90deg" """ : "";
        using var source = Source($"""<draw:{shape} draw:style-name="G" svg:width="4cm" svg:height="2cm" draw:transform="{transformation}"{partial}><text:p>{label}</text:p></draw:{shape}>""",
            "", profile == "cell");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (angle != 0)
        {
            await SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None);
            Assert.Empty(sink.Diagnostics);
            await SpreadsheetFormulaTests.Validate(output);
        }
        else
        {
            const string message = "Drawing transforms require an ungrouped fixed-size picture with an absolute anchor on a left-to-right worksheet. The transform is omitted.";
            var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
                source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Equal(message, Assert.Single(sink.Diagnostics).Message);

            source.Position = 0;
            output.SetLength(0);
            var lossy = new SpreadsheetConversionTests.DiagnosticSink();
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
            Assert.NotEmpty(lossy.Diagnostics);
            Assert.Equal(message, lossy.Diagnostics[0].Message);
        }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var a = SpreadsheetImageTests.A;
        var xdr = SpreadsheetImageTests.D;
        var transforms = drawing.Descendants(a + "xfrm").ToArray();
        if (angle == 0)
        {
            Assert.NotEmpty(transforms);
            Assert.All(transforms, transform => Assert.Null(transform.Attribute("rot")));
        }
        else
        {
            var native = Assert.Single(transforms);
            var anchor = Assert.Single(drawing.Descendants(xdr + "absoluteAnchor"));
            Assert.Equal(angle, (int?)native.Attribute("rot"));
            var position = Assert.Single(anchor.Elements(xdr + "pos"));
            var inner = Assert.Single(native.Elements(a + "off"));
            Assert.Equal(left, (int?)position.Attribute("x"));
            Assert.Equal(top, (int?)position.Attribute("y"));
            Assert.Equal(left, (int?)inner.Attribute("x"));
            Assert.Equal(top, (int?)inner.Attribute("y"));
            Assert.Equal(shape, (string?)Assert.Single(drawing.Descendants(a + "prstGeom")).Attribute("prst"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(true, "0%", true)]
    [InlineData(false, "0%", false)]
    [InlineData(true, "25%", true)]
    [InlineData(true, "99%", true)]
    [InlineData(true, "100%", false)]
    public Task CalcRectangleGradientKeepsOnlyMatchedFullEndpointPaint(bool matchingInsertion, string border, bool supported)
        => AssertCalcShapeGradientAsync("rect", matchingInsertion, border, "", supported);

    [Theory]
    [InlineData(true, "0%", "", true)]
    [InlineData(false, "0%", "", false)]
    [InlineData(true, "25%", "", false)]
    [InlineData(true, "0%", "Label", false)]
    public Task CalcEllipseGradientKeepsOnlyMatchedBorderlessPaint(bool matchingInsertion, string border, string label, bool supported)
        => AssertCalcShapeGradientAsync("ellipse", matchingInsertion, border, label, supported);

    private static async Task AssertCalcShapeGradientAsync(string shape, bool matchingInsertion, string border, string label, bool supported)
    {
        const string draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        const string loext = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
        const string svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        var insertion = matchingInsertion ? "Accent" : "Different";
        var text = shape == "ellipse" ? $"<text:p>{label}</text:p>" : "";
        using var bare = SpreadsheetStyleTests.Package($"""
            <office:styles xmlns:draw="{draw}" xmlns:loext="{loext}" xmlns:svg="{svg}">
              <draw:gradient draw:name="Accent" draw:style="linear" draw:start-color="#eb1a3d" draw:end-color="#0938d0"
                draw:start-intensity="100%" draw:end-intensity="100%" draw:border="{border}" draw:angle="35deg">
                <loext:gradient-stop svg:offset="0" loext:color-type="rgb" loext:color-value="#eb1a3d"/>
                <loext:gradient-stop svg:offset="1" loext:color-type="rgb" loext:color-value="#0938d0"/>
              </draw:gradient>
            </office:styles>
            """, $"""
            <office:automatic-styles xmlns:draw="{draw}" xmlns:loext="{loext}">
              <style:style style:name="Rectangle" style:family="graphic">
                <style:graphic-properties draw:fill="gradient" draw:fill-gradient-name="Accent" draw:stroke="none"/>
              </style:style>
              <style:style style:name="Insertion" style:family="paragraph">
                <loext:graphic-properties draw:fill="gradient" draw:fill-gradient-name="{insertion}"/>
              </style:style>
            </office:automatic-styles>
            """, $"""
            <table:table table:name="Shapes" xmlns:draw="{draw}" xmlns:svg="{svg}">
              <table:shapes>
                <draw:{shape} draw:style-name="Rectangle" draw:text-style-name="Insertion" svg:width="4cm" svg:height="2cm">{text}</draw:{shape}>
              </table:shapes>
              <table:table-column/><table:table-row/>
            </table:table>
            """);
        using var input = MetadataTestPackages.WithMetadata(bare, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, strict,
            new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("}gradient.", failure.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(0, strict.Length);

        input.Position = 0;
        using var lossy = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, item => item.Message == failure.Diagnostic.Message);
        Assert.Equal(supported && border == "0%", sink.Diagnostics.Any(item => item.Message.Contains("named gradient palette", StringComparison.Ordinal)));
        Assert.Equal(supported && border != "0%", sink.Diagnostics.Any(item => item.Message.Contains("retain the flat fill border", StringComparison.Ordinal)));
        await SpreadsheetFormulaTests.Validate(lossy);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var a = SpreadsheetImageTests.A;
        Assert.Equal(shape, (string?)Assert.Single(drawing.Descendants(a + "prstGeom")).Attribute("prst"));
        if (!supported)
        {
            Assert.Empty(drawing.Descendants(a + "gradFill"));
            var properties = Assert.Single(drawing.Descendants(SpreadsheetImageTests.D + "spPr"));
            Assert.Single(properties.Elements(a + "noFill"));
            return;
        }
        var gradient = Assert.Single(drawing.Descendants(a + "gradFill"));
        Assert.Equal("0", (string?)gradient.Attribute("rotWithShape"));
        Assert.Equal("3300000", (string?)gradient.Element(a + "lin")?.Attribute("ang"));
        var start = border switch { "25%" => "25000", "99%" => "99000", _ => "0" };
        Assert.Equal(new (string?, string?)[] { (start, "EB1A3D"), ("100000", "0938D0") },
            gradient.Descendants(a + "gs").Select(stop => ((string?)stop.Attribute("pos"), (string?)stop.Element(a + "srgbClr")?.Attribute("val"))));
    }

    [Theory]
    [InlineData("solid", true)]
    [InlineData("none", false)]
    public async Task LossyAutomaticRectangleTextKeepsAnIndependentFixedRun(string fill, bool automatic)
    {
        using var input = Source("""
            <draw:rect draw:style-name="Contrast" svg:width="4cm" svg:height="1cm">
              <text:p>Automatic<text:span text:style-name="Fixed">Fixed</text:span></text:p>
            </draw:rect>
            """, $"""
            <style:style style:name="Contrast" style:family="graphic">
              <style:graphic-properties draw:fill="{fill}" draw:fill-color="#171717" draw:stroke="none"/>
              <style:text-properties style:use-window-font-color="true"/>
            </style:style>
            <style:style style:name="Fixed" style:family="text"><style:text-properties fo:color="#2877b0"/></style:style>
            """, false);
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, strict,
            new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("fixed RGB or black", error.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        using var lossy = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(automatic ? "Automatic shape text color uses the native default, which may become fixed after an editor save."
            : error.Diagnostic.Message, warning.Message);
        await SpreadsheetFormulaTests.Validate(lossy);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var a = SpreadsheetImageTests.A;
        string? Fill(XElement? runFormat) => (string?)runFormat?.Element(a + "solidFill")?.Element(a + "srgbClr")?.Attribute("val");
        Assert.All(drawing.Descendants(a + "defRPr"), r => Assert.Equal(automatic ? null : "000000", Fill(r)));
        Assert.Equal(new[] { ("Automatic", automatic ? null : "000000"), ("Fixed", "2877B0") },
            drawing.Descendants(a + "r").Select(r => (r.Element(a + "t")!.Value, Fill(r.Element(a + "rPr")))));
    }

    [Theory]
    [InlineData("none", false, true)]
    [InlineData("screen", false, false)]
    [InlineData("printer", false, false)]
    [InlineData("none", true, false)]
    public async Task LossyFixedRectanglesKeepOnlyQualifiedHiddenState(string display, bool inCell, bool hidden)
    {
        var rectangle = Rectangle("Editable").Replace("<draw:rect ", $"<draw:rect xmlns:drawooo=\"http://openoffice.org/2010/draw\" drawooo:display=\"{display}\" ", StringComparison.Ordinal);
        using var input = Source(rectangle, "", inCell);
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(input, strict, budget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("}display on element", Assert.Single(strictSink.Diagnostics).Message, StringComparison.Ordinal);

        input.Position = 0;
        using var lossy = new MemoryStream();
        var lossySink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, lossySink, CancellationToken.None);
        Assert.All(lossySink.Diagnostics, warning => Assert.Equal(strictSink.Diagnostics[0].Message, warning.Message));
        Assert.NotEmpty(lossySink.Diagnostics);
        await SpreadsheetFormulaTests.Validate(lossy);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var x = SpreadsheetImageTests.D;
        var shapes = drawing.Descendants(x + "sp").ToArray();
        var anchors = drawing.Descendants(x + "clientData").ToArray();
        Assert.Equal(inCell ? 4 : 1, shapes.Length);
        Assert.Equal(shapes.Length, anchors.Length);
        Assert.All(anchors, anchor => Assert.Equal(hidden ? "0" : null, (string?)anchor.Attribute("fPrintsWithSheet")));
        Assert.All(shapes, shape =>
        {
            var identity = Assert.Single(shape.Descendants(x + "cNvPr"));
            Assert.Equal(hidden ? "1" : null, (string?)identity.Attribute("hidden"));
            Assert.Equal("Editable", Assert.Single(shape.Descendants(SpreadsheetImageTests.A + "t")).Value);
        });
    }

    [Fact]
    public async Task CellParagraphShapesRepeatIndependentlyFromTheirSurroundingText()
    {
        using var input = Source(Rectangle("Inside"), "", true); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var x = SpreadsheetImageTests.D; var a = SpreadsheetImageTests.A;
        Assert.Equal(4, drawing.Root?.Elements(x + "oneCellAnchor").Count()); Assert.Equal(4, drawing.Descendants(x + "cNvPr").Select(e => (string?)e.Attribute("id")).Distinct().Count());
        Assert.All(drawing.Descendants(x + "sp"), s => Assert.Equal("Inside", string.Concat(s.Descendants(a + "t").Select(t => t.Value))));
        Assert.All(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "t"), t => Assert.Equal("left right", t.Value));
    }

    [Fact]
    public async Task ShapeParagraphStorageCanExceedTheCellTextBound()
    {
        var text = new string('x', 90000); using var input = Source(Rectangle(text), "", false); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Equal(text, string.Concat(drawing.Descendants(SpreadsheetImageTests.A + "t").Select(t => t.Value)));
    }

    [Theory]
    [InlineData("<text:span text:style-name=\"Missing\"/>")]
    [InlineData("<text:span text:style-name=\"Missing\"></text:span>")]
    public async Task EmptySpansStillValidateReferencedStyles(string text)
    {
        using var input = Source(Rectangle(text), "", false); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task EveryRefusalAndCancellationRefundsTheSharedDrawingAndTextOwners()
    {
        using var input = Source(Rectangle("Label<text:s text:c=\"3\"/><text:span>text</text:span>"), "", true);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("fo:padding=\"1cm\" fo:padding-left=\"2cm\"")]
    [InlineData("fo:padding-left=\"2cm\" fo:padding=\"1cm\"")]
    public async Task SpecificTextInsetsOverrideTheShorthandInEitherAttributeOrder(string attributes)
    {
        var style = "<style:style style:name=\"Inset\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:graphic-properties " + attributes + "/></style:style>";
        var shape = Rectangle("Label").Replace("style-name=\"G\"", "style-name=\"Inset\"", StringComparison.Ordinal)
            .Replace("width=\"2cm\"", "width=\"8cm\"", StringComparison.Ordinal).Replace("height=\"1cm\"", "height=\"4cm\"", StringComparison.Ordinal);
        using var input = Source(shape, style, false);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var body = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(SpreadsheetImageTests.A + "bodyPr").Single();
        Assert.Equal("720000", (string?)body.Attribute("lIns")); Assert.Equal("360000", (string?)body.Attribute("rIns"));
    }

    [Theory]
    [InlineData("2cm", "1cm", "1cm", "2cm", true, false)]
    [InlineData("1cm", "2cm", "2cm", "1cm", false, true)]
    [InlineData("2cm", "2cm", "1cm", "1cm", true, true)]
    public async Task DirectedLinesRetainTheirEndpointsThroughNativeOrientation(string x1, string y1, string x2, string y2, bool flipHorizontal, bool flipVertical)
    {
        const string lineStyle = "<style:style style:name=\"Line\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:graphic-properties draw:stroke=\"solid\" svg:stroke-color=\"#112233\" svg:stroke-width=\"1pt\"/></style:style>";
        var shape = $"<draw:line draw:style-name=\"Line\" svg:x1=\"{x1}\" svg:y1=\"{y1}\" svg:x2=\"{x2}\" svg:y2=\"{y2}\"/>";
        using var input = Source(shape, lineStyle, false); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); var x = SpreadsheetImageTests.D; var a = SpreadsheetImageTests.A;
        var transform = drawing.Descendants(a + "xfrm").Single(); Assert.Equal(flipHorizontal, (string?)transform.Attribute("flipH") == "1"); Assert.Equal(flipVertical, (string?)transform.Attribute("flipV") == "1");
        Assert.Equal("360000", (string?)drawing.Descendants(x + "pos").Single().Attribute("x")); Assert.Equal("360000", (string?)drawing.Descendants(x + "pos").Single().Attribute("y"));
        Assert.Equal("line", (string?)drawing.Descendants(a + "prstGeom").Single().Attribute("prst"));
    }

    [Fact]
    public async Task CellResizingShapesUseTheirLiveMarkersWithoutAConflictingFixedExtent()
    {
        var shape = "<draw:ellipse draw:style-name=\"G\" table:end-cell-address=\"Shapes.C3\" table:end-x=\"0.2cm\" table:end-y=\"0.3cm\"/>";
        using var input = Source(shape, "", true); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); var x = SpreadsheetImageTests.D; var a = SpreadsheetImageTests.A;
        Assert.Equal(4, drawing.Root?.Elements(x + "twoCellAnchor").Count()); Assert.Empty(drawing.Descendants(a + "ext"));
        Assert.Equal(new[] { "2", "2", "3", "3" }, drawing.Descendants(x + "to").Select(n => n.Element(x + "row")?.Value ?? "").ToArray());
    }

    [Fact]
    public async Task UnqualifiedSizeLossOmitsTheShapeAndPreservesTheSurroundingCell()
    {
        var shape = Rectangle("Label").Replace("svg:width=\"2cm\"", "svg:width=\"50%\"", StringComparison.Ordinal);
        using var input = Source(shape, "", true); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(zip.GetEntry("xl/drawings/drawing1.xml")); Assert.All(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "t"), t => Assert.Equal("left right", t.Value));
    }

    [Fact]
    public async Task CanceledDrawingWritesKeepRetainedTextAdmittedUntilTheBorrowerReturns()
    {
        using var source = Source(Rectangle(new string('x', 90000)), "", false); var bytes = source.ToArray();
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var input = new MemoryStream(bytes); using var target = new MemoryStream();
        using var output = new ZipPartGateStream(target, "xl/drawings/drawing1.xml"); using var cancellation = new CancellationTokenSource();
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1024 * 1024);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
        using var replayInput = new MemoryStream(bytes); using var replay = new MemoryStream();
        await SpreadsheetConversionTests.Convert(replayInput, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(replay);
    }

    [Theory]
    [InlineData("solid", "none", "none")]
    [InlineData("none", "double", "none")]
    [InlineData("solid", "double", "dbl")]
    public async Task ShapeRunsUseTheSameResolvedUnderlinePolicyAsCells(string style, string type, string expected)
    {
        var automatic = $"<style:style style:name=\"U\" style:family=\"text\"><style:text-properties style:text-underline-style=\"{style}\" style:text-underline-type=\"{type}\"/></style:style>";
        using var input = Source(Rectangle("<text:span text:style-name=\"U\">Label</text:span>"), automatic, false); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var run = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(SpreadsheetImageTests.A + "rPr").Single();
        Assert.Equal(expected, (string?)run.Attribute("u"));
    }

    [Fact]
    public async Task PicturesAndShapesShareNativeOrderingAndDistinctIdentities()
    {
        const string draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        var shape = Rectangle("Shape").Replace("draw:style-name=\"G\"", "draw:style-name=\"G\" draw:z-index=\"2\"", StringComparison.Ordinal);
        var frame = SpreadsheetImageTests.Frame("svg:width=\"1cm\" svg:height=\"1cm\" draw:z-index=\"1\"");
        var paint = Paint.Replace("<style:style ", "<style:style xmlns:draw=\"" + draw + "\" ", StringComparison.Ordinal);
        using var input = SpreadsheetImageTests.Source("<table:table xmlns:draw=\"" + draw + "\" table:name=\"Shapes\"><table:shapes>" + shape + frame + "</table:shapes><table:table-column/><table:table-row/></table:table>", paint, TextDocumentImageTests.Png, "image/png");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); var x = SpreadsheetImageTests.D;
        Assert.Equal(new[] { "pic", "sp" }, drawing.Root?.Elements().Select(n => n.Elements().Single(e => e.Name == x + "pic" || e.Name == x + "sp").Name.LocalName).ToArray());
        Assert.Equal(2, drawing.Descendants(x + "cNvPr").Select(n => (string?)n.Attribute("id")).Distinct().Count());
        using var media = zip.Entries.Single(e => e.FullName.StartsWith("xl/media/", StringComparison.Ordinal)).Open(); using var bytes = new MemoryStream(); media.CopyTo(bytes);
        Assert.Equal(TextDocumentImageTests.Png, bytes.ToArray());
    }
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CircleGeometryFixture() : SemanticFeatureFixture("circle-geometry.ods.xml", "features/circle-geometry-expectations.json", ["content", "geometry"]);

public sealed class SpreadsheetCircleTests
{
    private static readonly XNamespace X = SpreadsheetImageTests.D;
    private static readonly XNamespace A = SpreadsheetImageTests.A;

    [Theory]
    [InlineData("circle", "svg:cx=\"3cm\" svg:cy=\"3cm\" svg:r=\"1.5cm\"", 540000L, 540000L, 1080000L, 1080000L)]
    [InlineData("ellipse", "svg:cx=\"3cm\" svg:cy=\"6cm\" svg:rx=\"2cm\" svg:ry=\"1cm\"", 360000L, 1800000L, 1440000L, 720000L)]
    [InlineData("circle", "svg:x=\"5cm\" svg:y=\"1.5cm\" svg:width=\"3cm\" svg:height=\"3cm\"", 1800000L, 540000L, 1080000L, 1080000L)]
    [InlineData("circle", "svg:width=\"3cm\" svg:height=\"2cm\"", 0L, 0L, 1080000L, 720000L)]
    [InlineData("circle", "svg:cx=\"10cm\" svg:cy=\"8cm\" svg:r=\"0cm\"", 3600000L, 2880000L, 0L, 0L)]
    [InlineData("circle", "svg:cx=\"-.5cm\" svg:cy=\".5cm\" svg:r=\"1cm\"", -540000L, -180000L, 720000L, 720000L)]
    [InlineData("circle", "svg:cx=\".00008pt\" svg:cy=\".00012pt\" svg:r=\".00004pt\"", 1L, 1L, 1L, 1L)]
    [InlineData("circle", "svg:cx=\"2147483648pt\" svg:cy=\"2pt\" svg:r=\"1pt\"", 27273042316900L, 12700L, 25400L, 25400L)]
    [InlineData("ellipse", "draw:kind=\" full \" svg:width=\"2cm\" svg:height=\"1cm\"", 0L, 0L, 720000L, 360000L)]
    public async Task PhysicalBoundsRoundOnlyAfterTheAuthoredGeometryIsDerived(string kind, string attributes, long x, long y, long width, long height)
    {
        using var input = Source(kind, attributes, "Label"); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            using var zip = ZipFile.OpenRead(path); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); var anchor = Assert.Single(drawing.Root?.Elements() ?? []);
            Assert.Equal(new[] { x, y }, new[] { Value(anchor.Element(X + "pos"), "x"), Value(anchor.Element(X + "pos"), "y") });
            Assert.Equal(new[] { width, height }, new[] { Value(anchor.Element(X + "ext"), "cx"), Value(anchor.Element(X + "ext"), "cy") });
            Assert.Equal("ellipse", (string?)Assert.Single(drawing.Descendants(A + "prstGeom")).Attribute("prst")); Assert.Equal("Label", string.Concat(drawing.Descendants(A + "t").Select(t => t.Value)));
        });
    }

    [Theory]
    [InlineData("circle", "svg:cx=\"3cm\" svg:r=\"1cm\"")]
    [InlineData("circle", "svg:cx=\"3cm\" svg:cy=\"3cm\"")]
    [InlineData("circle", "svg:cx=\"3cm\" svg:cy=\"3cm\" svg:r=\"-1cm\"")]
    [InlineData("ellipse", "svg:cx=\"3cm\" svg:cy=\"3cm\" svg:rx=\"1cm\"")]
    [InlineData("ellipse", "svg:cx=\"3cm\" svg:cy=\"3cm\" svg:rx=\"oopsmm\" svg:ry=\"1cm\"")]
    [InlineData("circle", "svg:cx=\"NaNcm\" svg:cy=\"3cm\" svg:r=\"1cm\"")]
    [InlineData("circle", "draw:kind=\"egg\" svg:width=\"1cm\" svg:height=\"1cm\"")]
    [InlineData("circle", "draw:kind=\"egg\" svg:cx=\"1cm\" svg:cy=\"1cm\" svg:r=\"1px\"")]
    public async Task MalformedKnownGeometryFailsUnderBothPolicies(string kind, string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(kind, attributes, "Label"); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None)); Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("circle", "svg:cx=\"3cm\" svg:cy=\"3cm\" svg:r=\"1px\"")]
    [InlineData("ellipse", "svg:cx=\"3cm\" svg:cy=\"3cm\" svg:rx=\"1cm\" svg:ry=\"50%\"")]
    [InlineData("circle", "draw:kind=\"arc\" svg:width=\"2cm\" svg:height=\"1cm\"")]
    [InlineData("circle", "draw:kind=\"cut\" svg:width=\"2cm\" svg:height=\"1cm\"")]
    [InlineData("circle", "draw:kind=\"section\" svg:width=\"2cm\" svg:height=\"1cm\"")]
    [InlineData("ellipse", "draw:kind=\"arc\" svg:width=\"2cm\" svg:height=\"1cm\"")]
    [InlineData("ellipse", "draw:kind=\"cut\" svg:width=\"2cm\" svg:height=\"1cm\"")]
    [InlineData("ellipse", "draw:kind=\"section\" svg:width=\"2cm\" svg:height=\"1cm\"")]
    public async Task UnrepresentableGeometryRequiresWholeObjectLossIncludingItsLabel(string kind, string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(kind, attributes, "Must not become a full disk"); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            { var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); }
            else
            {
                await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); Assert.Single(sink.Diagnostics); Assert.Contains("whole shape", sink.Diagnostics[0].Message, StringComparison.Ordinal);
                using var zip = new ZipArchive(new MemoryStream(output.ToArray())); Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("xl/drawings/", StringComparison.Ordinal));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("svg:cx=\"0cm\" svg:cy=\"0cm\" svg:r=\"20000000in\"")]
    [InlineData("svg:cx=\"-20000000in\" svg:cy=\"0cm\" svg:r=\"20000000in\"")]
    public async Task DerivedNativeCoordinateLimitsRefundTheBorrowedBudget(string attributes)
    {
        using var input = Source("circle", attributes, ""); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None)); Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task WideStandardExtentsAreNotClampedToTheValidatorApplicationLimit()
    {
        // ST_PositiveCoordinate is wider than the SDK's Excel-specific Int32 rule.
        // The published XSD and actual Excel controls qualify that distinction separately.
        using var input = Source("circle", "svg:cx=\"30000000in\" svg:cy=\"2cm\" svg:r=\"1000000in\"", ""); using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); var anchor = Assert.Single(drawing.Root?.Elements() ?? []);
        Assert.Equal(26517600000000L, Value(anchor.Element(X + "pos"), "x")); Assert.Equal(1828800000000L, Value(anchor.Element(X + "ext"), "cx")); Assert.Equal(1828800000000L, Value(anchor.Element(X + "ext"), "cy"));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RepeatedCellAndParagraphDrawingsUseTheSamePlacementPath(bool paragraph)
    {
        const string shape = "<draw:circle draw:style-name=\"G\" svg:cx=\"2cm\" svg:cy=\"2cm\" svg:r=\"1cm\"/>";
        const string paint = "<office:automatic-styles xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"><style:style style:name=\"G\" style:family=\"graphic\"><style:graphic-properties draw:fill=\"none\" draw:stroke=\"none\"/></style:style></office:automatic-styles>";
        var body = "<table:table xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" table:name=\"Shapes\"><table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-columns-repeated=\"2\">" + (paragraph ? "<text:p>" + shape + "</text:p>" : shape) + "</table:table-cell></table:table-row></table:table>";
        using var input = SpreadsheetStyleTests.Package("", paint, body); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Equal(4, drawing.Root?.Elements(X + "oneCellAnchor").Count()); Assert.Equal(4, drawing.Descendants(X + "cNvPr").Select(n => (string?)n.Attribute("id")).Distinct().Count()); Assert.All(drawing.Descendants(A + "prstGeom"), g => Assert.Equal("ellipse", (string?)g.Attribute("prst")));
    }

    [Fact]
    public async Task CellEndpointsKeepPriorityOverConflictingFixedSizes()
    {
        const string shape = "<draw:circle draw:style-name=\"G\" svg:width=\"badcm\" svg:height=\"badcm\" table:end-cell-address=\"Shapes.C3\" table:end-x=\"0.2cm\" table:end-y=\"0.3cm\"/>";
        using var input = SpreadsheetShapeConversionTests.Source(shape, "", true); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); Assert.Equal(4, drawing.Root?.Elements(X + "twoCellAnchor").Count()); Assert.Empty(drawing.Descendants(A + "ext"));
    }

    [Fact]
    public async Task CellEndpointsOverrideAnUnusedOversizedDiameterAfterItsOriginIsDerived()
    {
        const string shape = "<draw:circle draw:style-name=\"G\" svg:cx=\"30000000in\" svg:cy=\"30000000in\" svg:r=\"30000000in\" table:end-cell-address=\"Shapes.C3\" table:end-x=\"0.2cm\" table:end-y=\"0.3cm\"/>";
        using var input = SpreadsheetShapeConversionTests.Source(shape, "", true); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Equal(4, drawing.Root?.Elements(X + "twoCellAnchor").Count()); Assert.All(drawing.Root?.Elements(X + "twoCellAnchor") ?? [], anchor => { Assert.Equal(0L, (long?)anchor.Element(X + "from")?.Element(X + "colOff")); Assert.Equal(0L, (long?)anchor.Element(X + "from")?.Element(X + "rowOff")); }); Assert.Empty(drawing.Descendants(A + "ext"));
    }

    private static MemoryStream Source(string kind, string attributes, string label) => SpreadsheetShapeConversionTests.Source("<draw:" + kind + " draw:style-name=\"G\" " + attributes + "><text:p>" + label + "</text:p></draw:" + kind + ">", "", false);
    private static long Value(XElement? element, string attribute) => (long?)element?.Attribute(attribute) ?? throw new InvalidDataException();
}

public sealed class CircleGeometryIntentTests(CircleGeometryFixture fixture) : IClassFixture<CircleGeometryFixture>
{
    private static readonly XNamespace X = SpreadsheetImageTests.D;
    private static readonly XNamespace A = SpreadsheetImageTests.A;

    [Theory]
    [InlineData("geometry")] [InlineData("center")] [InlineData("diameter")] [InlineData("ellipse-axis")]
    [InlineData("zero")] [InlineData("label")] [InlineData("description")] [InlineData("live-drawing")]
    public Task SchemaValidGeometryChangesCannotHideBehindUnchangedCells(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var doc = SpreadsheetConversionTests.ReadXml(zip, part); var name = mutation == "ellipse-axis" ? "Ellipse radius" : mutation == "zero" ? "Zero radius" : "Circle radius"; var anchor = doc.Root?.Elements().Single(n => n.Descendants(X + "cNvPr").Any(id => (string?)id.Attribute("name") == name)) ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "geometry": anchor.Descendants(A + "prstGeom").Single().SetAttributeValue("prst", "rect"); break;
                case "center": anchor.Element(X + "pos")?.SetAttributeValue("x", "0"); break;
                case "diameter": case "ellipse-axis": anchor.Element(X + "ext")?.SetAttributeValue("cx", "720000"); anchor.Descendants(A + "xfrm").Elements(A + "ext").Single().SetAttributeValue("cx", "720000"); break;
                case "zero": anchor.Remove(); break;
                case "label": case "live-drawing": anchor.Descendants(A + "t").Single().Value = "Changed"; break;
                case "description": anchor.Descendants(X + "cNvPr").Single().SetAttributeValue("descr", "Changed"); break;
            }
            if (mutation == "live-drawing") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/active.xml", "drawing", doc); }
            else { Write(zip, part, doc); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "geometry")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentNativeBindingsRetainBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); var id = 100;
            foreach (var identity in doc.Descendants(X + "cNvPr")) { identity.SetAttributeValue("id", id++); }
            foreach (var transform in doc.Descendants(A + "xfrm").ToArray()) { transform.Remove(); }
            Write(zip, "xl/drawings/drawing1.xml", doc);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsSharedDrawingOwners()
    {
        var source = await FeatureFixtureSource.CreateAsync("circle-geometry.ods.xml"); await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

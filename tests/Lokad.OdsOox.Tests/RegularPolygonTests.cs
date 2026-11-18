using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class RegularPolygonFixture() : SemanticFeatureFixture("regular-polygons.ods.xml", "features/regular-polygons-expectations.json", ["content", "geometry", "labels"]);

public sealed class RegularPolygonIntentTests(RegularPolygonFixture fixture) : IClassFixture<RegularPolygonFixture>
{
    [Theory]
    [InlineData("point", "geometry")]
    [InlineData("viewport", "geometry")]
    [InlineData("closure", "geometry")]
    [InlineData("paint", "geometry")]
    [InlineData("live-drawing", "geometry")]
    [InlineData("label", "labels")]
    [InlineData("description", "labels")]
    [InlineData("cell", "content")]
    public Task SchemaValidMutationsFailOnlyTheirSourceAspect(string mutation, string fails) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = mutation == "cell" ? "xl/worksheets/sheet1.xml" : "xl/drawings/drawing1.xml";
            var doc = SpreadsheetConversionTests.ReadXml(zip, part); var a = SpreadsheetImageTests.A; var x = SpreadsheetImageTests.D;
            var contour = doc.Descendants(a + "path").FirstOrDefault();
            switch (mutation)
            {
                case "point" or "live-drawing":
                    var point = doc.Descendants(a + "pt").First(); point.SetAttributeValue("x", long.Parse((string?)point.Attribute("x") ?? "", CultureInfo.InvariantCulture) + 1); break;
                case "viewport": contour?.SetAttributeValue("w", "1073741823"); break;
                case "closure": contour?.Element(a + "close")?.Remove(); break;
                case "paint": doc.Descendants(a + "solidFill").First().Element(a + "srgbClr")?.SetAttributeValue("val", "000000"); break;
                case "label": doc.Descendants(a + "t").First().Value += "!"; break;
                case "description": doc.Descendants(x + "cNvPr").First().SetAttributeValue("descr", "Changed"); break;
                default: doc.Descendants(SpreadsheetPrintTests.S + "c").Single(c => (string?)c.Attribute("r") == "B1").Element(SpreadsheetPrintTests.S + "v")?.SetValue("0"); break;
            }
            if (mutation == "live-drawing")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/live.xml", "drawing", doc); }
            else { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "content", "geometry", "labels" })
        {
            var differences = ContentExpectations.Check(path, expected, intent);
            if (intent == fails) { Assert.NotEmpty(differences); } else { Assert.Empty(differences); }
        }
    });

    [Fact]
    public Task EquivalentIntegerViewportPassesBothShapeAspects() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var a = SpreadsheetImageTests.A; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var contour = doc.Descendants(a + "path").First(); contour.SetAttributeValue("w", "2"); contour.SetAttributeValue("h", "1");
            foreach (var point in contour.Descendants(a + "pt"))
            {
                point.SetAttributeValue("x", long.Parse((string?)point.Attribute("x") ?? "", CultureInfo.InvariantCulture) / 536870912);
                point.SetAttributeValue("y", long.Parse((string?)point.Attribute("y") ?? "", CultureInfo.InvariantCulture) / 1073741824);
            }
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "content", "geometry", "labels" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    [Fact]
    public Task UnknownShapeAspectCannotBecomeAnEmptySuccessfulCheck() => fixture.WithCopyAsync((path, expected) =>
    {
        var json = JsonNode.Parse(File.ReadAllBytes(expected)) ?? throw new InvalidDataException();
        var geometry = json["spreadsheets"]?["geometry"]?.AsObject() ?? throw new InvalidDataException(); geometry["shapeAspect"] = "unknown";
        var modified = Path.ChangeExtension(path, ".json");
        try { File.WriteAllText(modified, json.ToJsonString()); Assert.NotEmpty(ContentExpectations.Check(path, modified, "geometry")); }
        finally { File.Delete(modified); }
    });
}

public sealed class RegularPolygonConversionTests
{
    [Theory]
    [InlineData("")]
    [InlineData("draw:corners=\"3\"")]
    [InlineData("draw:corners=\"0\" draw:concave=\"false\"")]
    [InlineData("draw:corners=\"-2\" draw:concave=\"false\"")]
    [InlineData("draw:corners=\"3.0\" draw:concave=\"false\"")]
    [InlineData("draw:corners=\"3e0\" draw:concave=\"false\"")]
    [InlineData("draw:corners=\"3\" draw:concave=\"1\"")]
    [InlineData("draw:corners=\"3\" draw:concave=\"TRUE\"")]
    [InlineData("draw:corners=\"3\" draw:concave=\"true\"")]
    [InlineData("draw:corners=\"3\" draw:concave=\"true\" draw:sharpness=\"50\"")]
    [InlineData("draw:corners=\"3\" draw:concave=\"true\" draw:sharpness=\"5e1%\"")]
    [InlineData("draw:corners=\"3\" draw:concave=\"true\" draw:sharpness=\"NaN%\"")]
    public async Task MalformedGeometryFailsUnderBothPolicies(string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(attributes, false); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("draw:corners=\"999999999999999999999999\" draw:concave=\"false\"")]
    [InlineData("draw:corners=\"2147483647\" draw:concave=\"true\" draw:sharpness=\"50%\"")]
    public async Task ManagedArrayBoundsFailBeforeAllocation(string attributes)
    {
        using var input = Source(attributes, false); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ScalarAliasesRetainIdenticalNativeBytes()
    {
        using var first = Source("draw:corners=\"5\" draw:concave=\"true\" draw:sharpness=\"50%\"", false);
        using var second = Source("draw:corners=\"+0005\" draw:concave=\" true \" draw:sharpness=\" +050.000% \"", false);
        using var a = await SpreadsheetFormulaTests.Convert(first); using var b = await SpreadsheetFormulaTests.Convert(second);
        Assert.Equal(a.ToArray(), b.ToArray());
    }

    [Theory]
    [InlineData("99.99999999999999999999999999999999999999%", "50%")]
    [InlineData("100.00000000000000000000000000000000000001%", "150%")]
    public async Task TwoTipStarsRetainTheExactSideOfOneHundredPercent(string precise, string equivalent)
    {
        using var first = Source("draw:corners=\"2\" draw:concave=\"true\" draw:sharpness=\"" + precise + "\"", false);
        using var second = Source("draw:corners=\"2\" draw:concave=\"true\" draw:sharpness=\"" + equivalent + "\"", false);
        using var a = await SpreadsheetFormulaTests.Convert(first); using var b = await SpreadsheetFormulaTests.Convert(second);
        Assert.Equal(a.ToArray(), b.ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    public async Task LargeFiniteDecimalPercentagesNormalizeBeforeNativeQuantization(string sign)
    {
        using var input = Source("draw:corners=\"5\" draw:concave=\"true\" draw:sharpness=\"" + sign + new string('9', 500) + "%\"", false);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Equal(10, drawing.Descendants(SpreadsheetImageTests.A + "pt").Count());
    }

    [Fact]
    public async Task CellParagraphRepeatsRetainEveryIndependentShapeAndCell()
    {
        using var input = Source("draw:corners=\"5\" draw:concave=\"true\" draw:sharpness=\"50%\"", true);
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); var a = SpreadsheetImageTests.A; var x = SpreadsheetImageTests.D;
        Assert.Equal(4, drawing.Descendants(x + "sp").Count()); Assert.Equal(4, drawing.Descendants(x + "cNvPr").Select(n => (string?)n.Attribute("id")).Distinct().Count());
        Assert.All(drawing.Descendants(a + "path"), p => { Assert.Equal(10, p.Descendants(a + "pt").Count()); Assert.NotNull(p.Element(a + "close")); });
        Assert.All(drawing.Descendants(a + "t"), t => Assert.Equal("Label", t.Value));
        Assert.All(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "t"), t => Assert.Equal("left right", t.Value));
    }

    [Fact]
    public async Task ExpandedGeometryIsAdmittedBeforeItsArraysAreAllocated()
    {
        using var input = Source("draw:corners=\"200000\" draw:concave=\"false\"", false); using var output = new MemoryStream(); using var budget = new TrackingBudget(4 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.ResourceLimit, error.Failure); Assert.Equal(ConversionDiagnosticCode.MemoryRefused, error.Diagnostic.Code); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("draw:corners=\"1\" draw:concave=\"false\"")]
    [InlineData("draw:corners=\"1\" draw:concave=\"true\" draw:sharpness=\"50%\"")]
    [InlineData("draw:corners=\"2\" draw:concave=\"false\"")]
    [InlineData("draw:corners=\"2\" draw:concave=\"true\" draw:sharpness=\"100%\"")]
    public async Task DegenerateModelsRequireExplicitLossPermission(string attributes)
    {
        using var strict = Source(attributes, true);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(strict)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        using var input = Source(attributes, true); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(zip.GetEntry("xl/drawings/drawing1.xml")); Assert.All(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "t"), t => Assert.Equal("left right", t.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryAdmissionRefusalAndCancellationRefundsGeometry(bool cancel)
    {
        var prepared = await FeatureFixtureSource.CreateAsync("regular-polygons.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(prepared.Input, SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task GeometryRemainsOwnedDuringCancelledDrawingIo()
    {
        var prepared = await FeatureFixtureSource.CreateAsync("regular-polygons.ods.xml"); using var input = new MemoryStream(prepared.Input, false);
        using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "xl/drawings/drawing1.xml");
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0); cancellation.Cancel();
        Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); Assert.False(output.Disposed); Assert.True(input.CanRead);
    }

    private static MemoryStream Source(string attributes, bool repeated)
        => SpreadsheetShapeConversionTests.Source("<draw:regular-polygon draw:style-name=\"G\" svg:width=\"2cm\" svg:height=\"1cm\" " + attributes + "><text:p>Label</text:p></draw:regular-polygon>", "", repeated);
}

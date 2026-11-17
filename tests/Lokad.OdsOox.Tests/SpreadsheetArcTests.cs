using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PartialEllipseFixture() : SemanticFeatureFixture("partial-ellipses.ods.xml", "features/partial-ellipses-expectations.json", ["content", "geometry"]);

public sealed class SpreadsheetArcTests
{
    [Theory]
    [InlineData("svg:width=\"0cm\" svg:height=\"1cm\"", false)]
    [InlineData("svg:width=\"2cm\" svg:height=\"0cm\"", false)]
    [InlineData("svg:width=\"0cm\" svg:height=\"0cm\"", false)]
    [InlineData("", false)]
    [InlineData("table:end-cell-address=\"Shapes.A2\" table:end-x=\"0cm\" table:end-y=\"1cm\"", true)]
    [InlineData("table:end-cell-address=\"Shapes.B1\" table:end-x=\"1cm\" table:end-y=\"0cm\"", true)]
    public async Task CollapsedBoundsFailBeforeInventingAContour(string bounds, bool inCell)
    {
        foreach (var kind in new[] { "arc", "cut", "section" })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = SpreadsheetShapeConversionTests.Source("<draw:ellipse draw:style-name=\"G\" draw:kind=\"" + kind
                    + "\" draw:start-angle=\"30\" draw:end-angle=\"120\" " + bounds + "><text:p>Label</text:p></draw:ellipse>", "", inCell);
                using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
                var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                    new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
                Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData("arc", "arc")]
    [InlineData("cut", "chord")]
    [InlineData("section", "pie")]
    public async Task EqualEndpointsKeepAZeroSweepAndTheirLabel(string kind, string native)
    {
        using var input = Source(kind, "draw:start-angle=\"30\" draw:end-angle=\"390\"");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var intent = JsonDocument.Parse($$"""
            {"sheet":"Shapes","shapes":[{"name":"Shape","anchor":"absolute",
              "position":[0,0],"extent":[720000,360000],"geometry":"{{native}}","arcAngles":[30,390],
              "fill":null,"stroke":null,"vertical":"t","insets":[0,0,0,0],
              "paragraphs":[{"text":"Label","alignment":"l","runs":[]}]}]}
            """);
        await SpreadsheetOutputAssertions.Inspect(output.ToArray(), path =>
        {
            Assert.Empty(SpreadsheetShapes.Check(path, intent.RootElement));
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/drawings/drawing1.xml"; var a = SpreadsheetImageTests.A;
                var document = SpreadsheetConversionTests.ReadXml(zip, part);
                document.Descendants(a + "gd").Single(g => (string?)g.Attribute("name") == "OdsOoxSweep").SetAttributeValue("fmla", "val 21600000");
                zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(SpreadsheetShapes.Check(path, intent.RootElement));
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e309")]
    [InlineData("90turn")]
    [InlineData("90DEG")]
    [InlineData("30 deg")]
    [InlineData("1.2.3rad")]
    [InlineData("1,5grad")]
    public async Task MalformedKnownAnglesFailUnderEitherPolicy(string angle)
    {
        foreach (var kind in new[] { "arc", "full" })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(kind, "draw:start-angle=\"" + angle + "\" draw:end-angle=\"120\"");
                using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
                var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                    new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
                Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData("0", ".000001")]
    [InlineData("359.999999", "0")]
    [InlineData("180", "180.000001")]
    public async Task SubresolutionEndpointsNeverBecomeAnInventedFullCircle(string start, string end)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("section", "draw:start-angle=\"" + start + "\" draw:end-angle=\"" + end + "\"");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
                new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task EquivalentUnitsAndTurnsKeepIdenticalNativeBytes()
    {
        byte[]? baseline = null;
        foreach (var (start, end) in new[] { ("30", "120"), ("30deg", "120deg"), ("33.333333333333336grad", "133.33333333333334grad"),
            ("0.5235987755982988rad", "2.0943951023931953rad"), ("390", "-240"), ("+3e1", "1.2e2"), (" \t30deg ", "120deg \r\n") })
        {
            using var input = Source("arc", "draw:start-angle=\"" + start + "\" draw:end-angle=\"" + end + "\"");
            using var output = await SpreadsheetFormulaTests.Convert(input);
            if (baseline is null) { baseline = output.ToArray(); } else { Assert.Equal(baseline, output.ToArray()); }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ArcStorageAndDeferredGeometryRefundEveryAdmission(bool cancel)
    {
        using var input = Source("cut", "draw:start-angle=\"30\" draw:end-angle=\"120\"");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    private static MemoryStream Source(string kind, string angles) => SpreadsheetShapeConversionTests.Source(
        "<draw:ellipse draw:style-name=\"G\" draw:kind=\"" + kind + "\" " + angles + " svg:width=\"2cm\" svg:height=\"1cm\"><text:p>Label</text:p></draw:ellipse>", "", false);
}

public sealed class PartialEllipseIntentTests(PartialEllipseFixture fixture) : IClassFixture<PartialEllipseFixture>
{
    [Theory]
    [InlineData("angle")]
    [InlineData("frozen")]
    [InlineData("closure")]
    [InlineData("sector")]
    [InlineData("fill")]
    [InlineData("viewport")]
    [InlineData("radius")]
    [InlineData("repeated")]
    [InlineData("live-binding")]
    public Task SchemaValidContourMutationsCannotHideBehindLabelsAndCells(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var a = SpreadsheetImageTests.A; var x = SpreadsheetImageTests.D;
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            var name = mutation switch { "closure" => "A04", "sector" => "A07", "radius" => "A10", "repeated" => "Repeated sector", _ => "A01" };
            var matches = document.Descendants(x + "sp").Where(shape => (string?)shape.Descendants(x + "cNvPr").Single().Attribute("name") == name).ToArray();
            var shape = mutation == "repeated" ? matches[^1] : Assert.Single(matches);
            var geometry = shape.Descendants(a + "custGeom").Single(); var active = geometry.Element(a + "pathLst")?.Elements(a + "path").First() ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "angle": case "repeated": geometry.Element(a + "avLst")?.Elements(a + "gd").First().SetAttributeValue("fmla", "val 0"); break;
                case "frozen": geometry.Descendants(a + "gd").Single(g => (string?)g.Attribute("name") == "OdsOoxArc1Raw").SetAttributeValue("fmla", "val 14400000"); break;
                case "closure": active.Element(a + "close")?.Remove(); break;
                case "sector": active.Element(a + "moveTo")?.Element(a + "pt")?.SetAttributeValue("x", "0"); break;
                case "fill": active.SetAttributeValue("fill", "norm"); break;
                case "viewport": geometry.Element(a + "pathLst")?.Elements(a + "path").Last().Remove(); break;
                case "radius": active.Element(a + "arcTo")?.SetAttributeValue("wR", "hd2"); break;
                case "live-binding": geometry.Element(a + "avLst")?.Elements(a + "gd").First().SetAttributeValue("fmla", "val 0"); break;
            }
            if (mutation == "live-binding")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/live.xml", "drawing", document); }
            else { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "geometry"));
    });

    [Fact]
    public Task CoherentGuideRenamingKeepsTheContourAndEveryBinding() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var a = SpreadsheetImageTests.A;
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            foreach (var attribute in document.Descendants().Attributes().Where(attribute => attribute.Value.Contains("OdsOox", StringComparison.Ordinal)))
            { attribute.Value = attribute.Value.Replace("OdsOox", "Equivalent", StringComparison.Ordinal); }
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "geometry"));
    });
}

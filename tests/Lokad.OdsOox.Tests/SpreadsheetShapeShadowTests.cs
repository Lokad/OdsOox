using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ShapeShadowFixture() : SemanticFeatureFixture("shape-shadow.ods.xml", "features/shape-shadow-expectations.json", ["geometry", "geometry-later", "content", "content-later"]);

public sealed class ShapeShadowIntentTests(ShapeShadowFixture fixture) : IClassFixture<ShapeShadowFixture>
{
    private static readonly XNamespace X = SpreadsheetImageTests.D;
    private static readonly XNamespace A = SpreadsheetImageTests.A;

    [Theory]
    [InlineData("distance")] [InlineData("direction")] [InlineData("color")] [InlineData("opacity")]
    [InlineData("blur")] [InlineData("scale")] [InlineData("rotation")] [InlineData("hidden")]
    [InlineData("restored")] [InlineData("live-drawing")] [InlineData("later")] [InlineData("default-opacity")]
    public Task SchemaValidShadowChangesLeaveGeometryLabelsAndCellsIntact(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        var later = mutation == "later"; var intent = later ? "geometry-later" : "geometry";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = later ? "xl/drawings/drawing2.xml" : "xl/drawings/drawing1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var name = mutation switch { "hidden" => "Hidden", "restored" => "Restored", "later" => "LaterInherited", _ => "Opaque" };
            var props = xml.Descendants(X + "sp").Single(s => (string?)s.Element(X + "nvSpPr")?.Element(X + "cNvPr")?.Attribute("name") == name).Element(X + "spPr") ?? throw new InvalidDataException();
            var effect = props.Element(A + "effectLst")?.Element(A + "outerShdw");
            if (mutation == "hidden") { props.Add(new XElement(A + "effectLst", new XElement(xml.Descendants(A + "outerShdw").First()))); }
            else if (mutation == "restored") { effect?.Parent?.Remove(); }
            else
            {
                Assert.NotNull(effect);
                switch (mutation)
                {
                    case "distance": case "live-drawing": effect.SetAttributeValue("dist", "0"); break;
                    case "direction": effect.SetAttributeValue("dir", "0"); break;
                    case "color": effect.Element(A + "srgbClr")?.SetAttributeValue("val", "112233"); break;
                    case "opacity": case "later": effect.Descendants(A + "alpha").Single().SetAttributeValue("val", "100000"); break;
                    case "default-opacity": effect.Descendants(A + "alpha").Single().Remove(); break;
                    case "blur": effect.SetAttributeValue("blurRad", "12700"); break;
                    case "scale": effect.SetAttributeValue("sx", "110000"); break;
                    case "rotation": effect.SetAttributeValue("rotWithShape", "1"); break;
                }
            }
            if (mutation == "live-drawing") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/live.xml", "drawing", xml); }
            else { Write(zip, part, xml); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "content-later"));
        Assert.Empty(SpreadsheetShapes.Check(path, WithoutShadows(expected, intent))); Assert.NotEmpty(ContentExpectations.Check(path, expected, intent));
        if (later) { Assert.Empty(ContentExpectations.Check(path, expected, "geometry")); }
    });

    [Fact]
    public Task EquivalentNativeDefaultsKeepTheSameShadowMeaning() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            foreach (var shadow in xml.Descendants(A + "outerShdw"))
            {
                shadow.SetAttributeValue("rotWithShape", "false"); shadow.Attribute("blurRad")?.Remove();
                shadow.SetAttributeValue("sx", "100000"); shadow.SetAttributeValue("sy", "100000"); shadow.SetAttributeValue("kx", "0"); shadow.SetAttributeValue("ky", "0"); shadow.SetAttributeValue("algn", "ctr");
            }
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/equivalent.xml", "drawing", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry")); Assert.Empty(ContentExpectations.Check(path, expected, "geometry-later"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "content-later"));
    });

    [Fact]
    public Task CellMutationFailsOnlyItsIndependentContentIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            xml.Descendants(SpreadsheetPrintTests.S + "c").Single(c => (string?)c.Attribute("r") == "B1").Element(SpreadsheetPrintTests.S + "v")?.SetValue("43"); Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry")); Assert.Empty(ContentExpectations.Check(path, expected, "geometry-later"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "content-later"));
    });

    [Fact]
    public Task UnqualifiedEffectStyleBindingsCannotBeTreatedAsNoShadow() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var shape = xml.Descendants(X + "sp").Single(s => (string?)s.Element(X + "nvSpPr")?.Element(X + "cNvPr")?.Attribute("name") == "Hidden");
            (shape.Element(X + "spPr") ?? throw new InvalidDataException()).AddAfterSelf(new XElement(X + "style", new[] { "lnRef", "fillRef", "effectRef", "fontRef" }.Select(n => new XElement(A + n,
                new XAttribute("idx", n == "fontRef" ? "minor" : n == "effectRef" ? "1" : "0"), new XElement(A + "schemeClr", new XAttribute("val", "accent1"))))));
            Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(SpreadsheetShapes.Check(path, WithoutShadows(expected, "geometry"))); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Contains("A shape shadow depends on an unqualified live effect-style binding.", ContentExpectations.Check(path, expected, "geometry"));
    });

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsStyleAndDrawingStorage()
    {
        var source = await FeatureFixtureSource.CreateAsync("shape-shadow.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static JsonElement WithoutShadows(string path, string intent)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path)); var geometry = doc.RootElement.GetProperty("spreadsheets").GetProperty(intent);
        return JsonSerializer.SerializeToElement(new { sheet = geometry.GetProperty("sheet").GetString(), shapes = geometry.GetProperty("shapes").EnumerateArray()
            .Select(s => s.EnumerateObject().Where(p => p.Name != "shadow").ToDictionary(p => p.Name, p => p.Value.Clone())).ToArray() });
    }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

public sealed class ShapeShadowConversionTests
{
    private const string Properties = "draw:shadow=\"visible\" draw:shadow-color=\"#204060\" draw:shadow-offset-x=\"3pt\" draw:shadow-offset-y=\"4pt\"";
    private static string Style(string attributes) => "<style:style xmlns:draw=\"" + SpreadsheetImageTests.Draw + "\" style:name=\"Shadow\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:graphic-properties " + attributes + "/></style:style>";
    private static MemoryStream Input(string attributes) => SpreadsheetShapeConversionTests.Source(SpreadsheetShapeConversionTests.Rectangle("Keep").Replace("style-name=\"G\"", "style-name=\"Shadow\"", StringComparison.Ordinal), Style(attributes), false);

    [Theory]
    [InlineData("shadow", "")] [InlineData("shadow", "true")] [InlineData("shadow", "none")]
    [InlineData("shadow-offset-x", "oopspt")] [InlineData("shadow-offset-y", "NaNcm")] [InlineData("shadow-offset-x", "1e3cm")]
    [InlineData("shadow-opacity", "-1%")] [InlineData("shadow-opacity", "100.001%")] [InlineData("shadow-opacity", "bad")] [InlineData("shadow-opacity", "10")]
    [InlineData("shadow-color", "blue")] [InlineData("shadow-color", "#12345")]
    public async Task MalformedKnownValuesFailUnderBothPolicies(string property, string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Input("draw:" + property + "=\"" + value + "\""); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("draw:shadow-opacity=\"0.0001%\"")]
    [InlineData("draw:shadow=\"visible\" draw:shadow-color=\"#204060\" draw:shadow-offset-x=\"1600000000pt\" draw:shadow-offset-y=\"1600000000pt\"")]
    public async Task NativeOpacityAndRadialBoundsFailWithoutClamping(string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Input(attributes); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("draw:shadow-color=\"#204060\"")]
    [InlineData("draw:shadow-offset-x=\"3pt\"")]
    [InlineData("draw:shadow-offset-y=\"4pt\"")]
    public async Task MissingVisibleParametersRequireDiagnosedShadowOmission(string omitted)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Input(Properties.Replace(omitted, "", StringComparison.Ordinal)); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            { var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); }
            else
            {
                await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); Assert.Empty(drawing.Descendants(SpreadsheetImageTests.A + "outerShdw")); Assert.Contains("Keep", drawing.Root?.Value ?? "", StringComparison.Ordinal);
            }
            Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("rect")] [InlineData("ellipse")] [InlineData("line")] [InlineData("polygon")] [InlineData("polyline")] [InlineData("path")]
    public async Task RepeatedCellAnchorsShareTheShadowPolicyAcrossPrimitiveKinds(string kind)
    {
        var coordinates = kind == "line" ? "svg:x1=\"0cm\" svg:y1=\"0cm\" svg:x2=\"2cm\" svg:y2=\"2cm\"" : "svg:width=\"2cm\" svg:height=\"2cm\"";
        if (kind is "polygon" or "polyline" or "path") { coordinates += " svg:viewBox=\"0 0 100 100\" " + (kind == "path" ? "svg:d=\"M0 0 C0 100 100 0 100 100\"" : "draw:points=\"0,0 100,100 100,0\""); }
        var element = "<draw:" + kind + " draw:style-name=\"Shadow\" " + coordinates + "/>";
        using var input = SpreadsheetShapeConversionTests.Source(element, Style(Properties), true); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); Assert.Equal(4, xml.Root?.Elements(SpreadsheetImageTests.D + "oneCellAnchor").Count()); Assert.Equal(4, xml.Descendants(SpreadsheetImageTests.A + "outerShdw").Count());
    }

    [Theory]
    [InlineData("visible")] [InlineData("hidden")]
    public async Task XmlWhitespaceDoesNotChangeTheShadowSelector(string visibility)
    {
        var attributes = Properties.Replace("visible", visibility, StringComparison.Ordinal);
        using var a = Input(attributes); using var b = Input(attributes.Replace("=\"" + visibility + "\"", "=\" &#x9;" + visibility + "&#xA; \"", StringComparison.Ordinal));
        using var first = await SpreadsheetFormulaTests.Convert(a); using var second = await SpreadsheetFormulaTests.Convert(b); Assert.Equal(first.ToArray(), second.ToArray());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ImageAndNoteShadowRolesRemainIndependent(bool note)
    {
        var definition = Style(Properties).Replace(" style:parent-style-name=\"G\"", "", StringComparison.Ordinal);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = note
                ? SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + definition + "</office:automatic-styles>", "<table:table table:name=\"Notes\"><table:table-row><table:table-cell><office:annotation xmlns:draw=\"" + SpreadsheetImageTests.Draw + "\" draw:style-name=\"Shadow\"><text:p>Keep note</text:p></office:annotation></table:table-cell></table:table-row></table:table>")
                : SpreadsheetImageTests.Source(SpreadsheetImageTests.Table("<table:shapes>" + SpreadsheetImageTests.Frame("draw:style-name=\"Shadow\" svg:width=\"2cm\" svg:height=\"2cm\"") + "</table:shapes><table:table-column/><table:table-row/>"), definition, TextDocumentImageTests.Png, "image/png");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (note && policy == UnsupportedContentHandling.Strict)
            { var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None)); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); }
            else
            {
                await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                if (note) { Assert.Contains("Keep note", SpreadsheetConversionTests.ReadXml(zip, "xl/comments1.xml").Root?.Value ?? "", StringComparison.Ordinal); }
                else { using var stream = zip.GetEntry("xl/media/image0.png")?.Open() ?? throw new InvalidDataException(); using var bytes = new MemoryStream(); await stream.CopyToAsync(bytes); Assert.Equal(TextDocumentImageTests.Png, bytes.ToArray()); }
            }
            if (note) { Assert.Contains(sink.Diagnostics, d => d.Message.Contains("shadow", StringComparison.OrdinalIgnoreCase)); }
            else { Assert.Empty(sink.Diagnostics); }
            Assert.Equal(0, budget.Current);
        }
    }
}

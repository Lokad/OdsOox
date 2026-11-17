using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PolygonPathFixture() : SemanticFeatureFixture("polygon-paths.ods.xml", "features/polygon-paths-expectations.json", ["geometry", "content"]);

public sealed class SpreadsheetPathIntentTests(PolygonPathFixture fixture) : IClassFixture<PolygonPathFixture>
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;

    [Theory]
    [InlineData("vertex")] [InlineData("viewport")] [InlineData("axis")]
    [InlineData("open")] [InlineData("closed")] [InlineData("discontinuity")]
    [InlineData("fill-override")] [InlineData("stroke-override")] [InlineData("polyline-fill")]
    [InlineData("cap")] [InlineData("join")] [InlineData("miter-limit")]
    [InlineData("label")] [InlineData("live-path")]
    public Task SchemaValidPathChangesFailGeometryIndependentlyOfStoredCells(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml";
            var doc = SpreadsheetConversionTests.ReadXml(zip, part); var paths = doc.Descendants(A + "path").ToArray();
            var first = paths[0]; var points = first.Descendants(A + "pt").ToArray();
            switch (mutation)
            {
                case "vertex": case "live-path": points[0].SetAttributeValue("x", "1"); break;
                case "viewport": first.SetAttributeValue("w", "101"); break;
                case "axis": points[1].SetAttributeValue("x", "0"); break;
                case "open": first.Element(A + "close")?.Remove(); break;
                case "closed": paths[1].Add(new XElement(A + "close")); break;
                case "discontinuity": first.Elements(A + "lnTo").First().Name = A + "moveTo"; break;
                case "fill-override": first.SetAttributeValue("fill", "none"); break;
                case "stroke-override": first.SetAttributeValue("stroke", "0"); break;
                case "polyline-fill": paths[3].Attribute("fill")?.Remove(); break;
                case "cap": doc.Descendants(A + "ln").ElementAt(1).SetAttributeValue("cap", "flat"); break;
                case "join": doc.Descendants(A + "bevel").Single().Name = A + "round"; break;
                case "miter-limit": doc.Descendants(A + "miter").First().SetAttributeValue("lim", "800000"); break;
                case "label": doc.Descendants(A + "t").Single().Value = "Changed"; break;
            }
            if (mutation == "live-path")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/live-paths.xml", "drawing", doc); }
            else { Write(zip, part, doc); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "geometry"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentScalableCoordinateSystemsRetainOriginalGeometry() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            foreach (var native in doc.Descendants(A + "path"))
            {
                foreach (var value in native.Attributes().Where(a => a.Name.LocalName is "w" or "h")
                    .Concat(native.Descendants(A + "pt").Attributes()))
                { value.Value = (long.Parse(value.Value, CultureInfo.InvariantCulture) * 3).ToString(CultureInfo.InvariantCulture); }
            }
            Write(zip, "xl/drawings/drawing1.xml", doc);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry"));
    });

    [Fact]
    public Task AnEmptyNativeTextPlaceholderRetainsAnUnlabelledPath() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            doc.Descendants(SpreadsheetImageTests.D + "sp").First().Add(new XElement(SpreadsheetImageTests.D + "txBody",
                new XElement(A + "bodyPr"), new XElement(A + "lstStyle"), new XElement(A + "p", new XElement(A + "endParaRPr", new XAttribute("lang", "en-US")))));
            Write(zip, part, doc);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task OriginalCellValuesRemainIndependentOfVectorGeometry() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            doc.Descendants(SpreadsheetPrintTests.S + "c").Single(c => (string?)c.Attribute("r") == "B1").Element(SpreadsheetPrintTests.S + "v")?.SetValue("42");
            Write(zip, "xl/worksheets/sheet1.xml", doc);
        }
        Assert.Empty(ContentExpectations.Check(path, expected, "geometry")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsRetainedVertexStorage()
    {
        var (input, _) = await FeatureFixtureSource.CreateAsync("polygon-paths.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task PendingDrawingWritesRetainVerticesUntilCancellationCompletes()
    {
        var (source, expected) = await FeatureFixtureSource.CreateAsync("polygon-paths.ods.xml");
        using var input = new MemoryStream(source, false); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "xl/drawings/drawing1.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var operation = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0);
            cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current);
        }
        finally { output.Release.TrySetResult(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current);
        input.Position = 0; using var replay = new MemoryStream();
        await SpreadsheetConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(expected, replay.ToArray()); Assert.Equal(0, budget.Current);
    }

    private static void Write(ZipArchive zip, string part, XDocument doc)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream); }
}

public sealed class SpreadsheetPathConversionTests
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private static string Shape(string points, string box, string extra)
        => "<draw:polygon draw:style-name=\"G\" draw:points=\"" + points + "\" svg:viewBox=\"" + box + "\" svg:width=\"2cm\" svg:height=\"1cm\" " + extra + "/>";

    [Fact]
    public async Task IntegerSpellingsAndWhitespaceProduceIdenticalGeometryBytes()
    {
        using var first = SpreadsheetShapeConversionTests.Source(Shape("-10,-20 90,-20 -10,60", "-10 -20 100 80", ""), "", false);
        using var second = SpreadsheetShapeConversionTests.Source(Shape(" -0010,-0020&#x9;+0090,-020 -010,+060 ", " -0010&#xA;-0020 +0100 00080 ", ""), "", false);
        using var left = await SpreadsheetFormulaTests.Convert(first); using var right = await SpreadsheetFormulaTests.Convert(second);
        Assert.Equal(left.ToArray(), right.ToArray());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RepeatedCellParagraphsShareVerticesAndKeepTheirOwnAnchors(bool resize)
    {
        var endpoint = resize ? "table:end-cell-address=\"Shapes.$C$3\" table:end-x=\"0.1cm\" table:end-y=\"0.2cm\"" : "";
        using var input = SpreadsheetShapeConversionTests.Source(Shape("0,0 100,0 0,100", "0 0 100 100", endpoint), "", true);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var paths = drawing.Descendants(A + "path").ToArray(); Assert.Equal(4, paths.Length);
        Assert.All(paths, p => { Assert.Equal("100", (string?)p.Attribute("w")); Assert.Equal(3, p.Descendants(A + "pt").Count()); Assert.NotNull(p.Element(A + "close")); });
        XNamespace x = SpreadsheetImageTests.D;
        Assert.Equal(new[] { "0,0", "1,0", "0,1", "1,1" }, drawing.Descendants(x + "from").Select(p => p.Element(x + "col")?.Value + "," + p.Element(x + "row")?.Value));
        Assert.All(SpreadsheetFormulaTests.Cells(zip), c => Assert.Equal("left right", c.Descendants(SpreadsheetPrintTests.S + "t").Single().Value));
    }

    [Fact]
    public async Task ThousandsOfVerticesRemainActualGeometryWithoutAPointQuota()
    {
        var points = string.Join(' ', Enumerable.Range(0, 4097).Select(i => (i % 101).ToString(CultureInfo.InvariantCulture) + "," + (i % 97).ToString(CultureInfo.InvariantCulture)));
        using var input = SpreadsheetShapeConversionTests.Source(Shape(points, "0 0 100 100", ""), "", false);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(4097, SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(A + "pt").Count());
    }

    [Theory]
    [InlineData("", "0 0 100 100")] [InlineData("1 2", "0 0 100 100")]
    [InlineData("1,2 3", "0 0 100 100")] [InlineData("1.0,2", "0 0 100 100")]
    [InlineData("1,NaN", "0 0 100 100")] [InlineData("1,2,3", "0 0 100 100")]
    [InlineData("1,2", "0 0 100")] [InlineData("1,2", "0 0 100 100 0")]
    [InlineData("1,2", "0 0 -1 100")] [InlineData("1,2", "0 0 100 -1")]
    [InlineData("1,2", "0 0 1e2 100")] [InlineData("broken", "0 0 0 100")]
    public async Task MalformedKnownCoordinatesFailUnderBothPolicies(string points, string box)
        => await Failure(points, box, ConversionFailure.InvalidInput);

    [Theory]
    [InlineData("9223372036854775808,0", "0 0 100 100")]
    [InlineData("0,0", "0 0 27273042316901 100")]
    [InlineData("0,0", "-9223372036854775808 0 100 100")]
    public async Task NativeCoordinateBoundsFailWithoutClamping(string points, string box)
        => await Failure(points, box, ConversionFailure.UnsupportedInput);

    [Fact]
    public async Task ZeroSizeViewportNeedsExplicitLossPermissionBeforeOmission()
    {
        using var input = SpreadsheetShapeConversionTests.Source(Shape("0,0 100,0 0,100", "0 0 0 100", ""), "", false);
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        input.Position = 0; using var lossy = new MemoryStream(); sink = new();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read, true); Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("xl/drawings/", StringComparison.Ordinal));
        await SpreadsheetFormulaTests.Validate(lossy);
    }

    [Theory]
    [InlineData("round", "butt", "flat")]
    [InlineData("bevel", "square", "sq")]
    [InlineData("miter", "round", "rnd")]
    public async Task StrokeJoinsAndCapsUseTheSharedInheritedShapePaint(string join, string cap, string nativeCap)
    {
        const string draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        var styles = "<office:styles xmlns:draw=\"" + draw + "\"><style:style style:name=\"Parent\" style:family=\"graphic\"><style:graphic-properties draw:fill=\"none\" draw:stroke=\"none\" draw:stroke-linejoin=\"" + join + "\" svg:stroke-linecap=\"" + cap + "\"/></style:style></office:styles>";
        var automatic = "<office:automatic-styles><style:style style:name=\"Child\" style:family=\"graphic\" style:parent-style-name=\"Parent\"/></office:automatic-styles>";
        var shape = Shape("0,0 100,0 0,100", "0 0 100 100", "").Replace("style-name=\"G\"", "style-name=\"Child\"", StringComparison.Ordinal);
        using var input = SpreadsheetStyleTests.Package(styles, automatic, "<table:table xmlns:draw=\"" + draw + "\" table:name=\"Shapes\"><table:shapes>" + shape + "</table:shapes><table:table-column/><table:table-row/></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var line = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(A + "ln").Single();
        Assert.Equal(nativeCap, (string?)line.Attribute("cap")); Assert.NotNull(line.Element(A + join));
    }

    [Theory]
    [InlineData("draw:stroke-linejoin=\"unknown\"")]
    [InlineData("svg:stroke-linecap=\"unknown\"")]
    public async Task MalformedPaintEnumsFailEvenInUnusedStyles(string property)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            var style = "<style:style style:name=\"Unused\" style:family=\"graphic\"><style:graphic-properties " + property + "/></style:style>";
            using var input = SpreadsheetShapeConversionTests.Source(Shape("0,0 100,0 0,100", "0 0 100 100", ""), style, false);
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("middle")] [InlineData("none")]
    public async Task UnqualifiedJoinPoliciesRetainTheirLossDiagnostic(string join)
    {
        var style = "<style:style style:name=\"Child\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:graphic-properties draw:stroke-linejoin=\"" + join + "\"/></style:style>";
        using var input = SpreadsheetShapeConversionTests.Source(Shape("0,0 100,0 0,100", "0 0 100 100", "").Replace("style-name=\"G\"", "style-name=\"Child\"", StringComparison.Ordinal), style, false);
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("stroke-linejoin", Assert.Single(sink.Diagnostics).Message); Assert.Equal(0, budget.Current);
        input.Position = 0; using var strict = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, strict, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
    }

    private static async Task Failure(string points, string box, ConversionFailure expected)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetShapeConversionTests.Source(Shape(points, box, ""), "", false); using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(expected, error.Failure); Assert.Equal(0, budget.Current);
        }
    }
}

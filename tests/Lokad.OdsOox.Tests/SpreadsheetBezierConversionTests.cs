using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetBezierConversionTests(BezierIntentFixture fixture) : IClassFixture<BezierIntentFixture>
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private static string Shape(string data, string box, string extra)
        => "<draw:path draw:style-name=\"G\" svg:viewBox=\"" + box + "\" svg:d=\"" + data + "\" svg:width=\"2cm\" svg:height=\"1cm\" " + extra + "/>";
    private static MemoryStream Source(string data, string box) => SpreadsheetShapeConversionTests.Source(Shape(data, box, ""), "", false);

    [Theory]
    [InlineData("M0 0 L10 20 L30 40", "m0,0 10,20 20,20")]
    [InlineData("M0 0 L10 0 L10 20 L0 20", "M0 0H10V20h-10")]
    [InlineData("M10 10 C20 20 30 30 40 10 C50 -10 60 0 70 10", "m10 10c10 10 20 20 30 0s20 -10 30 0")]
    [InlineData("M0 0 Q10 20 20 0 Q30 -20 40 0", "m0 0q10 20 20 0t20 0")]
    [InlineData("M0 0 C0 0 10 20 30 40 L10 10 C10 10 20 20 30 30", "M0 0C0 0 10 20 30 40L10 10S20 20 30 30")]
    [InlineData("M0 0 Q5 10 10 0 L20 10 Q20 10 30 20", "M0 0Q5 10 10 0L20 10T30 20")]
    [InlineData("M10 10 L20 20 Z M10 10 L30 40", "M10 10L20 20zl20 30")]
    [InlineData("M0 0 L10 20 Z", "M0,0 10,20zZ")]
    [InlineData("M0.5 0.25 L1.5 2.75", "m.5.25 1e0,2.50")]
    [InlineData("M0 0 L1 1", "M0e999999999999999999999 0L1.000e+000 1000e-3")]
    public async Task EquivalentSvgGrammarProducesIdenticalCompleteNativeBytes(string canonical, string equivalent)
    {
        using var first = Source(canonical, "0 0 100 100"); using var second = Source(equivalent, "0 0 100 100");
        using var left = await SpreadsheetFormulaTests.Convert(first); using var right = await SpreadsheetFormulaTests.Convert(second);
        Assert.Equal(left.ToArray(), right.ToArray()); await SpreadsheetFormulaTests.Validate(left);
    }

    [Fact]
    public async Task LargeOriginsAreSubtractedWithoutLosingDecimalCoordinates()
    {
        using var first = Source("M0.5 0.25 L1.5 2.75", "0 0 100 100");
        using var second = Source("M9223372036854775807.5,-9223372036854775807.75 L9223372036854775808.5,-9223372036854775805.25", "9223372036854775807 -9223372036854775808 100 100");
        using var left = await SpreadsheetFormulaTests.Convert(first); using var right = await SpreadsheetFormulaTests.Convert(second);
        Assert.Equal(left.ToArray(), right.ToArray()); await SpreadsheetFormulaTests.Validate(right);
    }

    [Theory]
    [InlineData(".0000000005", "2000000000")]
    [InlineData(".000000000931322574615478515625", "1073741824")]
    public async Task ExactReducedFractionsRetainTheSmallestNativeCoordinate(string coordinate, string denominator)
    {
        using var input = Source("M0 0L" + coordinate + " 0", "0 0 1 1"); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var path = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(A + "path").Single();
        Assert.Equal(denominator, (string?)path.Attribute("w")); Assert.Equal(denominator, (string?)path.Attribute("h"));
        Assert.Equal("1", (string?)path.Element(A + "lnTo")?.Element(A + "pt")?.Attribute("x"));
    }

    [Fact]
    public async Task AMinimalLatticeKeepsAWideViewportAndHalfUnitWithoutRounding()
    {
        using var input = Source("M0 0L.5 0", "0 0 1000000000 1000000000"); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var path = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(A + "path").Single();
        Assert.Equal("2000000000", (string?)path.Attribute("w")); Assert.Equal("1", (string?)path.Element(A + "lnTo")?.Element(A + "pt")?.Attribute("x"));
    }

    [Theory]
    [InlineData("path")] [InlineData("polygon")]
    public async Task OversizedIntegerViewportsUseAnEquivalentNativeCoordinateSystem(string element)
    {
        var shape = element == "path" ? Shape("M0 0L10000000000 10000000000", "0 0 10000000000 10000000000", "")
            : "<draw:polygon draw:style-name=\"G\" svg:viewBox=\"0 0 10000000000 10000000000\" draw:points=\"0,0 10000000000,10000000000\" svg:width=\"2cm\" svg:height=\"1cm\"/>";
        using var input = SpreadsheetShapeConversionTests.Source(shape, "", false); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var path = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(A + "path").Single();
        Assert.Equal("1", (string?)path.Attribute("w")); Assert.Equal("1", (string?)path.Attribute("h"));
        Assert.Equal("1", (string?)path.Element(A + "lnTo")?.Element(A + "pt")?.Attribute("x"));
    }

    [Theory]
    [InlineData("M")] [InlineData("M0")] [InlineData("M,0 0")] [InlineData("M0,,0")]
    [InlineData("M0 0,")] [InlineData("M0 0L")] [InlineData("M0 0C1 2 3 4")]
    [InlineData("M0 0Q1 2 3")] [InlineData("M0 0S1 2 3")] [InlineData("M0 0T1")]
    [InlineData("L0 0")] [InlineData("Z")] [InlineData("M0 0Z1 2")]
    [InlineData("M. 0")] [InlineData("MNaN 0")] [InlineData("M0e 0")]
    [InlineData("M0e+ 0")] [InlineData("M0 0X1 2")] [InlineData("M0 0L1e0e0 1")]
    [InlineData("M0 0L- 0")] [InlineData("M0 0H")]
    public Task MalformedKnownPathDataFailsUnderBothPolicies(string data) => Failure(data, "0 0 100 100", ConversionFailure.InvalidInput);

    [Theory]
    [InlineData("M0 0L27273042316901 0", "0 0 100 100")]
    [InlineData("M0 0L-27273042329601 0", "0 0 100 100")]
    [InlineData("M0 0L1e-14 0", "0 0 1 1")]
    [InlineData("M0 0L.00000000000005 0", "0 0 1 1")]
    [InlineData("M0 0L.0000000004656612873077392578125 0", "0 0 1 1")]
    [InlineData("M0 0L1e10000000 0", "0 0 1 1")]
    [InlineData("M0 0L1e-10000000 0", "0 0 1 1")]
    [InlineData("M0 0L.5 0", "0 0 27273042316900 1")]
    [InlineData("M.00000000000005684341886080801486968994140625 0L0 .0000000000000524288", "0 0 1 1")]
    public Task UnrepresentableCoordinatesFailWithoutRoundingOrFuelCounters(string data, string box) => Failure(data, box, ConversionFailure.UnsupportedInput);

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CellParagraphCurvesShareCommandsAndRetainDistinctRepeatedAnchors(bool resize)
    {
        var endpoint = resize ? "table:end-cell-address=\"Shapes.$C$3\" table:end-x=\"0.1cm\" table:end-y=\"0.2cm\"" : "";
        using var input = SpreadsheetShapeConversionTests.Source(Shape("M0 0Q50 100 100 0ZL20 20", "0 0 100 100", endpoint), "", true);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var paths = drawing.Descendants(A + "path").ToArray(); Assert.Equal(4, paths.Length);
        Assert.All(paths, path => Assert.Equal(new[] { "moveTo", "quadBezTo", "close", "moveTo", "lnTo" }, path.Elements().Select(e => e.Name.LocalName)));
        Assert.Equal(4, drawing.Descendants(SpreadsheetImageTests.D + "cNvPr").Select(e => (string?)e.Attribute("id")).Distinct().Count());
        Assert.Equal(new[] { "0,0", "1,0", "0,1", "1,1" }, drawing.Descendants(SpreadsheetImageTests.D + "from").Select(p => p.Element(SpreadsheetImageTests.D + "col")?.Value + "," + p.Element(SpreadsheetImageTests.D + "row")?.Value));
        Assert.All(SpreadsheetFormulaTests.Cells(zip), c => Assert.Equal("left right", c.Descendants(SpreadsheetPrintTests.S + "t").Single().Value));
    }

    [Fact]
    public async Task AnOpenCurveKeepsItsDormantFillWithoutInventingAClosingEdge()
    {
        const string automatic = "<style:style style:name=\"Paint\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:graphic-properties draw:fill=\"solid\" draw:fill-color=\"#44cc88\"/></style:style>";
        using var input = SpreadsheetShapeConversionTests.Source(Shape("M0 0Q50 100 100 0", "0 0 100 100", "").Replace("style-name=\"G\"", "style-name=\"Paint\"", StringComparison.Ordinal), automatic, false);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var properties = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(SpreadsheetImageTests.D + "spPr").Single();
        Assert.Equal("none", (string?)properties.Descendants(A + "path").Single().Attribute("fill"));
        Assert.Equal("44CC88", (string?)properties.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val")); Assert.Empty(properties.Descendants(A + "close"));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ClosedCompoundBoundariesShareOneNativeFillRegion(bool reverseInner)
    {
        var inner = reverseInner ? "M25 25L25 75L75 75L75 25Z" : "M25 25L75 25L75 75L25 75Z";
        const string automatic = "<style:style style:name=\"Paint\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:graphic-properties draw:fill=\"solid\" draw:fill-color=\"#44cc88\"/></style:style>";
        using var input = SpreadsheetShapeConversionTests.Source(Shape("M0 0L100 0L100 100L0 100Z" + inner, "0 0 100 100", "").Replace("style-name=\"G\"", "style-name=\"Paint\"", StringComparison.Ordinal), automatic, false);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var path = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(A + "path").Single();
        Assert.Null(path.Attribute("fill")); Assert.Equal(2, path.Elements(A + "close").Count()); Assert.Equal(2, path.Elements(A + "moveTo").Count()); Assert.Equal(8, path.Descendants(A + "pt").Count());
    }

    [Theory]
    [InlineData("arc")] [InlineData("mixed-fill")] [InlineData("empty")]
    public async Task UnqualifiedContoursRequireWholeShapeOmissionPermission(string kind)
    {
        var data = kind switch { "arc" => "M0 0L20 0A10 10 0 0 1 30 20", "mixed-fill" => "M0 0L10 0ZM20 20L30 30", _ => "" };
        var automatic = kind == "mixed-fill" ? "<style:style style:name=\"Paint\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:graphic-properties draw:fill=\"solid\" draw:fill-color=\"#44cc88\"/></style:style>" : "";
        var shape = Shape(data, "0 0 100 100", ""); if (kind == "mixed-fill") { shape = shape.Replace("style-name=\"G\"", "style-name=\"Paint\"", StringComparison.Ordinal); }
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetShapeConversionTests.Source(shape, automatic, true); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink(); var operation = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict) { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => operation)).Failure); }
            else
            {
                await operation; Assert.Single(sink.Diagnostics); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("xl/drawings/", StringComparison.Ordinal));
                Assert.All(SpreadsheetFormulaTests.Cells(zip), c => Assert.Equal("left right", c.Descendants(SpreadsheetPrintTests.S + "t").Single().Value));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public Task EveryAdmissionAndCancellationRefundsCurveCommandsAndAllowsReplay()
        => ConversionAdmissionAssertions.SweepAsync(fixture.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);

    private static async Task Failure(string data, string box, ConversionFailure expected)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(data, box); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(expected, error.Failure); Assert.Equal(0, budget.Current);
        }
    }
}

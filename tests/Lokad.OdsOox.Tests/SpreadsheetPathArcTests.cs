using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPathArcTests
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private const string ArcWarning = "Elliptical path arcs have no qualified native mapping; the whole shape is omitted.";
    private const string Paint = """
        <style:style style:name="Paint" style:family="graphic" style:parent-style-name="G">
          <style:graphic-properties draw:fill="solid" draw:fill-color="#44cc88"/>
        </style:style>
        """;

    [Theory]
    [InlineData("M100 40 A50 40 0 0 1 0 40 50 40 0 0 1 100 40 Z", "0 0 100 80", true, "100,80",
        "moveTo,arcTo,arcTo,close", "50,40,0,10800000", "50,40,10800000,10800000", "100,40")]
    [InlineData("M0 50 A50 30 0 0 0 100 50 a40 20 0 0 1 40 20 l0 10", "0 50 140 30", false, "140,30",
        "moveTo,arcTo,arcTo,lnTo", "50,30,10800000,-10800000", "40,20,16200000,5400000", "0,0;140,30")]
    [InlineData("M100 0 A100 50 0 0 1 0 50 L0 80 a30.5 20.25 0 0 0 30.5 20.25 L110 101", "0 0 110 101", false, "440,404",
        "moveTo,arcTo,lnTo,arcTo,lnTo", "400,200,0,5400000", "122,81,10800000,-5400000", "400,0;0,320;440,404")]
    public async Task CardinalArcsShareOneTightContourInSourceOrder(string data, string box, bool closed, string viewport,
        string commands, string firstArc, string secondArc, string points)
    {
        using var source = Source(data, box, "", closed, false);
        using var result = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(result);
        using var zip = new ZipArchive(result, ZipArchiveMode.Read, true);
        var path = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(A + "path"));
        Assert.Equal(viewport, Attributes(path, "w", "h"));
        Assert.Equal(closed ? null : "none", (string?)path.Attribute("fill"));
        Assert.Equal(commands.Split(','), path.Elements().Select(element => element.Name.LocalName));
        Assert.Equal(new[] { firstArc, secondArc }, path.Elements(A + "arcTo").Select(arc => Attributes(arc, "wR", "hR", "stAng", "swAng")));
        Assert.Equal(points.Split(';'), path.Descendants(A + "pt").Select(point => Attributes(point, "x", "y")));
    }

    [Theory]
    [InlineData("M100 0 A100 50 0 0 1 0 50 L0 0 Z", "0 0 100 50", true, "100,50", "100,50,0,5400000", "0,0")]
    [InlineData("M0 50 a50 30 0 00100 0 l0 -20", "0 30 100 50", false, "100,50", "50,30,10800000,-10800000", "100,0")]
    [InlineData("M100 50 A50 40 0 1 1 50 10 L50 0", "0 0 100 90", false, "100,90", "50,40,0,16200000", "50,0")]
    [InlineData("M0 1 A2 .5 0 0 1 4 1 V0 L0 2", "0 0 4 2", false, "8,4", "4,1,10800000,10800000", "8,0")]
    public async Task CardinalPathKeepsExactNativeArcAndFollowingLine(string data, string box, bool closed, string viewport, string arc, string line)
    {
        using var source = Source(data, box, "", closed, false);
        using var result = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(result);
        using var zip = new ZipArchive(result, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var path = Assert.Single(drawing.Descendants(A + "path"));
        Assert.Equal(viewport, Attributes(path, "w", "h"));
        Assert.Equal(closed ? null : "none", (string?)path.Attribute("fill"));
        Assert.Equal(arc, Attributes(Assert.Single(path.Elements(A + "arcTo")), "wR", "hR", "stAng", "swAng"));
        Assert.Equal(line, Attributes(Assert.Single(path.Elements(A + "lnTo").First().Elements(A + "pt")), "x", "y"));
        Assert.Equal(closed, path.Element(A + "close") is not null);
        Assert.Equal(closed ? "44CC88" : null, (string?)path.Ancestors().First(e => e.Name.LocalName == "spPr")
            .Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Empty(path.Elements(A + "cubicBezTo"));
    }

    [Theory]
    [InlineData("M100 0 A100 50 30 0 1 0 50 L0 0", "0 0 100 50", "", false, false)]
    [InlineData("M100 0 A100 50 0 0 1 1 49 L0 0", "0 0 100 50", "", false, false)]
    [InlineData("M100 0 A100 50 0 0 1 0 50 L0 0", "-1 0 101 50", "", false, false)]
    [InlineData("M100 0 A0 50 0 0 1 0 50 L0 0", "0 0 100 50", "", false, false)]
    [InlineData("M100 40 A50 40 0 0 1 0 40 50 40 0 0 1 100 40 50 40 0 0 1 0 40 Z", "0 0 100 80", "", true, false)]
    [InlineData("M100 0 A100 50 0 0 1 0 50 A50 30 0 0 0 100 50 L100 0", "0 0 100 79", "", false, false)]
    [InlineData("M100 0 A100 50 0 0 1 0 50 M0 50 L0 0", "0 0 100 50", "", false, false)]
    [InlineData("M100 0 A100 50 0 0 1 0 50 Q0 25 0 0", "0 0 100 50", "", false, false)]
    [InlineData("M100 0 A100 50 0 0 1 0 50 L0 0", "0 0 100 50", "draw:transform=\"rotate (0.25)\"", false, false)]
    [InlineData("M100 0 A100 50 0 0 1 0 50 L0 0", "0 0 100 50", "", false, true)]
    [InlineData("M100 0 A100 50 0 0 1 0 50 L0 0", "0 0 100 50", "", true, false)]
    public async Task UnqualifiedArcProfileKeepsTheWholeShapeDiagnostic(string data, string box, string extra, bool paint, bool cell)
    {
        using var input = Source(data, box, extra, paint, cell);
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, strict, UnsupportedContentHandling.Strict, budget, diagnostics));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(ArcWarning, error.Diagnostic.Message);

        using var retry = Source(data, box, extra, paint, cell);
        using var lossy = new MemoryStream();
        diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await Convert(retry, lossy, UnsupportedContentHandling.AllowLossy, budget, diagnostics);
        Assert.Equal(ArcWarning, Assert.Single(diagnostics.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        lossy.Position = 0;
        using var zip = new ZipArchive(lossy, ZipArchiveMode.Read);
        Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("xl/drawings/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("M100 0 A100 50 0 2 1 0 50", ConversionFailure.InvalidInput)]
    [InlineData("M100 0 A100 50 0 0 1 0", ConversionFailure.InvalidInput)]
    [InlineData("M100 0 A100 .0000000004656612873077392578125 0 0 1 0 0", ConversionFailure.UnsupportedInput)]
    public async Task MalformedOrUnrepresentableArcOperandsFailUnderEitherPolicy(string data, ConversionFailure expected)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(data, "0 0 100 50", "", false, false);
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, policy, budget, diagnostics));
            Assert.Equal(expected, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    private static string Attributes(XElement element, params string[] names)
        => string.Join(",", names.Select(name => (string?)element.Attribute(name)));

    private static MemoryStream Source(string data, string box, string extra, bool paint, bool cell)
        => SpreadsheetShapeConversionTests.Source($"""
            <draw:path draw:style-name="{(paint ? "Paint" : "G")}" svg:viewBox="{box}" svg:d="{data}"
                       svg:width="2cm" svg:height="1cm" {extra}/>
            """, paint ? Paint : "", cell);

    private static Task Convert(Stream input, Stream output, UnsupportedContentHandling policy,
        TrackingBudget budget, SpreadsheetConversionTests.DiagnosticSink sink)
        => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
}

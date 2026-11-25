using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TableDoubleBorderTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private const string Box = """
        <style:style style:name="Box" style:family="table"><style:table-properties table:border-model="collapsing"/></style:style>
        """;
    private const string Covered = "<table:covered-table-cell/>";

    [Fact]
    public async Task ComponentWidthsFollowCellRowAndColumnStylesIndependentlyOfTheStroke()
    {
        const string body = """
            <table:table><table:table-column table:default-cell-style-name="Col"/>
            <table:table-row table:default-cell-style-name="Row">
              <table:table-cell table:style-name="Own"><text:p>Keep</text:p></table:table-cell>
            </table:table-row></table:table>
            """;
        var named = "<office:styles>" + """
            <style:default-style style:family="table-cell">
              <style:table-cell-properties fo:border="60pt double #145ABC" style:border-line-width="1pt 1pt 1pt"/>
            </style:default-style>
            """ + Style("Col", "style:border-line-width-left=\".75pt 2pt 1.5pt\"", null) +
            Style("Row", "style:border-line-width-top=\".75pt .75pt 2pt\"", null) +
            Style("Parent", "style:border-line-width-right=\"2pt 1pt 1pt\"", null) +
            Style("Own", Border("1pt solid #145ABC", "1px 2px 1px", "bottom"), "Parent") +
            "</office:styles>";
        using var input = TextDocumentConversionTests.Package(body, "", named);
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
            var edges = Assert.Single(doc.Descendants(W + "tcBorders"));
            Assert.Equal(new (string Side, string? Style, int? Size)[] { ("top", "thinThickSmallGap", 16), ("left", "thinThickLargeGap", 16),
                ("bottom", "single", 8), ("right", "thinThickMediumGap", 16) },
                edges.Elements().Select(edge => (edge.Name.LocalName, (string?)edge.Attribute(W + "val"), (int?)edge.Attribute(W + "sz"))));
            Assert.Equal("Keep", TextDocumentConversionTests.Text(Assert.Single(doc.Descendants(W + "p"))));
        });
    }

    [Fact]
    public async Task AnOrdinaryCellMapsItsInnerStrokesTowardTheCellContent()
    {
        var body = "<table:table><table:table-column/><table:table-row>" + Cell("Own", 1) + "</table:table-row></table:table>";
        using var input = TextDocumentConversionTests.Package(body,
            Style("Own", "fo:border=\"3.5pt double #145ABC\" style:border-line-width=\".75pt .75pt 2pt\"", null), "");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            var edges = new[] { ("horizontal", 0, 0, false), ("vertical", 0, 0, false),
                ("horizontal", 1, 0, true), ("vertical", 0, 1, true) };
            var expected = edges.Select(edge => new { axis = edge.Item1, row = edge.Item2, column = edge.Item3,
                components = new { first = edge.Item4 ? .75m : 2m, gap = .75m, second = edge.Item4 ? 2m : .75m },
                color = "145ABC" });
            var intent = JsonSerializer.SerializeToElement(new[] { new { caption = (string?)null, columns = 1, rows = 1, edges = expected } });
            Assert.Empty(CollapsedBorderExpectations.Check(path, intent));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SourceWidthWinsAndTheVisibleStrokeOrderSurvivesChangingOwners(bool vertical)
    {
        var first = Border("1pt double #9C2626", ".75pt .75pt 3pt", vertical ? "right" : "bottom");
        var second = Border("6pt double #3155AC", "1.5pt 2pt .75pt", vertical ? "left" : "top");
        using var input = Pair(vertical, first, second);
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            var expected = Intent(vertical ? 2 : 1, vertical ? 1 : 2,
                new { axis = vertical ? "vertical" : "horizontal", row = vertical ? 0 : 1, column = vertical ? 1 : 0,
                    components = new { first = .75m, gap = .75m, second = 3m }, color = "9C2626" });
            Assert.Empty(CollapsedBorderExpectations.Check(path, expected));
            MoveBorder("thickThinSmallGap");
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(CollapsedBorderExpectations.Check(path, expected));
            MoveBorder("thinThickSmallGap");
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Contains(CollapsedBorderExpectations.Check(path, expected), error => error.StartsWith("Visible collapsed border differs", StringComparison.Ordinal));

            void MoveBorder(string preset)
            {
                using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
                var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
                var groups = doc.Descendants(W + "tcBorders").ToArray();
                var first = Assert.Single(groups[0].Elements(W + (vertical ? "right" : "bottom")));
                var second = Assert.Single(groups[1].Elements(W + (vertical ? "left" : "top")));
                if ((string?)second.Attribute(W + "color") == "9C2626")
                {
                    Assert.Equal("thickThinSmallGap", (string?)second.Attribute(W + "val"));
                    first.ReplaceAttributes(second.Attributes());
                    second.ReplaceAttributes(new XAttribute(W + "val", "none"));
                }
                first.SetAttributeValue(W + "val", preset);
                zip.GetEntry("word/document.xml")?.Delete();
                using var output = zip.CreateEntry("word/document.xml").Open();
                doc.Save(output);
            }
        });
    }

    [Fact]
    public async Task AnUnmatchedTupleUsesExactSourcePriorityBeforeTheLossyEqualWidth()
    {
        using var input = Pair(false, Border("3.5pt solid #3155AC", null, "bottom"),
            Border("1pt double #9C2626", "0.7500000000000000000000000001pt .75pt 2pt", "top"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("no matching native Word preset", error.Diagnostic.Message);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.Empty(CollapsedBorderExpectations.Check(path,
            Intent(1, 2, new { axis = "horizontal", row = 1, column = 0, style = "double", widthPoints = 3.375m, color = "9C2626" }))));
    }

    [Theory]
    [InlineData("unopposed")]
    [InlineData("competing")]
    [InlineData("heavier")]
    [InlineData("solid")]
    public async Task CrossedMergesRequireAQualifiedNativePlacementForEachSegment(string scenario)
    {
        var heavier = scenario == "heavier";
        var solid = scenario == "solid";
        var middle = heavier ? Border("1pt double #9C2626", ".75pt 2pt 1.5pt", "bottom")
            : Border("3pt solid #9C2626", null, "bottom");
        var left = heavier ? Border("5pt solid #3155AC", null, "top")
            : solid ? Border("3.5pt solid #3155AC", null, "top")
            : Border("1pt double #3155AC", ".75pt .75pt 2pt", "top");
        var right = scenario switch
        {
            "unopposed" => Border("3pt solid #9C2626", null, "bottom"),
            "heavier" => Border("6pt solid #009040", null, "bottom"),
            "solid" => Border("3.5pt solid #009040", null, "bottom"),
            _ => Border("1pt double #009040", "2pt .75pt .75pt", "bottom")
        };
        var columns = solid ? 4 : 3;
        var body = $"""<table:table table:style-name="Box"><table:table-column table:number-columns-repeated="{columns}"/><table:table-row>"""
            + Cell("Middle", 2) + Covered + Cell("Right", 1) + (solid ? Cell("Wide", 1) : "") + "</table:table-row><table:table-row>"
            + Cell("Left", 1) + Cell("Blank", 2) + Covered + (solid ? Cell("Thin", 1) : "") + "</table:table-row></table:table>";
        using var input = TextDocumentConversionTests.Package(body, Box + Style("Middle", middle, null) + Style("Left", left, null)
            + Style("Right", right, null) + Style("Blank", "", null)
            + (solid ? Style("Wide", Border("4pt dotted #8040AA", null, "bottom"), null)
                + Style("Thin", Border("3pt solid #0E76A8", null, "top"), null) : ""), "");
        var merges = new[] { new { row = 0, column = 0, width = 2, height = 1 }, new { row = 1, column = 1, width = 2, height = 1 } };
        if (scenario != "unopposed")
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Contains("competing partial cell borders", error.Diagnostic.Message);
            if (solid)
            {
                input.Position = 0;
                var sink = new SpreadsheetConversionTests.DiagnosticSink();
                var fallback = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
                Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
                await DocumentOutputAssertions.Inspect(fallback, path =>
                {
                    var intent = JsonSerializer.SerializeToElement(new[] { new
                    {
                        caption = (string?)null, columns, rows = 2, merges,
                        edges = new[] { new { axis = "horizontal", row = 1, column = 3, style = "dotted", widthPoints = 4m, color = "8040AA" } }
                    } });
                    Assert.Empty(CollapsedBorderExpectations.Check(path, intent));
                    using var zip = ZipFile.OpenRead(path);
                    var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
                    Assert.Equal(new[] { "Middle", "Right", "Wide", "Left", "Blank", "Thin" },
                        doc.Descendants(W + "p").Select(TextDocumentConversionTests.Text));
                    var top = doc.Descendants(W + "tr").First();
                    var bottom = doc.Descendants(W + "tr").Last();
                    Assert.Equal("9C2626", (string?)top.Descendants(W + "tcBorders").First().Element(W + "bottom")?.Attribute(W + "color"));
                    Assert.Equal("none", (string?)top.Descendants(W + "tcBorders").Last().Element(W + "bottom")?.Attribute(W + "val"));
                    Assert.Equal("8040AA", (string?)bottom.Descendants(W + "tcBorders").Last().Element(W + "top")?.Attribute(W + "color"));
                });
            }
            return;
        }
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            var components = new { first = 2m, gap = .75m, second = .75m };
            var expected = JsonSerializer.SerializeToElement(new[] { new
            {
                caption = (string?)null, columns = 3, rows = 2,
                merges,
                edges = new object[] { new { axis = "horizontal", row = 1, column = 0, components, color = "3155AC" },
                    new { axis = "horizontal", row = 1, column = 1, style = "single", widthPoints = 3m, color = "9C2626" },
                    new { axis = "horizontal", row = 1, column = 2, style = "single", widthPoints = 3m, color = "9C2626" } }
            } });
            Assert.Empty(CollapsedBorderExpectations.Check(path, expected));
        });
    }

    private static MemoryStream Pair(bool vertical, string first, string second)
    {
        var columns = vertical ? """<table:table-column table:number-columns-repeated="2"/>""" : "<table:table-column/>";
        var split = vertical ? "" : "</table:table-row><table:table-row>";
        return TextDocumentConversionTests.Package("""<table:table table:style-name="Box">""" + columns + "<table:table-row>"
            + Cell("First", 1) + split + Cell("Second", 1) + "</table:table-row></table:table>",
            Box + Style("First", first, null) + Style("Second", second, null), "");
    }

    private static JsonElement Intent(int columns, int rows, object edge) =>
        JsonSerializer.SerializeToElement(new[] { new { caption = (string?)null, columns, rows, edges = new[] { edge } } });

    private static string Style(string name, string declarations, string? parent) =>
        $"<style:style style:name=\"{name}\" style:family=\"table-cell\""
        + (parent is null ? "" : $" style:parent-style-name=\"{parent}\"")
        + $"""><style:table-cell-properties {declarations}/></style:style>""";

    private static string Border(string stroke, string? components, string side) =>
        $"fo:border-{side}=\"{stroke}\"" + (components is null ? "" : $" style:border-line-width-{side}=\"{components}\"");

    private static string Cell(string name, int span) =>
        $"""<table:table-cell table:style-name="{name}" table:number-columns-spanned="{span}"><text:p>{name}</text:p></table:table-cell>""";
}

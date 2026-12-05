
using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetNoteStartMarkerTests
{
    private const string Draw = "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"";
    private const string Block = "svg:viewBox=\"0 0 300 300\" svg:d=\"M150 0l150 300h-300z\"";
    private const string Diamond = "svg:viewBox=\"0 0 500 500\" svg:d=\"M250 0l250 250-250 250-250-250z\"";
    private const string Use = "draw:marker-start=\"Arrow\" draw:marker-start-width=\"0.0827in\" draw:marker-start-center=\"false\"";
    private static readonly XNamespace Vml = SpreadsheetCommentTests.V;

    [Theory]
    [InlineData(Block, Use, "block", "medium", "medium")]
    [InlineData(Diamond, "draw:marker-start=\"Arrow\" draw:marker-start-width=\"3.5mm\" draw:marker-start-center=\"true\"", "diamond", "wide", "long")]
    public async Task IsolatedExistingNotesKeepTheirQualifiedStartMarker(string declaration, string properties, string arrow, string width, string length)
    {
        using var source = Source(declaration, properties);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var stroke = Assert.Single(SpreadsheetCommentTests.Shapes(zip).Descendants(Vml + "shape").Elements(Vml + "stroke"));
        Assert.Equal(arrow, (string?)stroke.Attribute("startarrow"));
        Assert.Equal(width, (string?)stroke.Attribute("startarrowwidth"));
        Assert.Equal(length, (string?)stroke.Attribute("startarrowlength"));
        Assert.Equal("Keep note", Assert.Single(SpreadsheetCommentTests.Notes(zip).Descendants(SpreadsheetCommentTests.S + "t")).Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(Block, "0.35mm", "2.1mm", false, "12600", "block", "medium", "medium")]
    [InlineData(Block, "0.8mm", "2.4mm", false, "28800", "block", "medium", "medium")]
    [InlineData(Diamond, "0.8mm", "4mm", true, "28800", "diamond", "wide", "long")]
    [InlineData(Block, "0.8mm", "2.35mm", false, "28800", null, null, null)]
    [InlineData(Block, "0.00001mm", "2.1mm", false, null, null, null, null)]
    public async Task ExistingNoteStrokeAndStartMarkerRequireBothQualifiedWidths(string declaration, string width,
        string markerWidth, bool centered, string? weight, string? arrow, string? arrowWidth, string? arrowLength)
    {
        var properties = $"""
            draw:marker-start="Arrow" draw:marker-start-width="{markerWidth}" draw:marker-start-center="{(centered ? "true" : "false")}"
            svg:stroke-width="{width}"
            """;
        using var source = Source(declaration, properties);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var mode = arrow is null ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict;
        await SpreadsheetConverter.ConvertAsync(source, output, new(mode), budget, sink, CancellationToken.None);
        if (arrow is null)
        {
            Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Part == "styles.xml"
                && diagnostic.Message.EndsWith("}marker.", StringComparison.Ordinal));
        }
        else { Assert.Empty(sink.Diagnostics); }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var shape = Assert.Single(SpreadsheetCommentTests.Shapes(zip).Descendants(Vml + "shape"));
        if (weight is null) { Assert.Empty(shape.Elements(Vml + "stroke")); }
        else
        {
            var stroke = Assert.Single(shape.Elements(Vml + "stroke"));
            Assert.Equal(weight, (string?)stroke.Attribute("weight"));
            Assert.Equal(arrow, (string?)stroke.Attribute("startarrow"));
            Assert.Equal(arrowWidth, (string?)stroke.Attribute("startarrowwidth"));
            Assert.Equal(arrowLength, (string?)stroke.Attribute("startarrowlength"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("default")]
    [InlineData("named")]
    [InlineData("other-width")]
    [InlineData("other-geometry")]
    [InlineData("disabled")]
    [InlineData("mixed-use")]
    [InlineData("early-mixed-use")]
    [InlineData("duplicate-note")]
    [InlineData("duplicate-marker")]
    public async Task UnsupportedOrSharedOwnershipRetainsTheMarkerDiagnostic(string scenario)
    {
        var declaration = scenario == "other-geometry" ? "svg:viewBox=\"0 0 300 300\" svg:d=\"M0 0L300 300Z\"" : Block;
        var properties = scenario switch
        {
            "other-width" => Use.Replace("0.0827in", "5mm", StringComparison.Ordinal),
            "disabled" => Use.Replace("marker-start=\"Arrow\"", "marker-start=\"\"", StringComparison.Ordinal),
            _ => Use
        };
        var otherStyles = scenario switch
        {
            "default" => $"<style:default-style {Draw} style:family=\"graphic\"><style:graphic-properties {Use}/></style:default-style>",
            "named" => $"<style:style {Draw} style:name=\"FutureNotes\" style:family=\"graphic\"><style:graphic-properties {Use}/></style:style>",
            "duplicate-marker" => $"<draw:marker {Draw} draw:name=\"Arrow\" {Block}/>",
            _ => ""
        };
        var suffix = scenario switch
        {
            "mixed-use" => $"</table:table-cell><table:table-cell><draw:rect {Draw} draw:style-name=\"Local\" svg:width=\"1in\" svg:height=\"1in\"/>",
            _ => ""
        };
        var prefix = scenario == "duplicate-note" ? SpreadsheetCommentTests.Note("<text:p>Earlier note</text:p>", "") : "";
        var earlier = scenario == "early-mixed-use"
            ? $"<draw:rect {Draw} draw:style-name=\"Local\"/>" : "";
        using var source = Source(declaration, properties, otherStyles, prefix, suffix, earlier);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, d => d.Part == "styles.xml" && d.Message.EndsWith("}marker.", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var markers = SpreadsheetCommentTests.Shapes(zip).Descendants(Vml + "shape").Elements(Vml + "stroke")
            .Select(e => (string?)e.Attribute("startarrow")).Where(marker => marker is not null);
        if (scenario is "default" or "named") { Assert.Equal("block", Assert.Single(markers)); }
        else { Assert.Empty(markers); }
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Source(string declaration, string properties, string otherStyles = "", string prefix = "", string suffix = "",
        string earlier = "")
        => SpreadsheetStyleTests.Package($"""
            <office:styles>
              {otherStyles}
              <draw:marker {Draw} draw:name="Arrow" {declaration}/>
            </office:styles>
            """, $"""
            <office:automatic-styles>
              {earlier}
              <style:style {Draw} style:name="Local" style:family="graphic">
                <style:graphic-properties svg:stroke-color="#000000" {properties}/>
              </style:style>
            </office:automatic-styles>
            """, $"""
            <table:table table:name="Notes">
              <table:table-column table:number-columns-repeated="2"/>
              <table:table-row><table:table-cell>{prefix}
                {SpreadsheetCommentTests.Note("<text:p>Keep note</text:p>", Draw + " draw:style-name=\"Local\"")}
              {suffix}</table:table-cell></table:table-row>
            </table:table>
            """);
}

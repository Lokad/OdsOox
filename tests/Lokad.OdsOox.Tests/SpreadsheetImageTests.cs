using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetImageTests
{
    internal static readonly XNamespace D = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    internal static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    internal const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    internal static string Frame(string attributes) => "<draw:frame xmlns:draw=\"" + Draw + "\" draw:name=\"picture\" " + attributes
        + "><draw:image xlink:href=\"Pictures/image.png\" xlink:type=\"simple\"/><svg:title>Title</svg:title><svg:desc>Description _x0041_ 🧮</svg:desc></draw:frame>";
    internal static MemoryStream Source(string tables, string automatic, byte[] payload, string media)
        => Source(tables, automatic, payload, media, "");
    internal static MemoryStream Source(string tables, string automatic, byte[] payload, string media, string named)
    {
        var output = SpreadsheetStyleTests.Package(named, "<office:automatic-styles>" + automatic + "</office:automatic-styles>", tables);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var manifest = SpreadsheetConversionTests.ReadXml(zip, "META-INF/manifest.xml"); XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            manifest.Root?.Add(new XElement(m + "file-entry", new XAttribute(m + "full-path", "Pictures/image.png"), new XAttribute(m + "media-type", media)));
            zip.GetEntry("META-INF/manifest.xml")?.Delete();
            using (var stream = zip.CreateEntry("META-INF/manifest.xml").Open()) { manifest.Save(stream); }
            using var image = zip.CreateEntry("Pictures/image.png").Open(); image.Write(payload);
        }
        output.Position = 0; return output;
    }
    internal static string Table(string body) => "<table:table table:name=\"Pictures\">" + body + "</table:table>";
    internal static string Cell(string picture, string rowAttributes, string cellAttributes) => "<table:table-column table:number-columns-repeated=\"8\"/><table:table-row " + rowAttributes + "><table:table-cell " + cellAttributes + ">" + picture + "</table:table-cell></table:table-row>";
    private static XDocument Drawing(ZipArchive zip) => SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
    private static async Task Check(MemoryStream input, Action<ZipArchive> verify)
    {
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); verify(zip);
    }

    [Theory]
    [InlineData("png")]
    [InlineData("jpeg")]
    public async Task OriginalMediaBytesAndExplicitCellExtentRemainNativeAndReferenced(string type)
    {
        var bytes = type == "png" ? TextDocumentImageTests.Png : TextDocumentImageTests.Jpeg;
        using var input = Source(Table(Cell(Frame("svg:x=\"0.1in\" svg:y=\"0.05in\" svg:width=\"1in\" svg:height=\"0.75in\""), "", "")), "", bytes, "image/" + type);
        await Check(input, zip =>
        {
            var drawing = Drawing(zip); var anchor = drawing.Root?.Element(D + "oneCellAnchor") ?? throw new InvalidDataException();
            Assert.Equal("0", anchor.Element(D + "from")?.Element(D + "col")?.Value);
            Assert.Equal("91440", anchor.Element(D + "from")?.Element(D + "colOff")?.Value);
            Assert.Equal("685800", (string?)anchor.Element(D + "ext")?.Attribute("cy"));
            var metadata = anchor.Descendants(D + "cNvPr").Single();
            Assert.Equal("Title", (string?)metadata.Attribute("title")); Assert.Equal("Description _x0041_ 🧮", (string?)metadata.Attribute("descr"));
            var name = "xl/media/image0." + (type == "png" ? "png" : "jpg"); using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException()).Open(); using var copy = new MemoryStream(); stream.CopyTo(copy); Assert.Equal(bytes, copy.ToArray());
            Assert.Single(drawing.Descendants(A + "blip")); Assert.Single(SpreadsheetPrintTests.Sheet(zip).Elements(SpreadsheetPrintTests.S + "drawing"));
        });
    }

    [Fact]
    public async Task SheetLevelPicturesUseAbsolutePhysicalCoordinates()
    {
        using var input = Source(Table("<table:shapes>" + Frame("svg:x=\"1in\" svg:y=\"0.5in\" svg:width=\"2in\" svg:height=\"1in\"") + "</table:shapes><table:table-column/><table:table-row/>"), "", TextDocumentImageTests.Png, "image/png");
        await Check(input, zip =>
        {
            var anchor = Drawing(zip).Root?.Element(D + "absoluteAnchor") ?? throw new InvalidDataException();
            Assert.Equal("914400", (string?)anchor.Element(D + "pos")?.Attribute("x")); Assert.Equal("457200", (string?)anchor.Element(D + "pos")?.Attribute("y"));
            Assert.Equal("1828800", (string?)anchor.Element(D + "ext")?.Attribute("cx"));
        });
    }

    [Fact]
    public async Task TwoCellEndpointsSupersedeDeclaredShapeDimensions()
    {
        using var input = Source(Table(Cell(Frame("svg:x=\"0.1in\" svg:y=\"0.05in\" svg:width=\"999999999999in\" svg:height=\"100%\" table:end-cell-address=\"$Pictures.$C$4\" table:end-x=\"0.2in\" table:end-y=\"0.12in\""), "", "")), "", TextDocumentImageTests.Png, "image/png");
        await Check(input, zip =>
        {
            var anchor = Drawing(zip).Root?.Element(D + "twoCellAnchor") ?? throw new InvalidDataException();
            Assert.Equal("2", anchor.Element(D + "to")?.Element(D + "col")?.Value); Assert.Equal("3", anchor.Element(D + "to")?.Element(D + "row")?.Value);
            Assert.Equal("182880", anchor.Element(D + "to")?.Element(D + "colOff")?.Value); Assert.Equal("109728", anchor.Element(D + "to")?.Element(D + "rowOff")?.Value);
        });
    }

    [Fact]
    public async Task RepeatedEmptyPictureCellsHaveDistinctPlacementsAndShareOneMediaPart()
    {
        using var input = Source(Table(Cell(Frame("svg:width=\"1in\" svg:height=\"0.5in\""), "table:number-rows-repeated=\"2\"", "table:number-columns-repeated=\"3\"")), "", TextDocumentImageTests.Png, "image/png");
        await Check(input, zip =>
        {
            var anchors = Drawing(zip).Root?.Elements(D + "oneCellAnchor").ToArray() ?? [];
            Assert.Equal(6, anchors.Length); Assert.Equal(6, anchors.SelectMany(a => a.Descendants(D + "cNvPr")).Select(e => (string?)e.Attribute("id")).Distinct().Count());
            Assert.Equal(new[] { "0", "1", "2", "0", "1", "2" }, anchors.Select(e => e.Element(D + "from")?.Element(D + "col")?.Value));
            Assert.Equal(new[] { "0", "0", "0", "1", "1", "1" }, anchors.Select(e => e.Element(D + "from")?.Element(D + "row")?.Value));
            Assert.Single(zip.Entries, e => e.FullName.StartsWith("xl/media/", StringComparison.Ordinal));
            Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "c"));
        });
    }

    [Fact]
    public async Task AutomaticGraphicInheritanceKeepsMirrorsAndOverrides()
    {
        using var input = Source(Table(Cell(Frame("draw:style-name=\"I\" svg:width=\"1in\" svg:height=\"0.5in\""), "", "")),
            "<style:style style:name=\"I\" style:family=\"graphic\"><style:graphic-properties style:mirror=\"horizontal vertical\"/></style:style>", TextDocumentImageTests.Jpeg, "image/jpeg");
        await Check(input, zip =>
        {
            var transform = Drawing(zip).Descendants(A + "xfrm").Single();
            Assert.Equal("1", (string?)transform.Attribute("flipH")); Assert.Equal("1", (string?)transform.Attribute("flipV"));
        });
    }

    [Theory]
    [InlineData("svg:width=\"-1in\" svg:height=\"1in\"", ConversionFailure.InvalidInput)]
    [InlineData("svg:width=\"999999999999in\" svg:height=\"1in\"", ConversionFailure.UnsupportedInput)]
    [InlineData("svg:width=\"999999999999999999999999999999999in\" svg:height=\"1in\"", ConversionFailure.UnsupportedInput)]
    [InlineData("svg:width=\"1in\" svg:height=\"1in\" table:end-x=\"1in\"", ConversionFailure.InvalidInput)]
    [InlineData("table:end-cell-address=\"Pictures.C4\" table:end-x=\"0in\"", ConversionFailure.InvalidInput)]
    [InlineData("table:end-cell-address=\"Pictures.XFE1\" table:end-x=\"0in\" table:end-y=\"0in\"", ConversionFailure.UnsupportedInput)]
    [InlineData("svg:width=\"1in\" svg:height=\"1in\" draw:transform=\"rotate(0.2)\"", ConversionFailure.UnsupportedContent)]
    [InlineData("svg:width=\"1in\"", ConversionFailure.UnsupportedContent)]
    public async Task MalformedOrUnrepresentedImageGeometryFailsExplicitly(string properties, ConversionFailure failure)
    {
        using var input = Source(Table(Cell(Frame(properties), "", "")), "", TextDocumentImageTests.Png, "image/png"); await SpreadsheetPrintTests.Reject(input, failure);
    }

    [Theory]
    [InlineData("crc")]
    [InlineData("truncated")]
    [InlineData("wrong-media")]
    public async Task InvalidEncodedMediaFailsEvenWithCorrectZipChecksums(string mutation)
    {
        var data = mutation == "truncated" ? TextDocumentImageTests.Png[..^1] : TextDocumentImageTests.Png;
        if (mutation == "crc") { data[29] ^= 1; }
        using var input = Source(Table(Cell(Frame("svg:width=\"1in\" svg:height=\"1in\""), "", "")), "", data, mutation == "wrong-media" ? "image/jpeg" : "image/png");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task DrawingMetadataRetainsXmlAttributeWhitespaceAndLiteralEscapePatterns()
    {
        var frame = Frame("svg:width=\"1in\" svg:height=\"1in\"")
            .Replace("draw:name=\"picture\"", "draw:name=\"name&#13;&#10;&#9;_x0041_\"", StringComparison.Ordinal)
            .Replace(">Title<", ">Title&#13;&#10;&#9;_x0041_<", StringComparison.Ordinal)
            .Replace(">Description _x0041_ 🧮<", ">Description&#13;&#10;&#9;_x0041_ 🧮<", StringComparison.Ordinal);
        using var input = Source(Table(Cell(frame, "", "")), "", TextDocumentImageTests.Png, "image/png");
        await Check(input, zip =>
        {
            var properties = Drawing(zip).Descendants(D + "cNvPr").Single();
            Assert.Equal("name\r\n\t_x0041_", (string?)properties.Attribute("name"));
            Assert.Equal("Title\r\n\t_x0041_", (string?)properties.Attribute("title"));
            Assert.Equal("Description\r\n\t_x0041_ 🧮", (string?)properties.Attribute("descr"));
        });
    }

    [Theory]
    [InlineData("Pictures.E6", "4,5,4,5", "5,5,6,6")]
    [InlineData("$Pictures.$E$6", "4,4,4,4", "5,5,5,5")]
    [InlineData("Pictures.$E6", "4,4,4,4", "5,5,6,6")]
    [InlineData("Pictures.E$6", "4,5,4,5", "5,5,5,5")]
    public async Task RepeatedTwoCellPicturesRespectAbsoluteAndRelativeEndpointAxes(string endpoint, string columns, string rows)
    {
        using var input = Source(Table(Cell(Frame("table:end-cell-address=\"" + endpoint + "\" table:end-x=\"0.2in\" table:end-y=\"0.2in\""),
            "table:number-rows-repeated=\"2\"", "table:number-columns-repeated=\"2\"")), "", TextDocumentImageTests.Png, "image/png");
        await Check(input, zip =>
        {
            var ends = Drawing(zip).Descendants(D + "to").ToArray();
            Assert.Equal(columns, string.Join(',', ends.Select(e => e.Element(D + "col")?.Value)));
            Assert.Equal(rows, string.Join(',', ends.Select(e => e.Element(D + "row")?.Value)));
        });
    }

    [Fact]
    public async Task ZeroSizedEndpointGeometryRetainsAnUnexpandedPictureRecord()
    {
        using var input = Source(Table(Cell(Frame("table:end-cell-address=\"Pictures.A1\" table:end-x=\"0in\" table:end-y=\"0in\""), "", "")), "", TextDocumentImageTests.Png, "image/png");
        await Check(input, zip => Assert.Single(Drawing(zip).Descendants(D + "twoCellAnchor")));
    }

    [Theory]
    [InlineData("Pictures/missing.png", ConversionFailure.InvalidInput)]
    [InlineData("Pictures/image%GG.png", ConversionFailure.InvalidInput)]
    [InlineData("https://example.invalid/image.png", ConversionFailure.UnsupportedContent)]
    [InlineData("../image.png", ConversionFailure.UnsupportedContent)]
    [InlineData("Pictures%2Fimage.png", ConversionFailure.UnsupportedContent)]
    public async Task InvalidOrUnrepresentedImageTargetsFailExplicitly(string href, ConversionFailure failure)
    {
        using var input = Source(Table(Cell(Frame("svg:width=\"1in\" svg:height=\"1in\"").Replace("Pictures/image.png", href, StringComparison.Ordinal), "", "")), "", TextDocumentImageTests.Png, "image/png");
        await SpreadsheetPrintTests.Reject(input, failure);
    }

    [Fact]
    public async Task CrossingAFixedEndpointInACopyRequiresPermissionBeforeOmittingThatPlacement()
    {
        using var input = Source(Table(Cell(Frame("table:end-cell-address=\"$Pictures.$A$1\" table:end-x=\"0.1in\" table:end-y=\"0.1in\""),
            "", "table:number-columns-repeated=\"2\"")), "", TextDocumentImageTests.Png, "image/png");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, d => d.Message.Contains("crosses", StringComparison.Ordinal)); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Single(Drawing(zip).Descendants(D + "twoCellAnchor"));
    }
}

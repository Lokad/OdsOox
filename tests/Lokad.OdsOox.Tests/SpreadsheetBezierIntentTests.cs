using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SpreadsheetOutputAssertions;

namespace Lokad.OdsOox.Tests;

public sealed class BezierIntentFixture : IAsyncLifetime
{
    public byte[] Output { get; private set; } = [];
    public async Task InitializeAsync()
    {
        // Native counterfactual: conversion of the authored draw:path source is still unsupported.
        // Use straight polygons only to supply unrelated package, anchor, paint and text plumbing.
        XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0", svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        var carrier = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "fixtures/features/bezier-paths.ods.xml"));
        foreach (var path in carrier.Descendants(draw + "path"))
        { path.Name = draw + "polygon"; path.Attribute(svg + "d")?.Remove(); path.SetAttributeValue(draw + "points", "0,0 100,0 0,100"); }
        var directory = Path.Combine(Path.GetTempPath(), "OdsOox-bezier-control-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var source = Path.Combine(directory, "carrier.ods.xml"); carrier.Save(source);
            var package = Path.Combine(directory, "carrier.ods"); FixturePackaging.Create(source, package);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(package), false); using var output = await SpreadsheetFormulaTests.Convert(input);
            using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
            {
                var doc = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
                var contours = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "fixtures/features/bezier-paths.native.xml")).Root?.Elements().ToArray() ?? [];
                var paths = doc.Descendants(SpreadsheetImageTests.A + "path").ToArray();
                if (contours.Length != paths.Length) { throw new InvalidDataException("The independent native contours do not match the carrier."); }
                for (var index = 0; index < paths.Length; index++) { paths[index].ReplaceWith(new XElement(contours[index])); }
                zip.GetEntry("xl/drawings/drawing1.xml")?.Delete(); using var stream = zip.CreateEntry("xl/drawings/drawing1.xml").Open(); doc.Save(stream);
            }
            Output = output.ToArray();
        }
        finally
        {
            File.Delete(Path.Combine(directory, "carrier.ods.xml")); File.Delete(Path.Combine(directory, "carrier.ods")); Directory.Delete(directory);
        }
    }
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class SpreadsheetBezierIntentTests(BezierIntentFixture fixture) : IClassFixture<BezierIntentFixture>
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/bezier-paths-expectations.json");

    [Fact]
    public Task IndependentNativeContoursRetainEveryControlPointAndOriginalCell() => Inspect(fixture.Output, path =>
    { Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); });

    [Theory]
    [InlineData("cubic-control")] [InlineData("quadratic-control")] [InlineData("endpoint")]
    [InlineData("degree")] [InlineData("subpath-origin")] [InlineData("subpath-closure")]
    [InlineData("missing-restart")]
    [InlineData("extra-close")] [InlineData("viewport")] [InlineData("fill-region")]
    [InlineData("stroke")] [InlineData("label")] [InlineData("invented-label")] [InlineData("live-curve")]
    public async Task SchemaValidCurveChangesFailGeometryWithoutChangingStoredCells(string mutation)
    {
        using var bytes = Copy();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            const string part = "xl/drawings/drawing1.xml"; var doc = SpreadsheetConversionTests.ReadXml(zip, part); var paths = doc.Descendants(A + "path").ToArray();
            var cubic = paths[0].Element(A + "cubicBezTo") ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "cubic-control": case "live-curve": cubic.Elements().First().SetAttributeValue("x", "76"); break;
                case "quadratic-control": paths[0].Element(A + "quadBezTo")?.Elements().First().SetAttributeValue("y", "361"); break;
                case "endpoint": cubic.Elements().Last().SetAttributeValue("x", "301"); break;
                case "degree": cubic.Name = A + "quadBezTo"; cubic.Elements().ElementAt(1).Remove(); break;
                case "subpath-origin": paths[2].Elements(A + "moveTo").Last().Elements().Single().SetAttributeValue("x", "61"); break;
                case "subpath-closure": paths[2].Element(A + "close")?.Remove(); break;
                case "missing-restart": paths[2].Element(A + "close")?.ElementsAfterSelf().First().Remove(); break;
                case "extra-close": paths[1].Add(new XElement(A + "close")); break;
                case "viewport": paths[0].SetAttributeValue("w", "301"); break;
                case "fill-region": paths[0].SetAttributeValue("fill", "none"); break;
                case "stroke": paths[1].SetAttributeValue("stroke", "0"); break;
                case "label": doc.Descendants(A + "t").Single().Value = "Changed curve label"; break;
                case "invented-label": doc.Descendants(SpreadsheetImageTests.D + "sp").First().Add(Label("Invented text")); break;
            }
            if (mutation == "live-curve") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/live-curves.xml", "drawing", doc); }
            else { Write(zip, part, doc); }
        }
        await Inspect(bytes.ToArray(), path =>
        { Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "geometry")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    [Theory]
    [InlineData("scaled")] [InlineData("quadratic-as-cubic")] [InlineData("line-as-cubic")] [InlineData("integer-spelling")]
    [InlineData("empty-native-label")]
    public async Task EquivalentCoordinateSystemsAndPolynomialDegreesRetainTheSameContour(string representation)
    {
        using var bytes = Copy();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            const string part = "xl/drawings/drawing1.xml"; var doc = SpreadsheetConversionTests.ReadXml(zip, part); var paths = doc.Descendants(A + "path").ToArray();
            if (representation == "empty-native-label")
            { doc.Descendants(SpreadsheetImageTests.D + "sp").First().Add(Label(null)); }
            else if (representation == "quadratic-as-cubic")
            { paths[1].Element(A + "quadBezTo")?.ReplaceWith(Cubic((100, 50), (200, 50), (300, 150))); }
            else if (representation == "line-as-cubic")
            { paths[0].Element(A + "lnTo")?.ReplaceWith(Cubic((0, 160), (0, 80), (0, 0))); }
            else
            {
                foreach (var path in paths)
                {
                    foreach (var value in path.Attributes().Where(a => a.Name.LocalName is "w" or "h").Concat(path.Descendants(A + "pt").Attributes()))
                    {
                        var number = long.Parse(value.Value, CultureInfo.InvariantCulture);
                        value.Value = representation == "scaled" ? (number * 2).ToString(CultureInfo.InvariantCulture)
                            : (number < 0 ? "-00" : "+00") + Math.Abs(number).ToString(CultureInfo.InvariantCulture);
                    }
                }
            }
            Write(zip, part, doc);
        }
        await Inspect(bytes.ToArray(), path =>
        { Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    [Theory]
    [InlineData("missing")] [InlineData("unbound-guide")] [InlineData("overflow")]
    public async Task InvalidCoordinatesCannotPassAsAnExpectedZero(string mutation)
    {
        using var bytes = Copy();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            const string part = "xl/drawings/drawing1.xml"; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            doc.Descendants(A + "moveTo").First().Elements().Single().SetAttributeValue("x", mutation switch { "missing" => null, "unbound-guide" => "AbsentGuide", _ => "9223372036854775808" });
            Write(zip, part, doc);
        }
        // Deliberately skip schema validation: the semantic reader must reject these itself.
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        try { await File.WriteAllBytesAsync(path, bytes.ToArray()); Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "geometry")); }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task StoredCellChangesFailContentWithoutChangingAnyCurve()
    {
        using var bytes = Copy();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            const string part = "xl/worksheets/sheet1.xml"; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            doc.Descendants(SpreadsheetPrintTests.S + "c").Single(c => (string?)c.Attribute("r") == "B1").Element(SpreadsheetPrintTests.S + "v")?.SetValue("42"); Write(zip, part, doc);
        }
        await Inspect(bytes.ToArray(), path =>
        { Assert.Empty(ContentExpectations.Check(path, Expectations, "geometry")); Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    private MemoryStream Copy() { var bytes = new MemoryStream(); bytes.Write(fixture.Output); return bytes; }
    private static XElement Cubic((int X, int Y) first, (int X, int Y) second, (int X, int Y) end)
        => new(A + "cubicBezTo", new[] { first, second, end }.Select(p => new XElement(A + "pt", new XAttribute("x", p.X), new XAttribute("y", p.Y))));
    private static XElement Label(string? text) => new(SpreadsheetImageTests.D + "txBody", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"),
        new XElement(A + "p", text is null ? new XElement(A + "endParaRPr", new XAttribute("lang", "en-US")) : new XElement(A + "r", new XElement(A + "t", text))));
    private static void Write(ZipArchive zip, string part, XDocument doc)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream); }
}

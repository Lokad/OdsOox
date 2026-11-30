using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ShapeWrappingFixture() : SemanticFeatureFixture("shape-wrapping.ods.xml", "features/shape-wrapping-expectations.json", ["geometry", "content"]);

public sealed class ShapeWrappingIntentTests(ShapeWrappingFixture fixture) : IClassFixture<ShapeWrappingFixture>
{
    private static readonly XNamespace X = SpreadsheetImageTests.D;
    private static readonly XNamespace A = SpreadsheetImageTests.A;

    [Theory]
    [InlineData("force-wrap")] [InlineData("force-no-wrap")] [InlineData("default")]
    [InlineData("empty-policy")] [InlineData("reset")] [InlineData("live-drawing")]
    public Task SchemaValidPolicyChangesLeaveGeometryLabelsAndCellsIntact(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var name = mutation switch { "force-no-wrap" => "NamedWrap", "empty-policy" => "EmptyNoWrap", "reset" => "ResetNoWrap", _ => "DefaultNoWrap" };
            var shape = xml.Descendants(X + "sp").Single(s => (string?)s.Element(X + "nvSpPr")?.Element(X + "cNvPr")?.Attribute("name") == name);
            var body = shape.Element(X + "txBody") ?? throw new InvalidDataException();
            if (mutation == "empty-policy") { body.Remove(); }
            else if (mutation == "default") { body.Element(A + "bodyPr")?.Attribute("wrap")?.Remove(); }
            else { body.Element(A + "bodyPr")?.SetAttributeValue("wrap", mutation == "force-no-wrap" ? "none" : "square"); }
            if (mutation == "live-drawing") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/active.xml", "drawing", xml); }
            else { Write(zip, xml); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(SpreadsheetShapes.Check(path, WithoutWrapping(expected))); Assert.Contains("Shape text wrapping differs.", ContentExpectations.Check(path, expected, "geometry"));
    });

    [Fact]
    public Task ImplicitNativeSquareWrappingIsEquivalent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            foreach (var body in xml.Descendants(A + "bodyPr").Where(p => (string?)p.Attribute("wrap") == "square")) { body.Attribute("wrap")?.Remove(); }
            foreach (var paragraph in xml.Descendants(A + "p").Where(p => !p.Elements(A + "r").Any() && p.Element(A + "pPr") is null))
            {
                var font = new XElement(paragraph.Element(A + "endParaRPr") ?? throw new InvalidDataException()) { Name = A + "defRPr" };
                paragraph.AddFirst(new XElement(A + "pPr", new XElement(A + "buNone"), font));
            }
            Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EmptyParagraphBulletPolicyCannotMasqueradeAsCaretFormatting() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            var shape = xml.Descendants(X + "sp").Single(s => (string?)s.Element(X + "nvSpPr")?.Element(X + "cNvPr")?.Attribute("name") == "EmptyWrap");
            shape.Descendants(A + "p").Single().AddFirst(new XElement(A + "pPr", new XElement(A + "buChar", new XAttribute("char", "*")))); Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Contains("A shape without authored text contains additional label content.", ContentExpectations.Check(path, expected, "geometry"));
    });

    [Fact]
    public Task CellChangesLeaveDrawingPolicyAndLabelsIntact() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part); xml.Descendants(SpreadsheetPrintTests.S + "v").Single().Value = "1";
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsSharedStyleAndDrawingStorage()
    {
        var source = await FeatureFixtureSource.CreateAsync("shape-wrapping.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static JsonElement WithoutWrapping(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path)); var geometry = doc.RootElement.GetProperty("spreadsheets").GetProperty("geometry");
        return JsonSerializer.SerializeToElement(new { sheet = geometry.GetProperty("sheet").GetString(), shapes = geometry.GetProperty("shapes").EnumerateArray()
            .Select(s => s.EnumerateObject().Where(p => p.Name != "wrap").ToDictionary(p => p.Name, p => p.Value.Clone())).ToArray() });
    }

    private static void Write(ZipArchive zip, XDocument xml)
    { const string part = "xl/drawings/drawing1.xml"; zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

public sealed class ShapeWrappingConversionTests
{
    [Fact]
    public async Task DrawingParagraphPunctuationInheritsAndResetsIndependentlyOfInsertionStyle()
    {
        using var source = SpreadsheetStyleTests.Package("""
            <office:styles xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
              <style:default-style style:family="graphic">
                <style:graphic-properties draw:fill="none" draw:stroke="none" fo:wrap-option="wrap"/>
                <style:paragraph-properties style:punctuation-wrap="hanging"/>
              </style:default-style>
              <style:style style:name="Reset" style:family="graphic">
                <style:paragraph-properties style:punctuation-wrap="simple"/>
              </style:style>
              <style:style style:name="On" style:family="paragraph">
                <style:paragraph-properties style:punctuation-wrap="hanging"/>
              </style:style>
              <style:style style:name="Off" style:family="paragraph">
                <style:paragraph-properties style:punctuation-wrap="simple"/>
              </style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <style:style style:name="InheritedReset" style:family="graphic" style:parent-style-name="Reset"/>
              <style:style style:name="LocalReset" style:family="paragraph" style:parent-style-name="Off"/>
            </office:automatic-styles>
            """, """
            <table:table table:name="Labels" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0"
                xmlns:svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0">
              <table:shapes>
                <draw:rect svg:x="1in" svg:y="1in" svg:width="1in" svg:height="1in">
                  <text:p>日本語、次の句。</text:p>
                </draw:rect>
                <draw:frame draw:style-name="InheritedReset" draw:text-style-name="On" svg:x="2in" svg:y="1in" svg:width="1in" svg:height="1in">
                  <draw:text-box>
                    <text:p text:style-name="LocalReset">漢字かな。</text:p>
                    <text:p>次の行。</text:p>
                  </draw:text-box>
                </draw:frame>
                <draw:frame draw:style-name="InheritedReset" svg:x="3in" svg:y="1in" svg:width="1in" svg:height="1in">
                  <draw:text-box/>
                </draw:frame>
              </table:shapes>
              <table:table-row/>
            </table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        XNamespace x = SpreadsheetImageTests.D;
        XNamespace a = SpreadsheetImageTests.A;
        var bodies = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(x + "txBody").ToArray();
        Assert.Equal(3, bodies.Length);
        Assert.Equal(new[] { "1", "1", "0" }, bodies.Select(body => Flag(body.Descendants(a + "defPPr").Single())));
        Assert.Equal(new[] { "1", "0", "1", "0" }, bodies.SelectMany(body => body.Descendants(a + "pPr")).Select(Flag));
        Assert.Equal(new[] { "日本語、次の句。", "漢字かな。", "次の行。" }, bodies.SelectMany(body => body.Descendants(a + "t")).Select(t => t.Value));

        static string? Flag(XElement element) => (string?)element.Attribute("hangingPunct");
    }

    [Theory]
    [InlineData("")] [InlineData("true")] [InlineData("nowrap")] [InlineData("WRAP")]
    [InlineData("no-wrap extra")] [InlineData("\u00a0wrap\u00a0")]
    public async Task InvalidSelectorsFailUnderBothPoliciesEvenInUnusedStyles(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            var style = "<style:style style:name=\"Unused\" style:family=\"graphic\"><style:graphic-properties fo:wrap-option=\"" + value + "\"/></style:style>";
            using var input = SpreadsheetShapeConversionTests.Source(SpreadsheetShapeConversionTests.Rectangle("keep"), style, false); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("wrap")] [InlineData("no-wrap")]
    public async Task XmlWhitespaceInKnownSelectorsPreservesNativeBytes(string value)
    {
        var style = "<style:style style:name=\"Policy\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:graphic-properties fo:wrap-option=\"" + value + "\"/></style:style>";
        var shape = SpreadsheetShapeConversionTests.Rectangle("keep").Replace("style-name=\"G\"", "style-name=\"Policy\"", StringComparison.Ordinal);
        using var plain = SpreadsheetShapeConversionTests.Source(shape, style, false); using var spaced = SpreadsheetShapeConversionTests.Source(shape, style.Replace("=\"" + value + "\"", "=\" &#x9;" + value + "&#xA; \"", StringComparison.Ordinal), false);
        using var a = await SpreadsheetFormulaTests.Convert(plain); using var b = await SpreadsheetFormulaTests.Convert(spaced); Assert.Equal(a.ToArray(), b.ToArray());
    }

    [Theory]
    [InlineData(true, false)] [InlineData(false, true)]
    public async Task CellAndShapeWrappingWithTheSameStyleNameStayIndependent(bool cell, bool shape)
    {
        var wrap = static (bool value) => value ? "wrap" : "no-wrap";
        var styles = "<office:automatic-styles xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\"><style:style style:name=\"Shared\" style:family=\"table-cell\"><style:table-cell-properties fo:wrap-option=\"" + wrap(cell) + "\"/></style:style>"
            + "<style:style style:name=\"Shared\" style:family=\"graphic\"><style:graphic-properties draw:fill=\"none\" draw:stroke=\"none\" fo:wrap-option=\"" + wrap(shape) + "\"/></style:style></office:automatic-styles>";
        var body = "<table:table xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" table:name=\"Shapes\"><table:table-row><table:table-cell table:style-name=\"Shared\" office:value-type=\"string\"><text:p>cell <draw:rect draw:style-name=\"Shared\" svg:width=\"2cm\" svg:height=\"2cm\"><text:p>label</text:p></draw:rect></text:p></table:table-cell></table:table-row></table:table>";
        using var input = SpreadsheetStyleTests.Package("", styles, body); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cellNode = SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "c").Single(); var document = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
        var format = document.Descendants(SpreadsheetPrintTests.S + "cellXfs").Elements().ElementAt(int.Parse((string?)cellNode.Attribute("s") ?? "0", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(cell ? "1" : "0", (string?)format.Element(SpreadsheetPrintTests.S + "alignment")?.Attribute("wrapText"));
        Assert.Equal(shape ? "square" : "none", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(SpreadsheetImageTests.A + "bodyPr").Single().Attribute("wrap"));
    }

    [Theory]
    [InlineData("rect")] [InlineData("ellipse")] [InlineData("line")] [InlineData("polygon")] [InlineData("polyline")] [InlineData("path")]
    public async Task RepeatedCellAnchorsUseOneTextPolicyAcrossPrimitiveKinds(string kind)
    {
        var coordinates = kind == "line" ? "svg:x1=\"0cm\" svg:y1=\"0cm\" svg:x2=\"2cm\" svg:y2=\"2cm\"" : "svg:width=\"2cm\" svg:height=\"2cm\"";
        if (kind is "polygon" or "polyline" or "path") { coordinates += " svg:viewBox=\"0 0 100 100\" " + (kind == "path" ? "svg:d=\"M0 0 C0 100 100 0 100 100\"" : "draw:points=\"0,0 100,100 100,0\""); }
        var element = "<draw:" + kind + " draw:style-name=\"Policy\" " + coordinates + "><text:p>label</text:p></draw:" + kind + ">";
        const string style = "<style:style style:name=\"Policy\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:graphic-properties fo:wrap-option=\"no-wrap\"/></style:style>";
        using var input = SpreadsheetShapeConversionTests.Source(element, style, true); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); Assert.Equal(4, xml.Root?.Elements(SpreadsheetImageTests.D + "oneCellAnchor").Count());
        Assert.All(xml.Descendants(SpreadsheetImageTests.A + "bodyPr"), p => Assert.Equal("none", (string?)p.Attribute("wrap"))); Assert.Equal(4, xml.Descendants(SpreadsheetImageTests.A + "bodyPr").Count());
    }
}

using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class NoteShadowFixture() : SemanticFeatureFixture("note-shadow.ods.xml", "features/note-shadow-expectations.json", ["notes", "content", "later"]);

public sealed class NoteShadowIntentTests(NoteShadowFixture fixture) : IClassFixture<NoteShadowFixture>
{
    [Theory]
    [InlineData("missing")] [InlineData("disabled")] [InlineData("default-off")] [InlineData("color")]
    [InlineData("opacity")] [InlineData("offset")] [InlineData("type")] [InlineData("matrix")]
    [InlineData("color-role")] [InlineData("hidden")] [InlineData("template")] [InlineData("duplicate")]
    [InlineData("live-vml")] [InlineData("later")]
    public Task ShadowMutationsFailThroughTheLiveNoteWhileCellsRemainIntact(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var v = SpreadsheetCommentTests.V;
            var part = mutation == "later" ? "xl/drawings/notes2.vml" : "xl/drawings/notes1.vml";
            var xml = SpreadsheetConversionTests.ReadXml(zip, part); var shapes = xml.Descendants(v + "shape").ToArray();
            var shape = shapes[mutation == "hidden" ? 1 : 0]; var effect = shape.Element(v + "shadow");
            if (mutation == "hidden") { shape.Add(new XElement(shapes[0].Element(v + "shadow") ?? throw new InvalidDataException())); }
            else
            {
                Assert.NotNull(effect);
                switch (mutation)
                {
                    case "missing": effect.Remove(); break;
                    case "disabled": effect.SetAttributeValue("on", "f"); break;
                    case "default-off": effect.Attribute("on")?.Remove(); break;
                    case "color": effect.SetAttributeValue("color", "#604020"); break;
                    case "opacity": effect.SetAttributeValue("opacity", "1"); break;
                    case "offset": case "live-vml": case "later": effect.SetAttributeValue("offset", "4pt,3pt"); break;
                    case "type": effect.SetAttributeValue("type", "double"); break;
                    case "matrix": effect.SetAttributeValue("matrix", "1,0,0,1,0,0"); break;
                    case "color-role": shape.SetAttributeValue("fillcolor", "#ffffe1"); break;
                    case "template": xml.Descendants(v + "shapetype").Single().Add(new XElement(effect)); break;
                    case "duplicate": shape.Add(new XElement(effect)); break;
                }
            }
            if (mutation == "live-vml")
            {
                // Leave the old, correct part present; redirect the actual worksheet binding.
                part = "xl/drawings/changed-note.vml";
                var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
                var original = types.Root?.Elements().Single(e => (string?)e.Attribute("PartName") == "/xl/drawings/notes1.vml") ?? throw new InvalidDataException();
                var type = new XElement(original); type.SetAttributeValue("PartName", "/" + part); types.Root?.Add(type);
                Save(zip, "[Content_Types].xml", types);
                var rels = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/_rels/sheet1.xml.rels");
                rels.Root?.Elements().Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/vmlDrawing", StringComparison.Ordinal) == true).SetAttributeValue("Target", "../drawings/changed-note.vml");
                Save(zip, "xl/worksheets/_rels/sheet1.xml.rels", rels);
            }
            Save(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "notes"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "later"));
    });

    [Fact]
    public Task CellLossFailsCellIntentWithoutChangingNoteIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetPrintTests.Sheet(zip); xml.Descendants(SpreadsheetPrintTests.S + "t").First().Value = "changed cell";
            Save(zip, "xl/worksheets/sheet1.xml", new XDocument(xml));
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "notes"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentPhysicalUnitsOpacityAndBooleansPreserveIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetCommentTests.Shapes(zip); var effect = xml.Descendants(SpreadsheetCommentTests.V + "shadow").First();
            effect.SetAttributeValue("offset", "0.25pc,4pt");
            effect.SetAttributeValue("opacity", "75%"); effect.SetAttributeValue("on", "True"); effect.Attribute("type")?.Remove();
            Save(zip, "xl/drawings/notes1.vml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "notes"));
    });

    private static void Save(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

public sealed class SpreadsheetNoteShadowTests
{
    internal const string Properties = "draw:shadow=\"visible\" draw:shadow-color=\"#204060\" draw:shadow-opacity=\"75%\" draw:shadow-offset-x=\"3pt\" draw:shadow-offset-y=\"4pt\"";
    internal const string Style = "<style:style xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" style:name=\"Shadow\" style:family=\"graphic\"><style:graphic-properties " + Properties + "/></style:style>";

    [Theory]
    [InlineData("draw:shadow-color=\"#204060\"")]
    [InlineData("draw:shadow-offset-x=\"3pt\"")]
    [InlineData("draw:shadow-offset-y=\"4pt\"")]
    public async Task IncompleteVisibleShadowRequiresDiagnosedOmissionWithoutLosingNote(string omitted)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(Style.Replace(omitted, "", StringComparison.Ordinal), false);
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
                Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            }
            else
            {
                await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
                await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                Assert.Empty(SpreadsheetCommentTests.Shapes(zip).Descendants(SpreadsheetCommentTests.V + "shadow"));
                Assert.Equal("Keep note", string.Concat(SpreadsheetCommentTests.Notes(zip).Descendants(SpreadsheetCommentTests.S + "t").Select(e => e.Value)));
            }
            Assert.Contains(sink.Diagnostics, d => d.Message.Contains("shadow", StringComparison.OrdinalIgnoreCase)); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task RepeatedHiddenNotesRetainIndependentPlacementsAndDefaultShadowOpacity()
    {
        using var input = Source(Style.Replace("draw:shadow-opacity=\"75%\"", "", StringComparison.Ordinal), true);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(new[] { "A1", "B1", "A2", "B2" }, SpreadsheetCommentTests.Notes(zip).Descendants(SpreadsheetCommentTests.S + "comment").Select(e => (string?)e.Attribute("ref")));
        var xml = SpreadsheetCommentTests.Shapes(zip); Assert.Empty(xml.Descendants(SpreadsheetCommentTests.X + "Visible"));
        Assert.Equal(4, xml.Descendants(SpreadsheetCommentTests.V + "shadow").Count());
        Assert.All(xml.Descendants(SpreadsheetCommentTests.V + "shadow"), e => Assert.Equal("1", (string?)e.Attribute("opacity")));
    }

    private static MemoryStream Source(string style, bool repeat) => SpreadsheetCommentTests.Source(
        SpreadsheetCommentTests.Note("<dc:creator>Ada</dc:creator><text:p>Keep note</text:p>", "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" draw:style-name=\"Shadow\""), style,
        repeat ? "table:number-rows-repeated=\"2\"" : "", repeat ? "table:number-columns-repeated=\"2\"" : "");
}

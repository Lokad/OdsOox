using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetCommentIntentTests
{
    [Fact]
    public async Task AuthoredNotesRetainEveryCellBodyAuthorStyleAndBinding()
    { await WithFixture((path, expectations) => Assert.Empty(ContentExpectations.Check(path, expectations, "comments"))); }

    [Theory]
    [InlineData("author")]
    [InlineData("author-binding")]
    [InlineData("cell")]
    [InlineData("text")]
    [InlineData("literal")]
    [InlineData("bold")]
    [InlineData("color")]
    [InlineData("font")]
    [InlineData("visibility")]
    [InlineData("geometry")]
    [InlineData("vml-cell")]
    [InlineData("empty-note")]
    [InlineData("note-target")]
    [InlineData("vml-target")]
    public async Task SchemaValidCommentMutationsFailIndependentLiveIntent(string mutation)
    {
        await WithFixture((path, expectations) =>
        {
            var s = SpreadsheetCommentTests.S; var v = SpreadsheetCommentTests.V; var x = SpreadsheetCommentTests.X;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var notes = SpreadsheetCommentTests.Notes(zip); var vml = SpreadsheetCommentTests.Shapes(zip);
                var first = notes.Descendants(s + "comment").First(); var shape = vml.Descendants(v + "shape").First();
                switch (mutation)
                {
                    case "author": notes.Descendants(s + "author").First().Value = "Changed"; break;
                    case "author-binding": first.SetAttributeValue("authorId", "1"); break;
                    case "cell": first.SetAttributeValue("ref", "D1"); break;
                    case "text": first.Descendants(s + "t").First().Value = "Changed"; break;
                    case "literal":
                        var literal = first.Descendants(s + "t").First(e => e.Value.Contains("_x005F_", StringComparison.Ordinal)); literal.Value = literal.Value.Replace("_x005F_x0041_", "_x0041_", StringComparison.Ordinal); break;
                    case "bold": first.Descendants(s + "b").Single(e => (string?)e.Attribute("val") == "1").SetAttributeValue("val", "0"); break;
                    case "color": first.Descendants(s + "color").First().SetAttributeValue("rgb", "FF000000"); break;
                    case "font": first.Descendants(s + "rFont").First().SetAttributeValue("val", "Calibri"); break;
                    case "visibility": shape.Descendants(x + "Visible").Single().Remove(); shape.SetAttributeValue("style", ((string?)shape.Attribute("style"))?.Replace("visibility:visible", "visibility:hidden", StringComparison.Ordinal)); break;
                    case "geometry": shape.SetAttributeValue("style", ((string?)shape.Attribute("style"))?.Replace("width:144pt", "width:145pt", StringComparison.Ordinal)); break;
                    case "vml-cell": shape.Descendants(x + "Column").Single().Value = "3"; break;
                    case "empty-note": notes.Descendants(s + "comment").Last().Remove(); vml.Descendants(v + "shape").Last().Remove(); break;
                    case "note-target":
                        first.Descendants(s + "t").First().Value = "Changed"; Alternate("xl/comments1.xml", "xl/alternate-comments.xml", notes, "comments"); break;
                    default:
                        shape.SetAttributeValue("style", ((string?)shape.Attribute("style"))?.Replace("width:144pt", "width:145pt", StringComparison.Ordinal));
                        Alternate("xl/drawings/notes1.vml", "xl/drawings/alternate.vml", vml, "vmlDrawing"); break;
                }
                if (mutation != "note-target") { Write("xl/comments1.xml", notes); }
                if (mutation != "vml-target") { Write("xl/drawings/notes1.vml", vml); }

                void Alternate(string original, string alternate, XDocument doc, string kind)
                {
                    XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships"; XNamespace c = "http://schemas.openxmlformats.org/package/2006/content-types";
                    var links = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/_rels/sheet1.xml.rels");
                    links.Root?.Elements(p + "Relationship").Single(e => ((string?)e.Attribute("Type"))?.EndsWith("/" + kind, StringComparison.Ordinal) == true).SetAttributeValue("Target", "../" + alternate["xl/".Length..]);
                    Write("xl/worksheets/_rels/sheet1.xml.rels", links);
                    var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
                    var mime = types.Root?.Elements(c + "Override").Single(e => (string?)e.Attribute("PartName") == "/" + original).Attribute("ContentType")?.Value ?? "";
                    types.Root?.Add(new XElement(c + "Override", new XAttribute("PartName", "/" + alternate), new XAttribute("ContentType", mime))); Write("[Content_Types].xml", types); Write(alternate, doc);
                }
                void Write(string name, XDocument doc) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); doc.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expectations, "comments"));
        });
    }

    [Fact]
    public async Task EquivalentRunSplitsAuthorOrderAndLexicalVisibilityPreserveIntent()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var s = SpreadsheetCommentTests.S; var notes = SpreadsheetCommentTests.Notes(zip);
                var authors = notes.Descendants(s + "author").ToArray(); foreach (var author in authors) { author.Remove(); }
                notes.Root?.Element(s + "authors")?.Add(authors.Reverse());
                foreach (var note in notes.Descendants(s + "comment")) { note.SetAttributeValue("authorId", authors.Length - 1 - (int?)note.Attribute("authorId")); }
                var firstRun = notes.Descendants(s + "r").First(); var copy = new XElement(firstRun);
                firstRun.Element(s + "t")?.SetValue("Fi"); copy.Element(s + "t")?.SetValue("rst "); firstRun.AddAfterSelf(copy);
                zip.GetEntry("xl/comments1.xml")?.Delete(); using var stream = zip.CreateEntry("xl/comments1.xml").Open(); notes.Save(stream);
            }
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var vml = SpreadsheetCommentTests.Shapes(zip);
                foreach (var visible in vml.Descendants(SpreadsheetCommentTests.X + "Visible")) { visible.Value = "True"; }
                zip.GetEntry("xl/drawings/notes1.vml")?.Delete(); using var stream = zip.CreateEntry("xl/drawings/notes1.vml").Open(); vml.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "comments"));
        });
    }

    private static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "comments.ods.xml"), source); using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            var expectations = Path.Combine(fixtures, "expectations.json"); Assert.Empty(ContentExpectations.Check(target, expectations, "comments-other")); verify(target, expectations);
        }
        finally { File.Delete(source); File.Delete(target); }
    }
}

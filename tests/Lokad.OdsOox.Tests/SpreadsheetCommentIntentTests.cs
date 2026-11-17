using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetCommentIntentTests(SpreadsheetCommentIntentFixture fixture) : IClassFixture<SpreadsheetCommentIntentFixture>
{
    [Fact]
    public async Task AuthoredNotesRetainEveryCellBodyAuthorStyleAndBinding()
    { await fixture.WithCopyAsync((path, expectations) => Assert.Empty(ContentExpectations.Check(path, expectations, "comments"))); }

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
        await fixture.WithCopyAsync((path, expectations) =>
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
                        first.Descendants(s + "t").First().Value = "Changed"; NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", "xl/comments1.xml", "xl/alternate-comments.xml", "comments", notes); break;
                    default:
                        shape.SetAttributeValue("style", ((string?)shape.Attribute("style"))?.Replace("width:144pt", "width:145pt", StringComparison.Ordinal));
                        NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", "xl/drawings/notes1.vml", "xl/drawings/alternate.vml", "vmlDrawing", vml); break;
                }
                if (mutation != "note-target") { Write("xl/comments1.xml", notes); }
                if (mutation != "vml-target") { Write("xl/drawings/notes1.vml", vml); }

                void Write(string name, XDocument doc) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); doc.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expectations, "comments"));
        });
    }

    [Fact]
    public async Task EquivalentRunSplitsAuthorOrderAndLexicalVisibilityPreserveIntent()
    {
        await fixture.WithCopyAsync((path, expectations) =>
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
}

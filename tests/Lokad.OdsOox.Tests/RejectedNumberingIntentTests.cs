using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class RejectedNumberingIntentTests
{
    [Fact]
    public async Task RejectedNumberingUsesLiveLevelsAndSurvivingParagraphMarks()
    {
        const string styles = """
            <office:styles><text:list-style style:name="N">
            <text:list-level-style-number text:level="1" style:num-format="1" style:num-suffix="."/>
            <text:list-level-style-number text:level="2" style:num-format="1" style:num-suffix="."/>
            </text:list-style></office:styles>
            """;
        const string body = """
            <text:p>Lead</text:p><text:list text:style-name="N">
            <text:list-item text:start-value="4"><text:p>First item</text:p></text:list-item>
            <text:list-item><text:p>Middle item</text:p></text:list-item>
            <text:list-item><text:p>Last item</text:p></text:list-item>
            </text:list><text:p>Tail</text:p>
            """;
        using var source = Package(body, "", styles);
        var plain = await ConvertBytes(source);
        await DocumentOutputAssertions.Inspect(plain, path =>
        {
            string[] fullText = ["Lead", "First item", "Middle item", "Last item", "Tail"];
            string[] shortText = ["Lead", "First item", "Last item", "Tail"];
            string?[] fullLabels = [null, "4.", "5.", "6.", null];
            string?[] shortLabels = [null, "4.", "5.", null];
            var expectations = path + ".json";
            try
            {
                WriteRevision(path, "del", reviseRun: true);
                var deletion = new { tracking = false, accepted = shortText, rejected = fullText };
                var deletionNumbering = new { deletion.tracking, deletion.accepted, deletion.rejected, rejectedNumbering = fullLabels };
                File.WriteAllText(expectations, JsonSerializer.Serialize(new { documents = new
                {
                    current = new { paragraphs = shortText, numberedItems = 3 },
                    history = new { revisions = deletion },
                    rejectedNumbering = new { revisions = deletionNumbering }
                } }));
                Check("current", "history", "rejectedNumbering");
                var history = JsonSerializer.Serialize(DocumentRevisionHistory.Read(path));
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    const string part = "word/document.xml";
                    var document = Read(zip, part);
                    Assert.Single(MarkedParagraph(document).Descendants(W + "ilvl")).SetAttributeValue(W + "val", "1");
                    NativeDocumentMutation.RedirectRelatedPart(zip, "", part, "word/live-document.xml", "officeDocument", document);
                }
                Assert.Empty(TargetValidation.Validate(path));
                Assert.Equal(history, JsonSerializer.Serialize(DocumentRevisionHistory.Read(path)));
                Check("current", "history");
                Assert.Equal("Rejected paragraph numbering labels differ.", Assert.Single(ContentExpectations.Check(path, expectations, "rejectedNumbering")));

                File.WriteAllBytes(path, plain);
                WriteRevision(path, "ins", reviseRun: true);
                Assert.Equal(fullLabels, DocumentNumbering.Labels(path));
                Assert.Empty(DocumentRevisionHistory.Check(path, JsonSerializer.SerializeToElement(new
                {
                    tracking = false, accepted = fullText, rejected = shortText, rejectedNumbering = shortLabels
                })));

                File.WriteAllBytes(path, plain);
                WriteRevision(path, "ins", reviseRun: false);
                var joined = new[] { "Lead", "First item", "Middle itemLast item", "Tail" };
                Assert.Equal(joined, DocumentRevisionHistory.Read(path).RejectedParagraphs);
                Assert.Equal("Rejected numbering requires surviving main-body paragraph marks without boundary synthesis or numbering revisions.",
                    Assert.Single(DocumentRevisionHistory.Check(path, JsonSerializer.SerializeToElement(new
                    {
                        tracking = false, accepted = fullText, rejected = joined, rejectedNumbering = shortLabels
                    }))));
            }
            finally { File.Delete(expectations); }

            void Check(params string[] intents)
            {
                foreach (var intent in intents) { Assert.Empty(ContentExpectations.Check(path, expectations, intent)); }
            }
        });
    }

    private static void WriteRevision(string path, string kind, bool reviseRun)
    {
        const string part = "word/document.xml";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = Read(zip, part);
            var paragraph = MarkedParagraph(document);
            Assert.IsType<XElement>(paragraph.Element(W + "pPr")).Add(new XElement(W + "rPr", Revision(0)));
            if (reviseRun)
            {
                var run = Assert.IsType<XElement>(paragraph.Element(W + "r"));
                if (kind == "del") { Assert.IsType<XElement>(run.Element(W + "t")).Name = W + "delText"; }
                var revision = Revision(1);
                run.ReplaceWith(revision);
                revision.Add(run);
            }
            Assert.IsType<ZipArchiveEntry>(zip.GetEntry(part)).Delete();
            using var stream = zip.CreateEntry(part).Open();
            document.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path));

        XElement Revision(int id) => new(W + kind, new XAttribute(W + "id", id), new XAttribute(W + "author", "Avery"));
    }

    private static XElement MarkedParagraph(XDocument document)
        => document.Descendants(W + "p").Single(p => p.Value == "Middle item");
}

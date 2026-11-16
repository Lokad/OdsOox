using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetSvgFixture() : SemanticFeatureFixture("svg-images.ods.xml", "features/svg-images-expectations.json", ["content", "pictures"]) { }
public sealed class DocumentSvgFixture() : SemanticFeatureFixture("svg-images.odt.xml", "features/svg-images-expectations.json", ["content", "pictures"]) { }

public sealed class SvgImageIntentTests(SpreadsheetSvgFixture sheet, DocumentSvgFixture text)
    : IClassFixture<SpreadsheetSvgFixture>, IClassFixture<DocumentSvgFixture>
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace V = "http://schemas.microsoft.com/office/drawing/2016/SVG/main";
    private SemanticFeatureFixture Fixture(bool document) => document ? text : sheet;

    public static TheoryData<bool, string> Mutations
    {
        get
        {
            var cases = new TheoryData<bool, string>();
            foreach (var document in new[] { false, true })
            {
                foreach (var mutation in new[] { "primary", "fallback", "no-fallback", "extension", "namespace", "raster-first", "opacity", "mirror", "extent", "title", "relationship", "media-type", "retained-payload" })
                { cases.Add(document, mutation); }
            }
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Mutations))]
    public async Task SchemaValidImageChangesFailPicturesWhileOriginalScalarContentSurvives(bool document, string mutation)
    {
        await Fixture(document).WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = document ? "word/document.xml" : "xl/drawings/drawing1.xml";
                var xml = SpreadsheetConversionTests.ReadXml(zip, part);
                var blips = xml.Descendants(A + "blip").ToArray(); var first = blips[0];
                var vector = first.Descendants(V + "svgBlip").Single();
                switch (mutation)
                {
                    case "primary": vector.SetAttributeValue(R + "embed", blips[2].Descendants(V + "svgBlip").Single().Attribute(R + "embed")?.Value); break;
                    case "fallback": first.SetAttributeValue(R + "embed", blips[1].Attribute(R + "embed")?.Value); break;
                    case "no-fallback": first.Attribute(R + "embed")?.Remove(); break;
                    case "extension": vector.Parent?.SetAttributeValue("uri", "{00000000-0000-0000-0000-000000000000}"); break;
                    case "namespace": vector.Name = XName.Get("svgBlip", "https://example.invalid/other"); break;
                    case "raster-first": blips[3].Add(new XElement(first.Element(A + "extLst") ?? throw new InvalidDataException())); break;
                    case "opacity": blips[1].Element(A + "alphaModFix")?.SetAttributeValue("amt", "25000"); break;
                    case "mirror": xml.Descendants(A + "xfrm").First(e => e.Attribute("flipH") is not null).SetAttributeValue("flipH", "0"); break;
                    case "extent": xml.Descendants().First(e => e.Name.LocalName == "ext" && e.Attribute("cx") is not null).SetAttributeValue("cx", "100"); break;
                    case "title": xml.Descendants().First(e => (string?)e.Attribute("name") == "Small").SetAttributeValue("title", "Changed"); break;
                    case "relationship":
                        var linksPart = document ? "word/_rels/document.xml.rels" : "xl/drawings/_rels/drawing1.xml.rels";
                        var links = SpreadsheetConversionTests.ReadXml(zip, linksPart);
                        links.Root?.Elements().Single(e => (string?)e.Attribute("Id") == (string?)vector.Attribute(R + "embed")).SetAttributeValue("Type", R.NamespaceName + "/hyperlink");
                        Write(zip, linksPart, links); break;
                    case "media-type":
                        var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
                        types.Root?.Elements().First(e => ((string?)e.Attribute("PartName"))?.EndsWith(".svg", StringComparison.Ordinal) == true).SetAttributeValue("ContentType", "image/jpeg");
                        Write(zip, "[Content_Types].xml", types); break;
                    default:
                        var media = zip.Entries.First(e => e.FullName.EndsWith(".svg", StringComparison.Ordinal)); var name = media.FullName;
                        string original; using (var reader = new StreamReader(media.Open(), Encoding.UTF8)) { original = reader.ReadToEnd(); }
                        media.Delete(); using (var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) { writer.Write(original.Replace("#E03020", "#FF00FF", StringComparison.Ordinal)); }
                        break;
                }
                Write(zip, part, xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "pictures"));
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ScalarEditsFailContentWithoutChangingIndependentPictureIntent(bool document)
    {
        await Fixture(document).WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = document ? "word/document.xml" : "xl/worksheets/sheet1.xml";
                var xml = SpreadsheetConversionTests.ReadXml(zip, part);
                xml.Descendants().First(e => e.Name.LocalName == "t" && e.Value == (document ? "SVG pictures" : "KEEP")).Value = "Edited";
                Write(zip, part, xml);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
            Assert.Empty(ContentExpectations.Check(path, expected, "pictures"));
        });
    }

    [Theory]
    [InlineData("header", "Header", 0, 5)] [InlineData("footnotes", "Note", 2, 13)]
    public async Task SecondaryStoriesUseTheirOwnLiveSvgAndFallbackRelationships(string kind, string name, int paragraph, int offset)
    {
        await text.WithCopyAsync((path, expected) =>
        {
            string story;
            using (var zip = ZipFile.OpenRead(path))
            {
                var errors = new List<string>(); var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true) ?? throw new InvalidDataException();
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var id = kind == "header" ? (string?)SpreadsheetConversionTests.ReadXml(zip, main).Descendants(w + "headerReference").First().Attribute(R + "id") : null;
                story = DocumentPackage.RelatedPart(zip, main, kind, id, errors, true) ?? throw new InvalidDataException(); Assert.Empty(errors);
            }
            var original = DocumentPictures.Read(path, story); Assert.Empty(original.Errors); var image = Assert.Single(original.Placements);
            Assert.Equal(name, image.Name); Assert.Equal(paragraph, image.Paragraph); Assert.Equal(offset, image.Offset);
            Assert.Equal("image/svg+xml", image.Media); Assert.Equal(457200, image.Width); Assert.Equal(228600, image.Height);
            var asset = Path.Combine(AppContext.BaseDirectory, "fixtures/features/svg-images.odt.parts/Pictures");
            Assert.Equal(SvgImageTests.Hash(File.ReadAllBytes(Path.Combine(asset, "vector.svg"))), image.Sha256);
            Assert.Equal(new PicturePart("image/png", SvgImageTests.Hash(File.ReadAllBytes(Path.Combine(asset, "large.png")))), image.Fallback);
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetConversionTests.ReadXml(zip, story); xml.Descendants(V + "svgBlip").Single().SetAttributeValue(R + "embed", "missing"); Write(zip, story, xml);
            }
            Assert.NotEmpty(DocumentPictures.Read(path, story).Errors);
            Assert.Empty(ContentExpectations.Check(path, expected, "pictures")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        });
    }

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

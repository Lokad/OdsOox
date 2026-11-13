using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentIndexIntentTests
{
    [Fact]
    public async Task AuthoredIndexesPreserveGenerationStaleCachesHeadingLevelsAndDestinations()
        => await WithFixture((path, expectations) => Assert.Empty(ContentExpectations.Check(path, expectations, "indexes")));

    [Theory]
    [InlineData("level")]
    [InlineData("operation")]
    [InlineData("applied-levels")]
    [InlineData("hyperlinks")]
    [InlineData("extra-selector")]
    [InlineData("dirty")]
    [InlineData("lock")]
    [InlineData("cache-without-field")]
    [InlineData("ending")]
    [InlineData("title")]
    [InlineData("target")]
    [InlineData("heading")]
    [InlineData("name")]
    [InlineData("live-target")]
    [InlineData("bold")]
    [InlineData("color")]
    [InlineData("live-color")]
    public async Task SchemaValidGenerationCacheAndTargetMutationsFailLiveIntent(string mutation)
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var doc = Read(zip, "word/document.xml"); var code = doc.Descendants(W + "instrText").First(); var begin = doc.Descendants(W + "fldChar").First();
                switch (mutation)
                {
                    case "level": code.Value = code.Value.Replace("1-2", "1-3", StringComparison.Ordinal); break;
                    case "operation": code.Value = " PAGE "; break;
                    case "applied-levels": code.Value = code.Value.Replace("\\u", "", StringComparison.Ordinal); break;
                    case "hyperlinks": code.Value = code.Value.Replace("\\h", "", StringComparison.Ordinal); break;
                    case "extra-selector": code.Value += " \\f Marks"; break;
                    case "dirty": begin.SetAttributeValue(W + "dirty", "1"); break;
                    case "lock": begin.SetAttributeValue(W + "fldLock", "1"); break;
                    case "cache-without-field":
                        doc.Descendants(W + "t").First(t => t.Value == "Cached details").Value = "Changed details";
                        doc.Descendants(W + "fldChar").Remove(); doc.Descendants(W + "instrText").Remove(); break;
                    case "ending":
                        var end = doc.Descendants(W + "fldChar").First(f => (string?)f.Attribute(W + "fldCharType") == "end").Parent;
                        end?.Remove(); doc.Descendants(W + "p").ElementAt(4).Add(end); break;
                    case "title": doc.Descendants(W + "t").First(t => t.Value.StartsWith("Saved contents", StringComparison.Ordinal)).Value = "Changed title"; break;
                    case "target": doc.Descendants(W + "hyperlink").Single().SetAttributeValue(W + "anchor", "ContentsTitle"); break;
                    case "heading": doc.Descendants(W + "outlineLvl").First().SetAttributeValue(W + "val", "2"); break;
                    case "name": doc.Descendants(W + "bookmarkStart").First(b => (string?)b.Attribute(W + "name") == "Contents").SetAttributeValue(W + "name", "Changed"); break;
                    case "live-target":
                        var live = new XDocument(doc); live.Descendants(W + "instrText").First().Value = " TOC \\o \"1-3\" \\u \\h ";
                        MakeLive(zip, live); break;
                    case "bold": doc.Descendants(W + "t").Single(t => t.Value == "Cached details").Parent?.Element(W + "rPr")?.Element(W + "b")?.SetAttributeValue(W + "val", "0"); break;
                    case "color": doc.Descendants(W + "t").Single(t => t.Value == "Cached details").Parent?.Element(W + "rPr")?.Element(W + "color")?.SetAttributeValue(W + "val", "FF0000"); break;
                    case "live-color":
                        var colored = new XDocument(doc); colored.Descendants(W + "t").Single(t => t.Value == "Cached details").Parent?.Element(W + "rPr")?.Element(W + "color")?.SetAttributeValue(W + "val", "FF0000");
                        MakeLive(zip, colored); break;
                }
                Replace(zip, "word/document.xml", doc);
            }
            Assert.Empty(TargetValidation.Validate(path)); var errors = ContentExpectations.Check(path, expectations, "indexes"); Assert.NotEmpty(errors);
            if (mutation == "cache-without-field") { Assert.Contains("Live index document text/order/whitespace differs.", errors); }
        });
    }

    [Fact]
    public async Task EquivalentFlagSpellingsSwitchOrderSplitInstructionsAndLivePartsPass()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var doc = Read(zip, "word/document.xml");
                foreach (var code in doc.Descendants(W + "instrText").ToArray())
                {
                    var level = code.Value.Contains("1-2", StringComparison.Ordinal) ? "02" : "01";
                    code.Value = " toc \\H \\u \\o \"01-" + level + "\" \\* MERGEFORMAT ";
                    var text = code.Value; code.Value = text[..8]; code.Parent?.AddAfterSelf(new XElement(W + "r", new XElement(W + "instrText", text[8..])));
                }
                foreach (var begin in doc.Descendants(W + "fldChar").Where(f => (string?)f.Attribute(W + "fldCharType") == "begin"))
                { begin.SetAttributeValue(W + "fldLock", "false"); begin.SetAttributeValue(W + "dirty", "off"); }
                var textNode = doc.Descendants(W + "t").Single(t => t.Value == "Cached details");
                var second = new XElement(textNode.Parent ?? throw new InvalidDataException("Missing cached run."));
                textNode.Value = "Cached "; second.Element(W + "t")?.SetValue("details"); textNode.Parent?.AddAfterSelf(second);
                var styles = Read(zip, "word/styles.xml"); var heading = doc.Descendants(W + "p").ElementAt(4).Element(W + "pPr");
                var levelProperty = heading?.Element(W + "outlineLvl");
                if (levelProperty is not null)
                {
                    levelProperty.Remove(); styles.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", "NativeHeading"),
                        new XElement(W + "name", new XAttribute(W + "val", "Native heading")), new XElement(W + "pPr", levelProperty)));
                    heading?.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", "NativeHeading"))); Replace(zip, "word/styles.xml", styles);
                }
                MakeLive(zip, doc);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "indexes"));
        });
    }

    private static void MakeLive(ZipArchive zip, XDocument document)
    {
        XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships"; XNamespace c = "http://schemas.openxmlformats.org/package/2006/content-types";
        Replace(zip, "word/live.xml", document); Replace(zip, "word/_rels/live.xml.rels", Read(zip, "word/_rels/document.xml.rels"));
        var rels = Read(zip, "_rels/.rels"); rels.Descendants(p + "Relationship").Single(r => ((string?)r.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).SetAttributeValue("Target", "word/live.xml");
        Replace(zip, "_rels/.rels", rels); var types = Read(zip, "[Content_Types].xml");
        types.Root?.Add(new XElement(c + "Override", new XAttribute("PartName", "/word/live.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")));
        Replace(zip, "[Content_Types].xml", types);
    }

    [Fact]
    public async Task BuiltInHeadingBindingsExpressEquivalentSelectionWithoutTheAppliedOutlineSwitch()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var doc = Read(zip, "word/document.xml"); var styles = Read(zip, "word/styles.xml");
                for (var level = 1; level <= 3; level++)
                {
                    var paragraph = doc.Descendants(W + "p").ElementAt(level + 3).Element(W + "pPr"); paragraph?.Element(W + "outlineLvl")?.Remove();
                    paragraph?.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", "Heading" + level)));
                    styles.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", "Heading" + level),
                        new XElement(W + "name", new XAttribute(W + "val", "heading " + level)), new XElement(W + "pPr", new XElement(W + "outlineLvl", new XAttribute(W + "val", level - 1)))));
                }
                foreach (var instruction in doc.Descendants(W + "instrText")) { instruction.Value = instruction.Value.Replace("\\u", "", StringComparison.Ordinal); }
                Replace(zip, "word/document.xml", doc); Replace(zip, "word/styles.xml", styles);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "indexes"));
            var qualified = File.ReadAllBytes(path);
            foreach (var mutation in new[] { "changed-heading", "extra-builtin-body" })
            {
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    var doc = Read(zip, "word/document.xml");
                    if (mutation == "changed-heading") { doc.Descendants(W + "p").ElementAt(5).Element(W + "pPr")?.Element(W + "pStyle")?.SetAttributeValue(W + "val", "Heading3"); }
                    else
                    {
                        var paragraph = doc.Descendants(W + "p").First().Element(W + "pPr");
                        paragraph?.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", "Heading1")));
                        paragraph?.Add(new XElement(W + "outlineLvl", new XAttribute(W + "val", "9")));
                    }
                    Replace(zip, "word/document.xml", doc);
                }
                Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expectations, "indexes"));
                File.WriteAllBytes(path, qualified);
            }
        });
    }

    private static void Replace(ZipArchive zip, string part, XDocument document)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }

    private static async Task WithFixture(Action<string, string> inspect)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt"); var target = Path.ChangeExtension(source, ".docx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "indexes.odt.xml"), source);
            using var input = File.OpenRead(source); await File.WriteAllBytesAsync(target, await ConvertBytes(input));
            Assert.Empty(TargetValidation.Validate(target)); inspect(target, Path.Combine(fixtures, "expectations.json"));
        }
        finally { File.Delete(source); File.Delete(target); }
    }
}

using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TableCascadeIntentFixture() : SemanticFeatureFixture("table-cascade.odt.xml",
    "features/expectations.json", ["table-cascade"]);

public sealed class TextDocumentTableCascadeIntentTests(TableCascadeIntentFixture fixture) : IClassFixture<TableCascadeIntentFixture>
{
    private const string Document = "word/document.xml";
    private const string Styles = "word/styles.xml";
    private const string FontColor = "Table-format fixture font color differs.";

    [Theory]
    [InlineData("color")]
    [InlineData("italic")]
    [InlineData("size")]
    [InlineData("underline")]
    [InlineData("strike")]
    [InlineData("reset")]
    [InlineData("border")]
    [InlineData("fill")]
    [InlineData("text")]
    [InlineData("live-document")]
    [InlineData("live-style")]
    public Task ValidSchemaFormattingAndLiveBindingChangesFailIndependentIntent(string mutation)
        => fixture.WithCopyAsync((path, expected) =>
        {
            if (mutation is "live-document" or "live-style")
            {
                CheckRedirectedColor(path, expected, mutation == "live-style");
                return;
            }

            IReadOnlyList<string> diagnostics;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var document = ReadXml(zip, Document);
                var cells = document.Descendants(W + "tc").ToArray();
                var first = FirstTextRun(cells[0]);
                var font = first.Element(W + "rPr") ?? throw new InvalidDataException();
                diagnostics = mutation switch
                {
                    "color" => Change(font.Element(W + "color"), "val", "CC0000", FontColor),
                    "italic" => Change(font.Element(W + "i"), "val", "0", "Table-format fixture font weight/slant differs."),
                    "size" => Change(font.Element(W + "sz"), "val", "24", "Table-format fixture font size differs."),
                    "underline" => Change(font.Element(W + "u"), "val", "single", "Unexpected table-format fixture text decoration."),
                    "strike" => Change(font.Element(W + "strike"), "val", "1", "Unexpected table-format fixture text decoration."),
                    "reset" => Change(FirstTextRun(cells[2]).Element(W + "rPr")?.Element(W + "b"),
                        "val", "1", "Table-format fixture font weight/slant differs."),
                    "border" => Change(cells[0].Element(W + "tcPr")?.Element(W + "tcBorders")?.Element(W + "left"),
                        "color", "ABCDEF", "Table-format fixture left border differs."),
                    "fill" => Change(cells[2].Element(W + "tcPr")?.Element(W + "shd"),
                        "fill", "FF0000", "Table-format fixture fill differs."),
                    "text" => ChangeText(first.Element(W + "t")),
                    _ => throw new ArgumentOutOfRangeException(nameof(mutation))
                };
                WriteXml(zip, Document, document);
            }
            Check(path, expected, diagnostics);
        });

    [Fact]
    public Task ParagraphStyleColorSplitRunsAndEquivalentFlagsPreserveIntent()
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var document = ReadXml(zip, Document);
                var cell = document.Descendants(W + "tc").First();
                var run = FirstTextRun(cell);
                BindColor(zip, run);
                var text = run.Element(W + "t") ?? throw new InvalidDataException();
                var value = text.Value;
                text.Value = value[..4];
                var extra = new XElement(run);
                extra.Element(W + "t")?.SetValue(value[4..]);
                run.AddAfterSelf(extra);
                foreach (var node in document.Descendants().Where(n => n.Name == W + "b" || n.Name == W + "i"))
                { node.SetAttributeValue(W + "val", (string?)node.Attribute(W + "val") == "1" ? "true" : "false"); }
                cell.Element(W + "tcPr")?.AddFirst(new XElement(W + "gridSpan", new XAttribute(W + "val", "1")));
                WriteXml(zip, Document, document);
            }
            Check(path, expected, []);
        });

    private static void CheckRedirectedColor(string path, string expected, bool style)
    {
        if (style)
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            var document = ReadXml(zip, Document);
            BindColor(zip, FirstTextRun(document.Descendants(W + "tc").First()));
            WriteXml(zip, Document, document);
        }
        Check(path, expected, []);

        var owner = style ? Document : "";
        var original = style ? Styles : Document;
        var active = style ? "word/live-styles.xml" : "word/live.xml";
        var kind = style ? "styles" : "officeDocument";
        var relationships = style ? "word/_rels/document.xml.rels" : "_rels/.rels";
        byte[] canonicalDocument, canonicalStyles, originalRelationships, alteredPart;
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            canonicalDocument = ReadBytes(zip, Document);
            canonicalStyles = ReadBytes(zip, Styles);
            originalRelationships = ReadBytes(zip, relationships);
            var replacement = ReadXml(zip, original);
            var color = style
                ? replacement.Descendants(W + "style").Single(s => (string?)s.Attribute(W + "styleId") == "Binding").Descendants(W + "color").Single()
                : FirstTextRun(replacement.Descendants(W + "tc").First()).Element(W + "rPr")?.Element(W + "color");
            Change(color, "val", "CC0000", FontColor);
            NativeDocumentMutation.RedirectRelatedPart(zip, owner, original, active, kind, replacement);
            alteredPart = ReadBytes(zip, active);
        }
        Check(path, expected, [FontColor]);

        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            Assert.Equal(canonicalDocument, ReadBytes(zip, Document));
            Assert.Equal(canonicalStyles, ReadBytes(zip, Styles));
            using var entry = Replace(zip, relationships);
            entry.Write(originalRelationships);
        }
        // The corruption still exists. Rebinding only the relationship must restore canonical intent.
        Check(path, expected, []);
        using var restored = ZipFile.OpenRead(path);
        Assert.Equal(alteredPart, ReadBytes(restored, active));
    }

    private static IReadOnlyList<string> Change(XElement? node, string attribute, string value, string diagnostic)
    {
        Assert.NotNull(node);
        var original = Assert.IsType<XAttribute>(node.Attribute(W + attribute));
        Assert.NotEqual(value, original.Value);
        original.Value = value;
        return [diagnostic];
    }

    private static IReadOnlyList<string> ChangeText(XElement? node)
    {
        Assert.NotNull(node);
        Assert.Equal("Absent β _x0041_", node.Value);
        node.Value = "changed";
        return ["Live table-fixture paragraphs differ.", "Table-format fixture cell text differs.",
                "Paragraph text/order/whitespace differs."];
    }

    private static void Check(string path, string expected, IReadOnlyList<string> diagnostics)
    {
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Equal(diagnostics, ContentExpectations.Check(path, expected, "table-cascade"));
    }

    private static void BindColor(ZipArchive zip, XElement run)
    {
        var color = Assert.IsType<XElement>(run.Element(W + "rPr")?.Element(W + "color"));
        var namedColor = new XElement(color);
        color.Remove();
        var paragraph = run.Ancestors(W + "p").First();
        var properties = paragraph.Element(W + "pPr");
        if (properties is null) { properties = new XElement(W + "pPr"); paragraph.AddFirst(properties); }
        properties.Element(W + "pStyle")?.Remove();
        properties.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", "Binding")));

        var styles = ReadXml(zip, Styles);
        styles.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", "Binding"),
            new XElement(W + "name", new XAttribute(W + "val", "Binding")), new XElement(W + "rPr", namedColor)));
        WriteXml(zip, Styles, styles);
    }

    private static XElement FirstTextRun(XElement cell) => cell.Descendants(W + "r").First(r => r.Element(W + "t") is not null);

    private static Stream Replace(ZipArchive zip, string part)
    {
        (zip.GetEntry(part) ?? throw new InvalidDataException()).Delete();
        return zip.CreateEntry(part).Open();
    }

    private static byte[] ReadBytes(ZipArchive zip, string part)
    {
        using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open();
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }

    private static XDocument ReadXml(ZipArchive zip, string part)
    {
        using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open();
        return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
    }

    private static void WriteXml(ZipArchive zip, string part, XDocument document)
    {
        using var stream = Replace(zip, part);
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { NewLineHandling = NewLineHandling.Entitize });
        document.Save(writer);
    }
}

using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentTableCascadeIntentTests
{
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
    public async Task ValidSchemaFormattingAndLiveBindingChangesFailIndependentIntent(string mutation)
    {
        var parts = await Native(); var document = Xml(parts, "word/document.xml"); var cells = document.Descendants(W + "tc").ToArray();
        var first = cells[0].Descendants(W + "r").First(r => r.Element(W + "t") is not null); var font = first.Element(W + "rPr") ?? throw new InvalidDataException();
        switch (mutation)
        {
            case "color": font.Element(W + "color")?.SetAttributeValue(W + "val", "CC0000"); break;
            case "italic": font.Element(W + "i")?.SetAttributeValue(W + "val", "0"); break;
            case "size": font.Element(W + "sz")?.SetAttributeValue(W + "val", "24"); break;
            case "underline": font.Element(W + "u")?.SetAttributeValue(W + "val", "single"); break;
            case "strike": font.Element(W + "strike")?.SetAttributeValue(W + "val", "1"); break;
            case "reset": cells[2].Descendants(W + "r").First(r => r.Element(W + "t") is not null).Element(W + "rPr")?.Element(W + "b")?.SetAttributeValue(W + "val", "1"); break;
            case "border": cells[0].Element(W + "tcPr")?.Element(W + "tcBorders")?.Element(W + "left")?.SetAttributeValue(W + "color", "ABCDEF"); break;
            case "fill": cells[2].Element(W + "tcPr")?.Element(W + "shd")?.SetAttributeValue(W + "fill", "FF0000"); break;
            case "text": first.Element(W + "t")?.SetValue("changed"); break;
            case "live-document":
                font.Element(W + "color")?.SetAttributeValue(W + "val", "CC0000"); Put(parts, "word/live.xml", document); parts["word/_rels/live.xml.rels"] = parts["word/_rels/document.xml.rels"];
                Retarget(parts, "_rels/.rels", "/officeDocument", "word/live.xml"); AddType(parts, "/word/live.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"); break;
            case "live-style":
                BindColor(parts, first); var styles = Xml(parts, "word/styles.xml"); styles.Descendants(W + "style").Single(s => (string?)s.Attribute(W + "styleId") == "Binding").Descendants(W + "color").Single().SetAttributeValue(W + "val", "CC0000");
                Put(parts, "word/live-styles.xml", styles); Retarget(parts, "word/_rels/document.xml.rels", "/styles", "live-styles.xml"); AddType(parts, "/word/live-styles.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"); break;
        }
        if (mutation != "live-document") { Put(parts, "word/document.xml", document); }
        await Check(parts, true);
    }

    [Fact]
    public async Task ParagraphStyleColorSplitRunsAndEquivalentFlagsPreserveIntent()
    {
        var parts = await Native(); var document = Xml(parts, "word/document.xml"); var cell = document.Descendants(W + "tc").First(); var run = cell.Descendants(W + "r").First(r => r.Element(W + "t") is not null);
        BindColor(parts, run); var text = run.Element(W + "t") ?? throw new InvalidDataException(); var value = text.Value; text.Value = value[..4]; var extra = new XElement(run); extra.Element(W + "t")?.SetValue(value[4..]); run.AddAfterSelf(extra);
        foreach (var node in document.Descendants().Where(n => n.Name == W + "b" || n.Name == W + "i")) { node.SetAttributeValue(W + "val", (string?)node.Attribute(W + "val") == "1" ? "true" : "false"); }
        cell.Element(W + "tcPr")?.AddFirst(new XElement(W + "gridSpan", new XAttribute(W + "val", "1"))); Put(parts, "word/document.xml", document); await Check(parts, false);
    }

    private static async Task<Dictionary<string, byte[]>> Native()
    {
        var package = Path.Combine(Path.GetTempPath(), "OdsOox-table-cascade-" + Guid.NewGuid().ToString("N") + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(AppContext.BaseDirectory, "fixtures", "features", "table-cascade.odt.xml"), package);
            using var input = File.OpenRead(package); using var stream = new MemoryStream(await ConvertBytes(input)); using var zip = new ZipArchive(stream);
            return zip.Entries.ToDictionary(e => e.FullName, e => { using var source = e.Open(); using var output = new MemoryStream(); source.CopyTo(output); return output.ToArray(); }, StringComparer.Ordinal);
        }
        finally { File.Delete(package); }
    }
    private static async Task Check(Dictionary<string, byte[]> parts, bool changed)
    {
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-table-cascade-" + Guid.NewGuid().ToString("N") + ".docx");
        try
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) { foreach (var part in parts) { using var output = zip.CreateEntry(part.Key).Open(); output.Write(part.Value); } }
            Assert.Empty(TargetValidation.Validate(path));
            using var expectations = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "features", "expectations.json")));
            var differences = TableCellExpectations.Check(path, expectations.RootElement.GetProperty("documents").GetProperty("table-cascade"));
            if (changed) { Assert.NotEmpty(differences); } else { Assert.Empty(differences); }
        }
        finally { File.Delete(path); }
    }
    private static void BindColor(Dictionary<string, byte[]> parts, XElement run)
    {
        run.Element(W + "rPr")?.Element(W + "color")?.Remove(); var paragraph = run.Ancestors(W + "p").First(); var properties = paragraph.Element(W + "pPr");
        if (properties is null) { properties = new XElement(W + "pPr"); paragraph.AddFirst(properties); }
        properties.Element(W + "pStyle")?.Remove(); properties.AddFirst(new XElement(W + "pStyle", new XAttribute(W + "val", "Binding")));
        var styles = Xml(parts, "word/styles.xml"); styles.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", "Binding"), new XElement(W + "name", new XAttribute(W + "val", "Binding")), new XElement(W + "rPr", new XElement(W + "color", new XAttribute(W + "val", "1234AB"))))); Put(parts, "word/styles.xml", styles);
    }
    private static XDocument Xml(Dictionary<string, byte[]> parts, string name) { using var stream = new MemoryStream(parts[name]); return XDocument.Load(stream); }
    private static void Put(Dictionary<string, byte[]> parts, string name, XDocument xml) { using var stream = new MemoryStream(); xml.Save(stream, SaveOptions.DisableFormatting); parts[name] = stream.ToArray(); }
    private static void Retarget(Dictionary<string, byte[]> parts, string name, string suffix, string target)
    { var links = Xml(parts, name); links.Descendants().Single(n => ((string?)n.Attribute("Type"))?.EndsWith(suffix, StringComparison.Ordinal) == true).SetAttributeValue("Target", target); Put(parts, name, links); }
    private static void AddType(Dictionary<string, byte[]> parts, string name, string type)
    { XNamespace c = "http://schemas.openxmlformats.org/package/2006/content-types"; var types = Xml(parts, "[Content_Types].xml"); types.Root?.Add(new XElement(c + "Override", new XAttribute("PartName", name), new XAttribute("ContentType", type))); Put(parts, "[Content_Types].xml", types); }
}

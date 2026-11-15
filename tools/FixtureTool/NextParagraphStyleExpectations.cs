using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Style metadata is deliberately read outside the paragraph-property inheritance graph.
public static class NextParagraphStyleExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var styles = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (styles is null) { return errors; }
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var definitions = Read(styles).Root?.Elements(w + "style").ToArray() ?? [];
        var paragraphs = Read(main).Descendants(w + "p").ToArray();
        var standard = definitions.FirstOrDefault(s => (string?)s.Attribute(w + "type") == "paragraph"
            && (string?)s.Attribute(w + "default") is "1" or "true" or "on");
        foreach (var expected in intent.EnumerateArray())
        {
            var index = expected.GetProperty("index").GetInt32();
            if (index < 0 || index >= paragraphs.Length) { errors.Add("An intended styled paragraph is missing."); continue; }
            var id = (string?)paragraphs[index].Element(w + "pPr")?.Element(w + "pStyle")?.Attribute(w + "val");
            var current = id is null ? standard : Find(id);
            if (current is null) { errors.Add("The live paragraph style is missing or ambiguous."); continue; }
            if (Name(current) != expected.GetProperty("style").GetString()) { errors.Add("The live paragraph style differs."); }
            var links = current.Elements(w + "next").ToArray();
            if (links.Length > 1) { errors.Add("The next paragraph style link is duplicated."); continue; }
            var nextId = (string?)links.SingleOrDefault()?.Attribute(w + "val");
            // OOXML ignores nonexistent/nonparagraph targets and defaults to the current style.
            var next = nextId is null ? current : Find(nextId) ?? current;
            if (Name(next) != expected.GetProperty("next").GetString()) { errors.Add("The next paragraph style differs."); }
            if (expected.TryGetProperty("nextIndex", out var bound))
            {
                var target = bound.GetInt32();
                var targetId = target < 0 || target >= paragraphs.Length ? null
                    : (string?)paragraphs[target].Element(w + "pPr")?.Element(w + "pStyle")?.Attribute(w + "val");
                if (target < 0 || target >= paragraphs.Length || !ReferenceEquals(next, targetId is null ? standard : Find(targetId)))
                { errors.Add("The next paragraph style binding differs."); }
            }
        }
        return errors;
        XElement? Find(string id)
        {
            var matches = definitions.Where(s => (string?)s.Attribute(w + "styleId") == id && (string?)s.Attribute(w + "type") == "paragraph").ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
        string? Name(XElement style) => (string?)style.Element(w + "name")?.Attribute(w + "val");
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }
}

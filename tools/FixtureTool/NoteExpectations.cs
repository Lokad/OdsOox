using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Resolves native note references instead of assuming package IDs or body order.
// Expected values are authored source intent, not values copied from conversion output.
public static class NoteExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
        var errors = new List<string>();
        var main = Read("word/document.xml"); var relationships = Read("word/_rels/document.xml.rels"); var settings = Read("word/settings.xml");
        var styles = Read("word/styles.xml").Descendants(w + "style").ToDictionary(s => (string?)s.Attribute(w + "styleId") ?? "");
        var paragraphs = main.Descendants(w + "p").ToArray();
        var references = main.Descendants().Where(e => e.Name == w + "footnoteReference" || e.Name == w + "endnoteReference").ToArray();
        var expected = intent.GetProperty("notes").EnumerateArray().ToArray();
        Require(references.Length == expected.Length, "Note reference count differs.");
        var used = new HashSet<(string, string)>();
        for (var i = 0; i < Math.Min(references.Length, expected.Length); i++)
        {
            var reference = references[i]; var note = expected[i]; var kind = note.GetProperty("kind").GetString() ?? "";
            Require(reference.Name == w + (kind + "Reference"), "Note class/order differs.");
            var paragraph = reference.Ancestors(w + "p").First();
            var offset = paragraph.Descendants().TakeWhile(e => e != reference).Sum(e => e.Name == w + "t" ? e.Value.Length : e.Parent?.Name == w + "r" && (e.Name == w + "tab" || e.Name == w + "br") ? 1 : 0);
            Require(Array.IndexOf(paragraphs, paragraph) == note.GetProperty("paragraph").GetInt32() && offset == note.GetProperty("offset").GetInt32(), "Note attachment position differs.");
            var id = (string?)reference.Attribute(w + "id") ?? "";
            Require(used.Add((kind, id)), "Native note identity is reused.");
            var matches = relationships.Descendants(p + "Relationship").Where(r => (string?)r.Attribute("Type") == "http://schemas.openxmlformats.org/officeDocument/2006/relationships/" + kind + "s").ToArray();
            Require(matches.Length == 1, "Note part relationship differs."); if (matches.Length != 1) { continue; }
            var target = new Uri(new Uri("https://package.invalid/word/document.xml"), (string?)matches[0].Attribute("Target") ?? "");
            var part = Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/'));
            var bodies = Read(part).Descendants(w + kind).Where(n => (string?)n.Attribute(w + "id") == id && (string?)n.Attribute(w + "type") is null or "normal").ToArray();
            Require(bodies.Length == 1, "Native reference does not resolve to one normal note body."); if (bodies.Length != 1) { continue; }
            var body = bodies[0];
            var mark = note.TryGetProperty("mark", out var custom) ? custom.GetString() : null;
            var manual = (string?)reference.Attribute(w + "customMarkFollows") is "1" or "true";
            Require(manual == (mark is not null), "Automatic/custom note marker differs.");
            if (mark is not null) { Require(reference.ElementsAfterSelf(w + "t").FirstOrDefault()?.Value == mark, "Custom call-site note mark differs."); }
            Require(body.Descendants(w + (kind + "Ref")).Count() == (mark is null ? 1 : 0), "Note-body citation marker differs.");
            Require(body.Descendants(w + "p").Select(Text).SequenceEqual(note.GetProperty("paragraphs").EnumerateArray().Select(x => x.GetString())), "Note paragraphs/text/order differ.");
            if (note.TryGetProperty("tableWidth", out var width))
            { Require((int?)body.Descendants(w + "gridCol").SingleOrDefault()?.Attribute(w + "w") == width.GetInt32(), "Note table grid width differs."); }
            if (note.TryGetProperty("bold", out var bold))
            { Require(body.Descendants(w + "r").Any(r => Text(r) == bold.GetString() && Bold(r)), "Note rich formatting differs."); }
        }
        foreach (var kind in new[] { "footnote", "endnote" })
        {
            var config = intent.GetProperty(kind + "Settings"); var properties = settings.Descendants(w + (kind + "Pr")).SingleOrDefault();
            Require((string?)properties?.Element(w + "numFmt")?.Attribute(w + "val") == config.GetProperty("format").GetString(), "Note numbering format differs.");
            Require(((int?)properties?.Element(w + "numStart")?.Attribute(w + "val") ?? 1) == config.GetProperty("start").GetInt32(), "Note numbering start differs.");
            Require(((string?)properties?.Element(w + "numRestart")?.Attribute(w + "val") ?? "continuous") == config.GetProperty("restart").GetString(), "Note numbering restart differs.");
            foreach (var section in main.Descendants(w + "sectPr"))
            {
                var sectionNotes = section.Element(w + (kind + "Pr"));
                Require((string?)sectionNotes?.Element(w + "numFmt")?.Attribute(w + "val") == config.GetProperty("format").GetString()
                    && (int?)sectionNotes?.Element(w + "numStart")?.Attribute(w + "val") == config.GetProperty("start").GetInt32()
                    && (string?)sectionNotes?.Element(w + "numRestart")?.Attribute(w + "val") == config.GetProperty("restart").GetString(), "Section note numbering differs.");
            }
            var part = "word/" + kind + "s.xml";
            Require(Read(part).Descendants(w + kind).Where(n => (string?)n.Attribute(w + "type") is null or "normal").All(n => used.Contains((kind, (string?)n.Attribute(w + "id") ?? ""))), "An unreferenced normal note body remains.");
            errors.AddRange(DocumentNavigation.Read(path, part).Errors);
        }
        var labels = DocumentNumbering.Labels(path, "word/footnotes.xml").Where(x => x is not null);
        Require(labels.SequenceEqual(intent.GetProperty("noteListLabels").EnumerateArray().Select(x => x.GetString())), "Note list labels differ.");
        var pictures = DocumentPictures.Read(path, "word/endnotes.xml"); errors.AddRange(pictures.Errors);
        Require(pictures.Placements.Count == 1 && pictures.Parts.Count == 1 && pictures.Parts[0].Sha256 == intent.GetProperty("noteImageSha256").GetString(), "Note image bytes/placement differ.");
        return errors;

        void Require(bool condition, string error) { if (!condition) { errors.Add(error); } }
        bool Bold(XElement run)
        {
            if (Property(run.Element(w + "rPr")) is { } direct) { return direct; }
            var id = (string?)run.Element(w + "rPr")?.Element(w + "rStyle")?.Attribute(w + "val");
            var visited = new HashSet<string>();
            while (id is not null && visited.Add(id) && styles.TryGetValue(id, out var style))
            {
                if (Property(style.Element(w + "rPr")) is { } value) { return value; }
                id = (string?)style.Element(w + "basedOn")?.Attribute(w + "val");
            }
            return false;
        }
        bool? Property(XElement? properties)
        { var bold = properties?.Element(w + "b"); return bold is null ? null : (string?)bold.Attribute(w + "val") is not ("0" or "false" or "off"); }
        XDocument Read(string name)
        { using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException("Missing note package part: " + name)).Open(); return XDocument.Load(stream); }
        string Text(XElement node) => string.Concat(node.Descendants().Where(e => e.Name == w + "t" || e.Parent?.Name == w + "r" && (e.Name == w + "tab" || e.Name == w + "br")).Select(e => e.Name == w + "t" ? e.Value : e.Name == w + "tab" ? "\t" : "\n"));
    }
}

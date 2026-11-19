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
        var errors = new List<string>();
        var mainPart = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (mainPart is null) { return errors; }
        var main = Read(mainPart);
        if (!intent.TryGetProperty("notes", out var notes))
        {
            CheckNumbering();
            return errors;
        }
        var stylePart = DocumentPackage.RelatedPart(zip, mainPart, "styles", errors, true);
        if (stylePart is null) { return errors; }
        var resolver = new NativeRunProperties(Read(stylePart));
        var paragraphs = main.Descendants(w + "p").ToArray();
        var references = main.Descendants().Where(e => e.Name == w + "footnoteReference" || e.Name == w + "endnoteReference").ToArray();
        var expected = notes.EnumerateArray().ToArray();
        Require(references.Length == expected.Length, "Note reference count differs.");
        var parts = new Dictionary<string, (string Path, XDocument Content)>();
        foreach (var kind in new[] { "footnote", "endnote" })
        {
            var part = DocumentPackage.RelatedPart(zip, mainPart, kind + "s", errors, references.Any(r => r.Name == w + (kind + "Reference")));
            if (part is not null) { parts.Add(kind, (part, Read(part))); }
        }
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
            if (!parts.TryGetValue(kind, out var part)) { continue; }
            var bodies = part.Content.Descendants(w + kind).Where(n => (string?)n.Attribute(w + "id") == id && (string?)n.Attribute(w + "type") is null or "normal").ToArray();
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
            { Require(body.Descendants(w + "r").Any(r => Text(r) == bold.GetString() && resolver.Bold(r)), "Note rich formatting differs."); }
            if (note.TryGetProperty("referenceFormatting", out var referenceFormatting) && reference.Parent is { } referenceRun)
            { RunFormattingExpectations.CheckProperties(referenceRun, referenceFormatting, resolver, errors); }
            if (note.TryGetProperty("citationFormatting", out var citationFormatting))
            {
                if (mark is null)
                {
                    foreach (var citation in body.Descendants(w + (kind + "Ref")))
                    { if (citation.Parent is { } run) { RunFormattingExpectations.CheckProperties(run, citationFormatting, resolver, errors); } }
                }
                else { CheckSelection(mark, 0, citationFormatting); }
            }
            if (note.TryGetProperty("bodyFormatting", out var bodyFormatting))
            {
                foreach (var item in bodyFormatting.EnumerateArray())
                { CheckSelection(item.GetProperty("text").GetString() ?? "", item.TryGetProperty("paragraph", out var index) ? index.GetInt32() : null, item); }
            }
            void CheckSelection(string text, int? index, JsonElement formatting)
            {
                var found = NativeTextSelections.Find(body, text, index);
                Require(found.Count == 1, "An intended note formatting run is missing or ambiguous.");
                if (found.Count == 1) { foreach (var run in found[0]) { RunFormattingExpectations.CheckProperties(run, formatting, resolver, errors); } }
            }
        }
        CheckNumbering();
        foreach (var (kind, part) in parts)
        {
            Require(part.Content.Descendants(w + kind).Where(n => (string?)n.Attribute(w + "type") is null or "normal").All(n => used.Contains((kind, (string?)n.Attribute(w + "id") ?? ""))), "An unreferenced normal note body remains.");
            errors.AddRange(DocumentNavigation.Read(path, part.Path).Errors);
        }
        if (intent.TryGetProperty("noteListLabels", out var expectedLabels) && parts.TryGetValue("footnote", out var footnotes))
        {
            var labels = DocumentNumbering.Labels(path, footnotes.Path).Where(x => x is not null);
            Require(labels.SequenceEqual(expectedLabels.EnumerateArray().Select(x => x.GetString())), "Note list labels differ.");
        }
        if (intent.TryGetProperty("noteImageSha256", out var expectedImage) && parts.TryGetValue("endnote", out var endnotes))
        {
            var pictures = DocumentPictures.Read(path, endnotes.Path); errors.AddRange(pictures.Errors);
            Require(pictures.Placements.Count == 1 && pictures.Parts.Count == 1 && pictures.Parts[0].Sha256 == expectedImage.GetString(), "Note image bytes/placement differ.");
        }
        return errors;

        void CheckNumbering()
        {
            XDocument? settings = null;
            foreach (var kind in new[] { "footnote", "endnote" })
            {
                if (!intent.TryGetProperty(kind + "Settings", out var config)) { continue; }
                if (settings is null)
                {
                    var settingsPart = DocumentPackage.RelatedPart(zip, mainPart, "settings", errors, true);
                    if (settingsPart is null) { return; }
                    settings = Read(settingsPart);
                }
                var properties = settings.Descendants(w + (kind + "Pr")).SingleOrDefault();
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
            }
        }
        void Require(bool condition, string error) { if (!condition) { errors.Add(error); } }
        XDocument Read(string name)
        { using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException("Missing note package part: " + name)).Open(); return XDocument.Load(stream); }
        string Text(XElement node) => string.Concat(node.Descendants().Where(e => e.Name == w + "t" || e.Parent?.Name == w + "r" && (e.Name == w + "tab" || e.Name == w + "br")).Select(e => e.Name == w + "t" ? e.Value : e.Name == w + "tab" ? "\t" : "\n"));
    }
}

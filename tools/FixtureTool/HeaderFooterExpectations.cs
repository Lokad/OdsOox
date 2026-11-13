using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Semantic comparison resolves part relationships. Only explicit, empty one-twip layout
// carriers are excluded from source paragraph intent; ordinary empty paragraphs remain.
public static class HeaderFooterExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        var errors = new List<string>();
        var relationships = Read("word/_rels/document.xml.rels").Descendants(rel + "Relationship").ToDictionary(e => (string?)e.Attribute("Id") ?? "");
        var parts = relationships.Values.Where(e => (string?)e.Attribute("Type") is { } type && (type == r.NamespaceName + "/header" || type == r.NamespaceName + "/footer"))
            .Select(e => (Part: Resolve(e), Footer: (string?)e.Attribute("Type") == r.NamespaceName + "/footer")).Distinct().ToArray();
        var aliases = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (intent.TryGetProperty("evenAndOddHeaders", out var evenExpected))
        {
            var setting = zip.GetEntry("word/settings.xml") is null ? null : Read("word/settings.xml").Root?.Element(w + "evenAndOddHeaders");
            var actual = setting is not null && (string?)setting.Attribute(w + "val") is not ("0" or "false" or "off");
            if (actual != evenExpected.GetBoolean()) { errors.Add("Even/odd header/footer activation differs."); }
        }
        foreach (var expected in intent.GetProperty("headerFooterParts").EnumerateArray())
        {
            var key = expected.GetProperty("key").GetString() ?? "";
            var footer = expected.GetProperty("footer").GetBoolean();
            var texts = expected.GetProperty("paragraphs").EnumerateArray().Select(p => p.GetString()).ToArray();
            var matches = parts.Where(p => p.Footer == footer && Paragraphs(Read(p.Part)).Select(Text).SequenceEqual(texts)).ToArray();
            if (matches.Length == 0)
            {
                if (texts.SequenceEqual(new[] { "" })) { aliases.Add(key, new(StringComparer.Ordinal) { "" }); }
                else { errors.Add(key + ": header/footer content has no matching native part."); }
                continue;
            }
            aliases.Add(key, matches.Select(p => p.Part).ToHashSet(StringComparer.Ordinal));
            // Exporters may duplicate equivalent parts for different sections. Validate
            // every candidate and resolve each reference; do not select a first/last copy.
            foreach (var match in matches)
            {
                var part = match.Part;
                var navigation = DocumentNavigation.Read(path, part); errors.AddRange(navigation.Errors.Select(e => key + ": " + e));
                var pictures = DocumentPictures.Read(path, part); errors.AddRange(pictures.Errors.Select(e => key + ": " + e));
                if (expected.TryGetProperty("tables", out var tables))
                {
                    foreach (var spec in tables.EnumerateArray())
                    {
                        var found = Read(part).Descendants(w + "tbl").Where(t => (string?)t.Element(w + "tblPr")?.Element(w + "tblCaption")?.Attribute(w + "val") == spec.GetProperty("name").GetString()).ToArray();
                        if (found.Length != 1 || (int?)found[0].Element(w + "tblPr")?.Element(w + "tblW")?.Attribute(w + "w") != spec.GetProperty("width").GetInt32()
                            || !(found[0].Element(w + "tblGrid")?.Elements(w + "gridCol").Select(c => (int?)c.Attribute(w + "w") ?? 0) ?? []).SequenceEqual(spec.GetProperty("columns").EnumerateArray().Select(c => c.GetInt32())))
                        { errors.Add(key + ": header/footer table identity, width or grid differs."); }
                    }
                }
                if (expected.TryGetProperty("labels", out var labels))
                {
                    var all = Read(part).Descendants(w + "p").ToArray(); var actual = DocumentNumbering.Labels(path, part);
                    if (!actual.Where((_, i) => !Carrier(all[i])).SequenceEqual(labels.EnumerateArray().Select(l => l.GetString()))) { errors.Add(key + ": header/footer list labels differ."); }
                }
                if (expected.TryGetProperty("links", out var links))
                {
                    var actual = Read(part).Descendants(w + "hyperlink").ToArray(); var specs = links.EnumerateArray().ToArray();
                    if (specs.Length != actual.Length) { errors.Add(key + ": hyperlink count differs."); }
                    for (var i = 0; i < Math.Min(specs.Length, actual.Length); i++)
                    {
                        var link = navigation.Links[i]; var spec = specs[i];
                        if (string.Concat(actual[i].Descendants(w + "t").Select(t => t.Value)) != spec.GetProperty("text").GetString()
                            || link.Target != (spec.TryGetProperty("target", out var target) ? target.GetString() : null)
                            || link.Anchor != (spec.TryGetProperty("anchor", out var anchor) ? anchor.GetString() : null)) { errors.Add(key + ": resolved hyperlink range/target differs."); }
                    }
                }
                if (expected.TryGetProperty("images", out var images))
                {
                    var expectedImages = JsonSerializer.Deserialize<ImagePlacement[]>(images.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    var paragraphs = Read(part).Descendants(w + "p").ToArray(); var indices = new Dictionary<int, int>();
                    for (var i = 0; i < paragraphs.Length; i++) { if (!Carrier(paragraphs[i])) { indices.Add(i, indices.Count); } }
                    var actual = pictures.Placements.Select(p => p with { Paragraph = indices.GetValueOrDefault(p.Paragraph, -1) });
                    if (JsonSerializer.Serialize(actual) != JsonSerializer.Serialize(expectedImages)) { errors.Add(key + ": picture payload, extent or placement differs."); }
                }
            }
        }
        var references = new Dictionary<(bool Footer, string Type), string>(); var sectionIndex = 0; var paragraph = -1;
        var sections = intent.GetProperty("headerFooterSections").EnumerateArray().ToArray();
        foreach (var element in Read("word/document.xml").Descendants())
        {
            if (element.Name == w + "p") { paragraph++; }
            if (element.Name != w + "sectPr") { continue; }
            foreach (var reference in element.Elements().Where(e => e.Name == w + "headerReference" || e.Name == w + "footerReference"))
            {
                var footer = reference.Name == w + "footerReference";
                var id = (string?)reference.Attribute(r + "id") ?? "";
                if (!relationships.TryGetValue(id, out var relationship) || (string?)relationship.Attribute("Type") != r.NamespaceName + (footer ? "/footer" : "/header"))
                { errors.Add("A section header/footer reference has no correctly typed part relationship."); continue; }
                references[(footer, (string?)reference.Attribute(w + "type") ?? "default")] = Resolve(relationship);
            }
            if (sectionIndex >= sections.Length) { errors.Add("Extra header/footer section."); continue; }
            var spec = sections[sectionIndex++];
            if (paragraph != spec.GetProperty("endParagraph").GetInt32()) { errors.Add("Header/footer section boundary differs."); }
            var title = element.Element(w + "titlePg"); var first = title is not null && (string?)title.Attribute(w + "val") is not ("0" or "false" or "off");
            if (first != spec.GetProperty("firstPage").GetBoolean()) { errors.Add("First-page header/footer activation differs."); }
            foreach (var footer in new[] { false, true })
            {
                var keys = spec.GetProperty(footer ? "footer" : "header").EnumerateArray().Select(k => k.GetString() ?? "").ToArray();
                foreach (var (type, i) in new[] { ("default", 0), ("even", 1), ("first", 2) })
                {
                    if (!aliases.TryGetValue(keys[i], out var expectedParts) || !expectedParts.Contains(references.GetValueOrDefault((footer, type)) ?? ""))
                    { errors.Add("Resolved " + type + (footer ? " footer" : " header") + " differs."); }
                }
            }
        }
        if (sectionIndex != sections.Length) { errors.Add("Header/footer section count differs."); }
        return errors;

        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing header/footer part.")).Open(); return XDocument.Load(stream); }
        static string Resolve(XElement relationship) => Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/word/document.xml"), (string?)relationship.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
        IEnumerable<XElement> Paragraphs(XDocument document) => document.Descendants(w + "p").Where(p => !Carrier(p));
        bool Carrier(XElement p)
        {
            var spacing = p.Element(w + "pPr")?.Element(w + "spacing");
            return !p.Elements().Any(e => e.Name != w + "pPr") && (string?)spacing?.Attribute(w + "line") == "1"
                && (string?)spacing.Attribute(w + "lineRule") == "exact" && (string?)spacing.Attribute(w + "before") == "0" && (string?)spacing.Attribute(w + "after") == "0";
        }
        string Text(XElement p) => string.Concat(p.Descendants().Select(e => e.Name == w + "t" ? e.Value : e.Name == w + "tab" && e.Parent?.Name == w + "r" ? "\t" : e.Name == w + "br" && (string?)e.Attribute(w + "type") is null or "textWrapping" ? "\n" : ""));
    }
}

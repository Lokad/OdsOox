using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class IndexExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        var errors = new List<string>(); using var zip = ZipFile.OpenRead(path);
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true); if (main is null) { return errors; }
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var document = Read(main); var paragraphs = document.Descendants(w + "p").ToArray();
        Require(paragraphs.Select(DocumentText.Read).SequenceEqual(intent.GetProperty("paragraphs").EnumerateArray().Select(p => p.GetString())), "Live index document text/order/whitespace differs.");
        var stylePart = DocumentPackage.RelatedPart(zip, main, "styles", errors, false);
        var styles = stylePart is null ? new XDocument() : Read(stylePart);
        var properties = new NativeParagraphProperties(styles);
        var runs = new NativeRunProperties(styles);
        var navigation = DocumentNavigation.Read(path, main); errors.AddRange(navigation.Errors);
        var dump = DocumentFields.Read(path, main); errors.AddRange(dump.Errors);
        var fields = dump.Values.Where(f => f.Part == main).ToArray();
        var expected = intent.GetProperty("indexes").EnumerateArray().ToArray();
        Require(fields.Length == expected.Length, "Native TOC field count differs.");
        foreach (var spec in expected)
        {
            var start = spec.GetProperty("paragraph").GetInt32(); var end = spec.GetProperty("endParagraph").GetInt32();
            var matches = fields.Where(f => f.Paragraph == start && f.Offset == 0).ToArray();
            Require(matches.Length == 1, "TOC field attachment differs.");
            if (matches.Length == 1)
            {
                var field = matches[0];
                Require(field.EndParagraph == end && field.EndOffset == spec.GetProperty("endOffset").GetInt32(), "TOC field ending differs.");
                Require(field.Result == spec.GetProperty("result").GetString(), "TOC saved cache differs.");
                Require(!field.Locked && !field.Dirty, "TOC cache/update policy differs.");
                var tokens = FieldInstructions.Tokens(field.Instruction, errors); var outline = false; var applied = false; var links = false; var valid = tokens.Length > 0 && tokens[0].Equals("TOC", StringComparison.OrdinalIgnoreCase);
                for (var i = 1; i < tokens.Length; i++)
                {
                    switch (tokens[i].ToLowerInvariant())
                    {
                        case "\\o":
                            if (outline || ++i >= tokens.Length) { valid = false; break; }
                            var range = tokens[i].Split('-'); outline = true;
                            valid &= range.Length == 2 && int.TryParse(range[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var first) && first == 1
                                && int.TryParse(range[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var last) && last == spec.GetProperty("level").GetInt32();
                            break;
                        case "\\u": valid &= !applied; applied = true; break;
                        case "\\h": valid &= !links; links = true; break;
                        case "\\*": valid &= ++i < tokens.Length && tokens[i].Equals("MERGEFORMAT", StringComparison.OrdinalIgnoreCase); break;
                        default: valid = false; break;
                    }
                }
                var limit = spec.GetProperty("level").GetInt32();
                var wanted = intent.GetProperty("indexHeadings").EnumerateArray().Where(h => h.GetProperty("level").GetInt32() <= limit).Select(h => h.GetProperty("paragraph").GetInt32()).ToHashSet();
                var selected = paragraphs.Select((paragraph, index) => (paragraph, index)).Where(p => Selected(p.paragraph, limit, applied)).Select(p => p.index).ToHashSet();
                Require(valid && outline && links && selected.SetEquals(wanted), "TOC generation selection or hyperlink policy differs.");
            }
            // Check names and stored content even if the generator field was removed.
            var name = spec.GetProperty("name").GetString();
            var bookmarks = document.Descendants(w + "bookmarkStart").Where(b => (string?)b.Attribute(w + "name") == name).ToArray();
            Require(bookmarks.Length == 1, "Named index identity is missing or duplicated.");
            if (bookmarks.Length == 1)
            {
                var begin = bookmarks[0]; var id = (string?)begin.Attribute(w + "id");
                var enclosed = document.Descendants().SkipWhile(e => e != begin).Skip(1).TakeWhile(e => e.Name != w + "bookmarkEnd" || (string?)e.Attribute(w + "id") != id).ToHashSet();
                Require(start < paragraphs.Length && end < paragraphs.Length && enclosed.Contains(paragraphs[start]) && enclosed.Contains(paragraphs[end]), "Named index range differs.");
            }
        }
        foreach (var heading in intent.GetProperty("indexHeadings").EnumerateArray())
        {
            var at = heading.GetProperty("paragraph").GetInt32();
            Require(at < paragraphs.Length && int.TryParse((string?)properties.Find(paragraphs[at], "outlineLvl")?.Attribute(w + "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var level)
                && level + 1 == heading.GetProperty("level").GetInt32(), "TOC source heading level differs.");
        }
        foreach (var link in intent.GetProperty("indexLinks").EnumerateArray())
        {
            var at = link.GetProperty("paragraph").GetInt32(); var label = link.GetProperty("label").GetString() ?? "";
            var matches = navigation.Links.Where(l => l.Start.Paragraph == at && l.Start.Offset == 0 && l.Length == label.Length && l.Target is null).ToArray();
            Require(matches.Length == 1, "Saved index link attachment differs.");
            if (matches.Length != 1) { continue; }
            var targets = navigation.Bookmarks.Where(b => b.Name == matches[0].Anchor).ToArray();
            Require(targets.Length == 1 && targets[0].Start.Paragraph == link.GetProperty("targetParagraph").GetInt32(), "Saved index link destination differs.");
        }
        foreach (var expectedRun in intent.GetProperty("indexRuns").EnumerateArray())
        {
            var at = expectedRun.GetProperty("paragraph").GetInt32(); var offset = expectedRun.GetProperty("offset").GetInt32();
            var text = expectedRun.GetProperty("text").GetString() ?? "";
            if (at >= paragraphs.Length) { errors.Add("A styled saved index entry is missing."); continue; }
            var paragraphText = DocumentText.Read(paragraphs[at]);
            Require(offset + text.Length <= paragraphText.Length && paragraphText.AsSpan(offset, text.Length).SequenceEqual(text), "Styled index cache text differs.");
            foreach (var item in DocumentText.Walk(paragraphs[at]).Where(n => n.Text.Length != 0 && n.Offset < offset + text.Length && n.Offset + n.Text.Length > offset))
            {
                var run = item.Node.Ancestors(w + "r").FirstOrDefault();
                Require(run is not null && runs.Bold(run) == expectedRun.GetProperty("bold").GetBoolean()
                    && string.Equals(runs.Color(run), expectedRun.GetProperty("color").GetString(), StringComparison.OrdinalIgnoreCase), "Saved index run formatting differs.");
            }
        }
        return errors;

        bool Selected(XElement paragraph, int limit, bool applied)
        {
            // The standard's outline switch also selects native built-in HeadingX styles.
            // A missing applied-outline switch is equivalent only when these live bindings
            // select exactly the authored source headings, including exclusions.
            var id = (string?)paragraph.Element(w + "pPr")?.Element(w + "pStyle")?.Attribute(w + "val");
            if (id is { Length: 8 } && id.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) && id[7] is >= '1' and <= '9' && id[7] - '0' <= limit) { return true; }
            return applied && int.TryParse((string?)properties.Find(paragraph, "outlineLvl")?.Attribute(w + "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var level)
                && level >= 0 && level < limit;
        }

        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing live index part.")).Open(); return XDocument.Load(stream); }
        void Require(bool value, string message) { if (!value) { errors.Add(message); } }
    }
}

using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class FieldExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        var fields = DocumentFields.Read(path); var errors = fields.Errors.ToList();
        using var zip = ZipFile.OpenRead(path);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var xml = zip.Entries.Where(e => e.FullName.StartsWith("word/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal))
            .Select(e => { using var stream = e.Open(); return XDocument.Load(stream); }).ToArray();
        var bookmarks = xml.SelectMany(x => x.Descendants(w + "bookmarkStart")).GroupBy(b => (string?)b.Attribute(w + "name") ?? "").ToDictionary(g => g.Key, g => g.ToArray());
        var expected = intent.GetProperty("fields").EnumerateArray().ToArray();
        Require(fields.Values.Count == expected.Length, "Field count differs.");
        var consumed = new HashSet<FieldValue>();
        foreach (var item in expected)
        {
            var story = item.GetProperty("story").GetString(); var paragraph = item.GetProperty("paragraph").GetInt32(); var offset = item.GetProperty("offset").GetInt32();
            var candidates = fields.Values.Where(f => Story(f.Part) == story && f.Paragraph == paragraph && f.Offset == offset).ToArray();
            Require(candidates.Length == 1, "Field attachment position/story differs."); if (candidates.Length != 1) { continue; }
            var field = candidates[0]; Require(consumed.Add(field), "A field is matched more than once.");
            Require(field.Result == item.GetProperty("result").GetString(), "Field cached display differs.");
            var locked = item.TryGetProperty("locked", out var lockValue) && lockValue.GetBoolean();
            Require(field.Locked == locked, "Field locking differs.");
            var tokens = FieldInstructions.Tokens(field.Instruction, errors);
            var operation = item.GetProperty("operation").GetString();
            var propertyOperation = operation switch { "TITLE" => "TITLE", "SUBJECT" => "SUBJECT", "COMMENTS" => "COMMENTS", "KEYWORDS" => "KEYWORDS", "AUTHOR" => "AUTHOR", "LASTSAVEDBY" => "LASTSAVEDBY", "CREATEDATE" => "CREATETIME", "SAVEDATE" => "LASTSAVEDTIME", "PRINTDATE" => "LASTPRINTED", "REVNUM" => "REVISIONNUMBER", _ => null };
            var equivalentProperty = propertyOperation is not null && tokens.Length > 1 && tokens[0].Equals("DOCPROPERTY", StringComparison.OrdinalIgnoreCase) && tokens[1].Equals(propertyOperation, StringComparison.OrdinalIgnoreCase);
            if (item.TryGetProperty("property", out var propertyName))
            { Require(tokens.Length > 1 && tokens[1] == propertyName.GetString(), "Custom field property binding differs."); }
            if (operation is "DATE" or "TIME" or "DOCPROPERTY" || propertyOperation is not null)
            {
                var firstSwitch = tokens.Length != 0 && tokens[0].Equals("DOCPROPERTY", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
                for (var i = firstSwitch; i < tokens.Length; i += 2)
                { Require(tokens[i] is "\\@" or "\\*" && i + 1 < tokens.Length, "Unexpected temporal field argument or calendar switch."); }
            }
            var citationReference = operation == "NOTEREF" && item.TryGetProperty("noteText", out _) && tokens.Length != 0 && tokens[0].Equals("REF", StringComparison.OrdinalIgnoreCase) && !tokens.Contains("\\f");
            Require(tokens.Length != 0 && (tokens[0].Equals(operation, StringComparison.OrdinalIgnoreCase) || citationReference || equivalentProperty), "Field operation differs.");
            var format = item.TryGetProperty("format", out var formatValue) ? formatValue.GetString() : null;
            var formats = tokens.Select((t, i) => t == "\\*" && i + 1 < tokens.Length ? tokens[i + 1] : null).Where(t => t is not null && !t.Equals("MERGEFORMAT", StringComparison.OrdinalIgnoreCase)).Select(t => string.Equals(t, "Arabic", StringComparison.OrdinalIgnoreCase) ? "Arabic" : t).ToArray();
            Require(formats.SequenceEqual(format is null ? [] : new[] { format }), "Field number-format switch differs.");
            var pictures = tokens.Select((t, i) => t == "\\@" && i + 1 < tokens.Length ? tokens[i + 1] : null).Where(t => t is not null).ToArray();
            if (item.TryGetProperty("picture", out var picture))
            {
                Require(pictures.Length == 1, "Temporal picture count differs.");
                if (pictures.Length == 1 && pictures[0] is { } actual)
                { Require(FieldInstructions.Picture(actual, errors).SequenceEqual(FieldInstructions.Picture(picture.GetString() ?? "", errors)), "Temporal picture meaning differs."); }
            }
            else { Require(pictures.Length == 0, "Unexpected temporal picture."); }
            if (item.TryGetProperty("language", out var language))
            { Require(field.InstructionFormats.Count != 0 && field.InstructionFormats.All(f => f.Language == language.GetString()), "Field instruction language differs."); }
            if (item.TryGetProperty("color", out var color))
            { Require(field.ResultFormats.Count != 0 && field.ResultFormats.All(f => f.Color == color.GetString()), "Field cached-display color differs."); }
            var direction = item.TryGetProperty("direction", out var directionValue) && directionValue.GetBoolean(); Require(tokens.Contains("\\p") == direction, "Field direction switch differs.");
            if (item.TryGetProperty("targetText", out var targetText) || item.TryGetProperty("noteText", out _))
            {
                var name = tokens.Length > 1 ? tokens[1] : "";
                var matches = bookmarks.TryGetValue(name, out var found) ? found : [];
                Require(matches.Length != 0, "Field destination has no bookmark.");
                // Exporters can duplicate equivalent named ranges. Check every resolved
                // range rather than selecting an arbitrary first/last occurrence.
                foreach (var start in matches)
                {
                    var id = (string?)start.Attribute(w + "id");
                    var nodes = start.Document?.Descendants().SkipWhile(e => e != start).Skip(1).TakeWhile(e => e.Name != w + "bookmarkEnd" || (string?)e.Attribute(w + "id") != id).ToArray() ?? [];
                    if (item.TryGetProperty("noteText", out var noteText))
                    {
                        var references = nodes.Where(e => e.Name == w + "footnoteReference" || e.Name == w + "endnoteReference").ToArray();
                        Require(references.Length == 1, "Note field bookmark does not enclose one citation."); if (references.Length != 1) { continue; }
                        if (citationReference) { Require(!nodes.Any(n => n.Name == w + "t" && n.Value.Length != 0), "A REF citation range contains additional ordinary text."); }
                        var reference = references[0]; var kind = reference.Name.LocalName == "footnoteReference" ? "footnote" : "endnote";
                        var noteId = (string?)reference.Attribute(w + "id"); var bodies = xml.SelectMany(x => x.Descendants(w + kind)).Where(n => (string?)n.Attribute(w + "id") == noteId).ToArray();
                        Require(bodies.Length == 1 && string.Concat(bodies[0].Descendants(w + "t").Select(t => t.Value)) == noteText.GetString(), "Note field resolves to the wrong note body.");
                    }
                    else { Require(string.Concat(nodes.Where(n => n.Name == w + "t").Select(t => t.Value)) == targetText.GetString(), "Field resolves to the wrong bookmarked text."); }
                }
            }
        }
        return errors;
        void Require(bool condition, string error) { if (!condition) { errors.Add(error); } }
        static string Story(string part) => part == "word/document.xml" ? "body" : part == "word/footnotes.xml" ? "footnotes" : part == "word/endnotes.xml" ? "endnotes" : part.StartsWith("word/header", StringComparison.Ordinal) ? "header" : "footer";
    }
}

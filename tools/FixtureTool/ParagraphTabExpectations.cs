using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class ParagraphTabExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var styles = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (styles is null) { return errors; }
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var properties = new NativeParagraphProperties(Read(styles));
        var numbering = DocumentPackage.RelatedPart(zip, main, "numbering", errors, false);
        var numbers = numbering is null ? null : Read(numbering);
        var document = Read(main);
        foreach (var expected in intent.EnumerateArray())
        {
            var index = expected.GetProperty("index").GetInt32();
            var paragraphs = Paragraphs(expected);
            if (index < 0 || index >= paragraphs.Length) { errors.Add("An intended tabbed paragraph is missing."); continue; }
            try
            {
                var paragraph = paragraphs[index]; var stops = new SortedDictionary<int, (string Alignment, string Leader)>();
                var direct = paragraph.Element(w + "pPr");
                var layers = properties.Layers(paragraph).Reverse().Where(layer => !ReferenceEquals(layer, direct)).ToList();
                var number = properties.Attribute(paragraph, "val", "numPr", "numId");
                if (number is not (null or "0"))
                {
                    var num = One(numbers?.Root, "num", "numId", number);
                    var abstractId = (string?)num.Element(w + "abstractNumId")?.Attribute(w + "val") ?? throw new InvalidDataException("A native numbering base is missing.");
                    var definition = One(numbers?.Root, "abstractNum", "abstractNumId", abstractId);
                    if (definition.Element(w + "numStyleLink") is not null) { throw new InvalidDataException("Linked numbering styles are outside this tab oracle."); }
                    var level = properties.Attribute(paragraph, "val", "numPr", "ilvl") ?? "0";
                    if (One(definition, "lvl", "ilvl", level).Element(w + "pPr") is { } levelProperties) { layers.Add(levelProperties); }
                    var overrides = num.Elements(w + "lvlOverride").Where(n => (string?)n.Attribute(w + "ilvl") == level).ToArray();
                    if (overrides.Length > 1) { throw new InvalidDataException("A native numbering level is duplicated."); }
                    if (overrides.SingleOrDefault()?.Element(w + "lvl")?.Element(w + "pPr") is { } overrideProperties) { layers.Add(overrideProperties); }
                }
                if (direct is not null) { layers.Add(direct); }
                var direction = properties.Find(paragraph, "bidi"); var rtl = direction is not null && (string?)direction.Attribute(w + "val") is not ("0" or "false" or "off");
                var leading = 0; var hanging = false;
                foreach (var layer in layers)
                {
                    var indent = layer.Element(w + "ind");
                    if ((string?)(indent?.Attribute(w + "start") ?? indent?.Attribute(w + "left")) is { } value) { leading = int.Parse(value, CultureInfo.InvariantCulture); }
                    if (indent?.Attribute(w + "hanging") is { } amount) { hanging = int.Parse(amount.Value, CultureInfo.InvariantCulture) > 0; }
                    else if (indent?.Attribute(w + "firstLine") is not null) { hanging = false; }
                }
                // Hanging indentation implicitly contributes a tab; explicit clears must remove it.
                if (hanging) { stops[leading] = (rtl ? "right" : "left", "none"); }
                foreach (var layer in layers) { Apply(layer); }
                var actual = stops.Select(pair => (Position: pair.Key, Alignment: pair.Value.Alignment == "num" ? rtl ? "right" : "left" : pair.Value.Alignment, pair.Value.Leader)).ToArray();
                var desired = expected.GetProperty("stops").EnumerateArray().Select(stop => (Position: stop.GetProperty("position").GetInt32(), Alignment: stop.GetProperty("alignment").GetString(), Leader: stop.GetProperty("leader").GetString())).ToArray();
                if (actual.Length != desired.Length || actual.Where((stop, i) => i >= desired.Length || stop.Position != desired[i].Position || stop.Alignment != desired[i].Alignment || stop.Leader != desired[i].Leader).Any())
                { errors.Add("Effective paragraph tab stops differ: " + index.ToString(CultureInfo.InvariantCulture)); }

                void Apply(XElement? layer)
                {
                    foreach (var tab in layer?.Element(w + "tabs")?.Elements(w + "tab") ?? [])
                    {
                        if (!int.TryParse((string?)tab.Attribute(w + "pos"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var position))
                        { throw new InvalidDataException("A native tab position is invalid."); }
                        var alignment = (string?)tab.Attribute(w + "val") ?? throw new InvalidDataException("A native tab alignment is missing.");
                        if (alignment == "clear") { stops.Remove(position); }
                        else { stops[position] = (alignment, (string?)tab.Attribute(w + "leader") ?? "none"); }
                    }
                }
                XElement One(XElement? parent, string element, string attribute, string value)
                {
                    var matches = parent?.Elements(w + element).Where(n => (string?)n.Attribute(w + attribute) == value).ToArray() ?? [];
                    return matches.Length == 1 ? matches[0] : throw new InvalidDataException("A native tab numbering binding is missing or duplicated.");
                }
            }
            catch (InvalidDataException error) { errors.Add(error.Message); }
        }
        return errors;
        XElement[] Paragraphs(JsonElement expected)
        {
            if (!expected.TryGetProperty("story", out var story)) { return document.Descendants(w + "p").ToArray(); }
            var kind = story.GetProperty("kind").GetString() ?? ""; var index = story.GetProperty("index").GetInt32();
            if (kind is "footnote" or "endnote")
            {
                var references = document.Descendants(w + (kind + "Reference")).ToArray();
                if (index < 0 || index >= references.Length) { errors.Add("An intended tabbed note reference is missing."); return []; }
                var part = DocumentPackage.RelatedPart(zip, main, kind + "s", errors, true);
                if (part is null) { return []; }
                var id = (string?)references[index].Attribute(w + "id");
                var bodies = Read(part).Root?.Elements(w + kind).Where(n => (string?)n.Attribute(w + "id") == id && (string?)n.Attribute(w + "type") is null or "normal").ToArray() ?? [];
                if (bodies.Length != 1) { errors.Add("An intended tabbed note body is missing or duplicated."); return []; }
                return bodies[0].Descendants(w + "p").ToArray();
            }
            if (kind is "header" or "footer")
            {
                var sections = document.Descendants(w + "sectPr").ToArray();
                if (index < 0 || index >= sections.Length) { errors.Add("An intended tabbed story section is missing."); return []; }
                var role = story.TryGetProperty("role", out var type) ? type.GetString() : "default";
                var references = sections[index].Elements(w + (kind + "Reference")).Where(n => (string?)n.Attribute(w + "type") == role).ToArray();
                if (references.Length != 1) { errors.Add("An intended tabbed story reference is missing or duplicated."); return []; }
                var id = (string?)references[0].Attribute(XName.Get("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships"));
                if (id is null) { errors.Add("An intended tabbed story relationship is missing."); return []; }
                var part = DocumentPackage.RelatedPart(zip, main, kind, id, errors, true);
                return part is null ? [] : Read(part).Descendants(w + "p").ToArray();
            }
            throw new InvalidDataException("Unknown tab intent story kind.");
        }
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }
}

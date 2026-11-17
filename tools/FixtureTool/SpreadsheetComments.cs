using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Source-authored text/font, author, cell binding and visibility/geometry expectations.
// Follow the live OPC graph; an obsolete canonical part is not evidence of preservation.
public static class SpreadsheetComments
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace v = "urn:schemas-microsoft-com:vml"; XNamespace x = "urn:schemas-microsoft-com:office:excel";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace c = "http://schemas.openxmlformats.org/package/2006/content-types";
        var types = Read("[Content_Types].xml");
        var root = Links("").Where(e => (string?)e.Attribute("Type") == r.NamespaceName + "/officeDocument").ToArray();
        Require(root.Length == 1, "The comment workbook root is missing or ambiguous."); if (root.Length != 1) { return errors; }
        var bookPart = Target("", root[0]); var book = Read(bookPart); var bookLinks = Links(bookPart);
        var sheets = book.Descendants(s + "sheet").ToArray(); var specs = intent.GetProperty("comments").EnumerateArray().ToArray();
        Require(sheets.Length == specs.Length, "Comment worksheet count differs.");
        foreach (var spec in specs)
        {
            var selected = sheets.Where(e => (string?)e.Attribute("name") == spec.GetProperty("sheet").GetString()).ToArray();
            Require(selected.Length == 1, "A comment worksheet is missing or ambiguous."); if (selected.Length != 1) { continue; }
            var sheetPart = Related(bookPart, bookLinks, (string?)selected[0].Attribute(r + "id"), "worksheet"); if (sheetPart is null) { continue; }
            var sheet = Read(sheetPart); var links = Links(sheetPart);
            var noteLinks = links.Where(e => (string?)e.Attribute("Type") == r.NamespaceName + "/comments").ToArray();
            var drawings = sheet.Descendants(s + "legacyDrawing").ToArray();
            Require(noteLinks.Length == 1 && drawings.Length == 1, "Note text or live VML drawing is missing or ambiguous.");
            if (noteLinks.Length != 1 || drawings.Length != 1) { continue; }
            var commentPart = Target(sheetPart, noteLinks[0]); var drawingPart = Related(sheetPart, links, (string?)drawings[0].Attribute(r + "id"), "vmlDrawing"); if (drawingPart is null) { continue; }
            Require(Type(commentPart) == "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml", "The comments content type differs.");
            Require(Type(drawingPart) == "application/vnd.openxmlformats-officedocument.vmlDrawing", "The note VML content type differs.");
            var doc = Read(commentPart); var authors = doc.Root?.Element(s + "authors")?.Elements(s + "author").Select(e => ContentExpectations.DecodeXstring(e.Value)).ToArray() ?? [];
            var notes = doc.Descendants(s + "comment").ToArray(); var drawing = Read(drawingPart);
            var shapes = drawing.Descendants(v + "shape").Where(e => (string?)e.Element(x + "ClientData")?.Attribute("ObjectType") == "Note").ToArray();
            var expected = spec.GetProperty("notes").EnumerateArray().ToArray();
            Require(notes.Length == expected.Length && shapes.Length == expected.Length, "Note or VML binding count differs.");
            Require(shapes.Select(e => (string?)e.Attribute("id")).Distinct(StringComparer.Ordinal).Count() == shapes.Length, "Note shape identities are duplicated.");
            foreach (var wanted in expected)
            {
                var address = wanted.GetProperty("cell").GetString(); var matches = notes.Where(e => (string?)e.Attribute("ref") == address).ToArray();
                Require(matches.Length == 1, "Note cell attachment differs."); if (matches.Length != 1) { continue; }
                var note = matches[0];
                var author = int.TryParse((string?)note.Attribute("authorId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id >= 0 && id < authors.Length ? authors[id] : null;
                Require(author == wanted.GetProperty("author").GetString(), "Note author binding differs.");
                var text = note.Element(s + "text"); var actualText = string.Concat(text?.Descendants(s + "t").Select(e => ContentExpectations.DecodeXstring(e.Value)) ?? []);
                Require(actualText == wanted.GetProperty("text").GetString(), "Note text differs.");
                var column = wanted.GetProperty("column").GetInt32(); var row = wanted.GetProperty("row").GetInt32();
                var bound = shapes.Where(e => Number(e.Element(x + "ClientData")?.Element(x + "Column")?.Value) == column
                    && Number(e.Element(x + "ClientData")?.Element(x + "Row")?.Value) == row).ToArray();
                Require(bound.Length == 1, "Note VML cell attachment differs."); if (bound.Length != 1) { continue; }
                var shape = bound[0]; var css = ((string?)shape.Attribute("style") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(e => e.Split(':', 2)).Where(e => e.Length == 2).ToDictionary(e => e[0].Trim(), e => e[1].Trim(), StringComparer.OrdinalIgnoreCase);
                var flag = shape.Element(x + "ClientData")?.Element(x + "Visible");
                var visible = flag is not null && flag.Value is not ("False" or "false" or "f" or "0");
                Require(visible == wanted.GetProperty("visible").GetBoolean(), "Note visibility differs.");
                Require(!css.TryGetValue("visibility", out var visibility) || (visibility == "visible") == visible, "Note visibility declarations conflict.");
                foreach (var (name, key) in new[] { ("margin-left", "x"), ("margin-top", "y"), ("width", "width"), ("height", "height") })
                {
                    if (!wanted.TryGetProperty(key, out var number)) { continue; }
                    Require(css.TryGetValue(name, out var value) && value.EndsWith("pt", StringComparison.Ordinal)
                        && decimal.TryParse(value.AsSpan(0, value.Length - 2), NumberStyles.Number, CultureInfo.InvariantCulture, out var actual) && actual == number.GetDecimal(), "Note physical geometry differs: " + key);
                }
                if (wanted.TryGetProperty("alignment", out var alignment)) { Require(shape.Descendants(x + "TextHAlign").SingleOrDefault()?.Value == alignment.GetString(), "Note alignment differs."); }
                if (wanted.TryGetProperty("shadow", out var shadow)) { CheckShadow(shape, drawing, shadow); }
                if (!wanted.TryGetProperty("runs", out var runs)) { continue; }
                var characters = text?.Elements(s + "r").SelectMany(e =>
                {
                    var props = e.Element(s + "rPr"); var value = ContentExpectations.DecodeXstring(e.Element(s + "t")?.Value ?? "");
                    return value.Select(ch => (ch, Bold: Enabled(props?.Element(s + "b")), Italic: Enabled(props?.Element(s + "i")),
                        Size: Number((string?)props?.Element(s + "sz")?.Attribute("val")), Font: ContentExpectations.DecodeXstring((string?)props?.Element(s + "rFont")?.Attribute("val") ?? ""),
                        Color: (string?)props?.Element(s + "color")?.Attribute("rgb") ?? ""));
                }).ToArray() ?? [];
                var expectedCharacters = runs.EnumerateArray().SelectMany(e => (e.GetProperty("text").GetString() ?? "").Select(ch =>
                    (ch, Bold: e.GetProperty("bold").GetBoolean(), Italic: e.GetProperty("italic").GetBoolean(), Size: e.GetProperty("size").GetInt32(), Font: e.GetProperty("font").GetString() ?? "", Color: e.GetProperty("color").GetString() ?? ""))).ToArray();
                Require(characters.SequenceEqual(expectedCharacters), "Note rich character formatting differs.");
            }
        }
        return errors;

        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing comment graph part: " + part)).Open(); return XDocument.Load(stream); }
        XElement[] Links(string part)
        {
            var slash = part.LastIndexOf('/'); var name = part.Length == 0 ? "_rels/.rels" : part[..(slash + 1)] + "_rels/" + part[(slash + 1)..] + ".rels";
            return zip.GetEntry(name) is null ? [] : Read(name).Root?.Elements().ToArray() ?? [];
        }
        string? Related(string owner, XElement[] links, string? id, string kind)
        {
            var found = links.Where(e => (string?)e.Attribute("Id") == id && (string?)e.Attribute("Type") == r.NamespaceName + "/" + kind).ToArray();
            Require(id is not null && found.Length == 1, "A comment graph relationship is missing or ambiguous: " + kind);
            return id is null || found.Length != 1 ? null : Target(owner, found[0]);
        }
        string Target(string owner, XElement link)
        {
            if ((string?)link.Attribute("TargetMode") == "External") { throw new InvalidDataException("A note graph target must be internal."); }
            return Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + owner), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
        }
        string Type(string part) => (string?)types.Root?.Elements(c + "Override").SingleOrDefault(e => (string?)e.Attribute("PartName") == "/" + part)?.Attribute("ContentType")
            ?? (string?)types.Root?.Elements(c + "Default").SingleOrDefault(e => (string?)e.Attribute("Extension") == Path.GetExtension(part).TrimStart('.'))?.Attribute("ContentType") ?? "";
        static int Number(string? value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : int.MinValue;
        static bool Enabled(XElement? element) => element is not null && (string?)element.Attribute("val") is not ("0" or "false");

        void CheckShadow(XElement shape, XDocument drawing, JsonElement expected)
        {
            // Resolve the live shape type as well: a shadow on an unused shape proves nothing.
            var reference = (string?)shape.Attribute("type") ?? "";
            var definitions = drawing.Descendants(v + "shapetype").Where(e => "#" + (string?)e.Attribute("id") == reference).ToArray();
            Require(definitions.Length == 1 && !definitions.Any(e => e.Elements(v + "shadow").Any()), "Note shadow template is missing, ambiguous or carries an unqualified effect.");
            var effects = shape.Elements(v + "shadow").ToArray();
            Require(effects.Length <= 1, "Note shadows are duplicated.");
            var effect = effects.FirstOrDefault();
            // VML defaults to off; type and opacity default to single and full.
            var active = effect is not null && (string?)effect.Attribute("on") is "t" or "true" or "True" or "1";
            if (expected.ValueKind == JsonValueKind.Null) { Require(!active, "An inactive note has a shadow."); return; }
            Require(active, "The note shadow is missing or disabled."); if (effect is null) { return; }
            Require(((string?)effect.Attribute("type") ?? "single") == "single", "Note shadow type differs.");
            Require(!effect.Attributes().Any(a => a.Name.LocalName is "matrix" or "origin" or "offset2" or "color2")
                && (string?)effect.Attribute("obscured") is null or "f" or "false" or "0", "Note shadow has another transform or silhouette policy.");
            Require(string.Equals((string?)effect.Attribute("color"), "#" + expected.GetProperty("color").GetString(), StringComparison.OrdinalIgnoreCase), "Note shadow RGB differs.");
            // Excel resolves the shadow RGB through its legacy note-background role.
            var fill = ((string?)shape.Attribute("fillcolor") ?? "").Replace(" ", "", StringComparison.Ordinal);
            Require(fill.Equals("#ffffe1[80]", StringComparison.OrdinalIgnoreCase) || fill.Equals("infoBackground[80]", StringComparison.OrdinalIgnoreCase), "Note shadow color role differs.");
            var opacity = (string?)effect.Attribute("opacity") ?? "1";
            var scale = opacity.EndsWith('%') ? 100m : opacity.EndsWith('f') ? 65536m : 1m;
            var digits = scale == 1m ? opacity : opacity[..^1];
            Require(decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
                && amount >= 0 && amount <= scale && amount / scale * 100000m == expected.GetProperty("opacity").GetDecimal(), "Note shadow opacity differs.");
            var offset = ((string?)effect.Attribute("offset") ?? "2pt,2pt").Split(',');
            Require(offset.Length == 2 && Length(offset[0]) == expected.GetProperty("x").GetDecimal()
                && Length(offset[1]) == expected.GetProperty("y").GetDecimal(), "Note shadow physical offset differs.");
        }

        static decimal? Length(string text)
        {
            text = text.Trim(); if (text.Length < 3) { return null; }
            var unit = text[^2..];
            var factor = unit switch { "pt" => 1m, "pc" => 12m, "in" => 72m, "cm" => 3600m / 127m, "mm" => 360m / 127m, _ => 0m };
            return factor != 0m && decimal.TryParse(text.AsSpan(0, text.Length - 2), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var value) ? value * factor : null;
        }
    }
}

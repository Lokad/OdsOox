using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Interprets native commands independently of the source reader. Expectations describe
// visible text/fields, formatting and geometry, rather than serialized command strings.
public static class PrintStoryExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var roots = Read("_rels/.rels").Root?.Elements().Where(e => ((string?)e.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).ToArray() ?? [];
        Require(roots.Length == 1, "The print-story workbook relationship is missing or ambiguous."); if (roots.Length != 1) { return errors; }
        var workbookPart = Resolve("", roots[0]); var workbook = Read(workbookPart); var slash = workbookPart.LastIndexOf('/');
        var relationships = Read(workbookPart[..(slash + 1)] + "_rels/" + workbookPart[(slash + 1)..] + ".rels").Root?.Elements().ToArray() ?? [];
        var sheets = workbook.Descendants(s + "sheet").ToArray(); var expected = intent.GetProperty("printStories").EnumerateArray().ToArray();
        Require(sheets.Length == expected.Length, "Print-story sheet count differs.");
        foreach (var item in expected)
        {
            var sheet = sheets.SingleOrDefault(e => (string?)e.Attribute("name") == item.GetProperty("sheet").GetString());
            Require(sheet is not null, "A printed sheet is missing."); if (sheet is null) { continue; }
            var links = relationships.Where(e => (string?)e.Attribute("Id") == (string?)sheet.Attribute(r + "id") && ((string?)e.Attribute("Type"))?.EndsWith("/worksheet", StringComparison.Ordinal) == true).ToArray();
            Require(links.Length == 1, "A print-story worksheet relationship is missing or ambiguous."); if (links.Length != 1) { continue; }
            var native = Read(Resolve(workbookPart, links[0])); var h = native.Root?.Element(s + "headerFooter");
            Require(h is not null, "Printed header/footer settings are missing."); if (h is null) { continue; }
            Require(Flag(h, "differentOddEven", false) == item.GetProperty("even").GetBoolean(), "Odd/even print-story activation differs.");
            Require(Flag(h, "differentFirst", false) == item.GetProperty("first").GetBoolean(), "First-page print-story activation differs.");
            Require(Flag(h, "scaleWithDoc", true) && Flag(h, "alignWithMargins", true), "Header/footer scaling or margin alignment differs.");
            foreach (var margin in item.GetProperty("margins").EnumerateObject())
            {
                var actual = (double?)native.Root?.Element(s + "pageMargins")?.Attribute(margin.Name) ?? double.NaN;
                Require(Math.Abs(actual - margin.Value.GetDouble()) < 1e-9, "Print-story margin differs: " + margin.Name);
            }
            var expectedStories = item.GetProperty("stories").EnumerateObject().ToArray();
            Require(h.Elements().All(e => expectedStories.Any(p => p.Name == e.Name.LocalName)), "Unexpected native print story.");
            foreach (var story in expectedStories)
            {
                var nodes = h.Elements(s + story.Name).ToArray(); Require(nodes.Length == 1, "A print story is missing or duplicated: " + story.Name);
                if (nodes.Length != 1) { continue; }
                var actual = Decode(DecodeXstring(nodes[0].Value), errors);
                var wanted = story.Value.EnumerateArray().Select(e => new Run(e.GetProperty("region").GetString() ?? "", e.GetProperty("text").GetString() ?? "",
                    new Font(e.GetProperty("font").GetString() ?? "", e.GetProperty("size").GetInt32(), e.GetProperty("bold").GetBoolean(), e.GetProperty("italic").GetBoolean(),
                        e.GetProperty("underline").GetString() ?? "", e.GetProperty("strike").GetBoolean(), e.GetProperty("color").GetString() ?? ""))).ToArray();
                Require(actual.SequenceEqual(wanted), "Printed text, fields, sections or font runs differ: " + story.Name);
            }
        }
        return errors;
        void Require(bool value, string description) { if (!value) { errors.Add(description); } }
        bool Flag(XElement e, string name, bool fallback)
        {
            if (e.Attribute(name) is not { } a) { return fallback; }
            Require(a.Value is "0" or "1" or "false" or "true", "A print-story flag is invalid."); return a.Value is "1" or "true";
        }
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing part: " + part)).Open(); return XDocument.Load(stream); }
        string Resolve(string owner, XElement link)
        {
            if ((string?)link.Attribute("TargetMode") == "External") { throw new InvalidDataException("An office/worksheet target must be internal."); }
            return Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + owner), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
        }
    }

    private sealed record Font(string Name, int Size, bool Bold, bool Italic, string Underline, bool Strike, string Color);
    private sealed record Run(string Region, string Text, Font Font);
    private static string DecodeXstring(string value)
    {
        var output = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (i + 6 < value.Length && value[i] == '_' && value[i + 1] == 'x' && value[i + 6] == '_'
                && ushort.TryParse(value.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
            { output.Append((char)code); i += 6; }
            else { output.Append(value[i]); }
        }
        return output.ToString();
    }
    private static IReadOnlyList<Run> Decode(string text, List<string> errors)
    {
        var regions = new Dictionary<char, List<Run>> { ['L'] = [], ['C'] = [], ['R'] = [] };
        var fonts = new Dictionary<char, Font>();
        var region = 'C'; var font = new Font("Arial", 10, false, false, "none", false, "000000");
        var literal = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '&')
            {
                if (text[i] is '{' or '}') { literal.Append(text[i]); }
                literal.Append(text[i]); continue;
            }
            if (++i == text.Length) { errors.Add("A print command is incomplete."); break; }
            var command = text[i];
            if (command == '&') { literal.Append('&'); continue; }
            if (command is 'P' or 'N' or 'A' or 'F' or 'Z' or 'D' or 'T') { literal.Append('{').Append(command).Append('}'); continue; }
            Flush();
            if (command is 'L' or 'C' or 'R')
            { fonts[region] = font; region = command; font = fonts.GetValueOrDefault(region) ?? new("Arial", 10, false, false, "none", false, "000000"); }
            else if (command == '"')
            {
                var end = text.IndexOf('"', i + 1);
                if (end < 0) { errors.Add("A print font command is incomplete."); break; }
                var parts = text[(i + 1)..end].Split(',');
                if (parts.Length is < 1 or > 2) { errors.Add("A print font command is invalid."); break; }
                var face = parts.Length == 2 ? parts[1] : "Regular";
                font = font with { Name = parts[0], Bold = face.Contains("bold", StringComparison.OrdinalIgnoreCase), Italic = face.Contains("italic", StringComparison.OrdinalIgnoreCase) }; i = end;
            }
            else if (command is >= '0' and <= '9')
            {
                var start = i; while (i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])) { i++; }
                font = font with { Size = int.Parse(text.AsSpan(start, i - start + 1), CultureInfo.InvariantCulture) };
            }
            else if (command == 'K' && i + 6 < text.Length) { font = font with { Color = text.Substring(i + 1, 6).ToUpperInvariant() }; i += 6; }
            else if (command == 'U') { font = font with { Underline = font.Underline == "single" ? "none" : "single" }; }
            else if (command == 'E') { font = font with { Underline = font.Underline == "double" ? "none" : "double" }; }
            else if (command == 'S') { font = font with { Strike = !font.Strike }; }
            else { errors.Add("An unqualified print command occurred: " + command); }
        }
        Flush(); return new[] { 'L', 'C', 'R' }.SelectMany(c => regions[c]).ToArray();
        void Flush()
        {
            if (literal.Length == 0) { return; }
            var list = regions[region]; var value = literal.ToString(); literal.Clear();
            if (list.Count != 0 && list[^1].Font == font) { list[^1] = list[^1] with { Text = list[^1].Text + value }; }
            else { list.Add(new(region.ToString(), value, font)); }
        }
    }
}

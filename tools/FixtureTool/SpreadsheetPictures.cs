using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Resolves live workbook/worksheet/drawing/image relationships and interprets anchor behavior.
// Package normalization and source/reference export are deliberately separate checks.
public static class SpreadsheetPictures
{
    private sealed record Picture(string Name, string? Title, string? Description, string Anchor, string ImageSha256,
        bool FlipHorizontal, bool FlipVertical, decimal Opacity, PictureCrop? Crop, int Rotation, long[] Start, long[] End, long[] Position, long[] Extent, PicturePart? Fallback, XElement Drawing);
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace x = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        var types = Read("[Content_Types].xml");
        var resources = new Dictionary<string, PicturePart>(StringComparer.Ordinal);
        var roots = Read("_rels/.rels").Root?.Elements().Where(e => ((string?)e.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).ToArray() ?? [];
        Require(roots.Length == 1, "The picture workbook relationship is missing or ambiguous."); if (roots.Length != 1) { return errors; }
        var workbookPart = Target("", roots[0]); var workbook = Read(workbookPart); var workbookLinks = Relationships(workbookPart);
        var expected = intent.GetProperty("pictures"); var expectedSheets = expected.GetProperty("sheets").EnumerateArray().ToArray();
        var sheets = workbook.Descendants(s + "sheet").ToArray(); Require(sheets.Length == expectedSheets.Length, "Picture worksheet count differs.");
        foreach (var spec in expectedSheets)
        {
            var matches = sheets.Where(e => (string?)e.Attribute("name") == spec.GetProperty("sheet").GetString()).ToArray();
            Require(matches.Length == 1, "A picture worksheet is missing or ambiguous."); if (matches.Length != 1) { continue; }
            var part = Related(workbookPart, workbookLinks, (string?)matches[0].Attribute(r + "id"), "worksheet"); if (part is null) { continue; }
            var sheet = Read(part); var drawings = sheet.Descendants(s + "drawing").ToArray();
            Require(drawings.Length == 1, "A worksheet drawing is missing or ambiguous."); if (drawings.Length != 1) { continue; }
            var drawingPart = Related(part, Relationships(part), (string?)drawings[0].Attribute(r + "id"), "drawing"); if (drawingPart is null) { continue; }
            Require(Type(drawingPart) == "application/vnd.openxmlformats-officedocument.drawing+xml", "A drawing content type differs.");
            var links = Relationships(drawingPart); var drawing = Read(drawingPart); var actual = new List<Picture>(); var ids = new HashSet<long>();
            foreach (var anchor in drawing.Root?.Elements() ?? [])
            {
                if (anchor.Name.LocalName == "extLst") { continue; }
                Require(anchor.Name == x + "absoluteAnchor" || anchor.Name == x + "oneCellAnchor" || anchor.Name == x + "twoCellAnchor", "An unknown picture anchor occurred.");
                var pictures = anchor.Elements(x + "pic").ToArray(); Require(pictures.Length == 1, "A drawing anchor is not one picture."); if (pictures.Length != 1) { continue; }
                var pic = pictures[0]; var props = pic.Element(x + "nvPicPr")?.Element(x + "cNvPr");
                Require(props is not null && ids.Add(Number(props, "id")) && Number(props, "id") > 0, "Picture drawing identities are missing or duplicated.");
                var blip = pic.Element(x + "blipFill")?.Element(a + "blip");
                var binding = NativeImageBinding.Read(blip, id =>
                {
                    var imagePart = Related(drawingPart, links, id, "image");
                    return imagePart is null ? null : Resource(imagePart);
                }, errors);
                if (binding is null) { continue; }
                var transform = pic.Element(x + "spPr")?.Element(a + "xfrm");
                var mode = anchor.Name.LocalName switch { "absoluteAnchor" => "absolute", "oneCellAnchor" => "oneCell", _ => (string?)anchor.Attribute("editAs") ?? "twoCell" };
                var extent = anchor.Element(x + "ext") ?? transform?.Element(a + "ext");
                var position = anchor.Element(x + "pos") ?? transform?.Element(a + "off");
                var rotation = (int?)transform?.Attribute("rot") ?? 0;
                if (rotation != 0 && anchor.Name == x + "absoluteAnchor")
                {
                    Require(Pair(position, "x", "y").SequenceEqual(Pair(transform?.Element(a + "off"), "x", "y"))
                        && Pair(extent, "cx", "cy").SequenceEqual(Pair(transform?.Element(a + "ext"), "cx", "cy")),
                        "An absolute rotated picture has inconsistent anchor and shape bounds.");
                }
                actual.Add(new((string?)props?.Attribute("name") ?? "", (string?)props?.Attribute("title"), (string?)props?.Attribute("descr"), mode,
                    binding.Primary.Sha256, Flag(transform, "flipH"), Flag(transform, "flipV"), NativeImageOpacity.Read(blip, errors), NativeImageCrop.Read(blip?.Parent, errors), rotation,
                    Marker(anchor.Element(x + "from")), Marker(anchor.Element(x + "to")), Pair(position, "x", "y"), Pair(extent, "cx", "cy"), binding.Fallback, pic));
            }
            var wanted = spec.GetProperty("placements").EnumerateArray().ToArray();
            Require(actual.Count == wanted.Length, "Picture placement count differs.");
            for (var i = 0; i < Math.Min(actual.Count, wanted.Length); i++)
            {
                var p = actual[i]; var e = wanted[i];
                if (e.TryGetProperty("shadow", out var shadow)) { errors.AddRange(NativeDrawingShadow.Check(p.Drawing, shadow)); }
                Require(p.Name == e.GetProperty("name").GetString() && p.Title == e.GetProperty("title").GetString()
                    && p.Description == e.GetProperty("description").GetString(), "Picture name/title/description differs.");
                Require(p.Anchor == e.GetProperty("anchor").GetString(), "Picture move/resize policy differs.");
                Require(p.ImageSha256 == e.GetProperty("imageSha256").GetString(), "A picture is bound to different media bytes.");
                var fallback = e.TryGetProperty("fallback", out var compatible) ? JsonSerializer.Deserialize<PicturePart>(compatible.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) : null;
                Require(p.Fallback == fallback, "A picture has another compatibility image binding.");
                Require(p.FlipHorizontal == e.GetProperty("flipHorizontal").GetBoolean() && p.FlipVertical == e.GetProperty("flipVertical").GetBoolean(), "Picture mirroring differs.");
                Require(p.Opacity == (e.TryGetProperty("opacity", out var opacity) ? opacity.GetDecimal() : 100000), "Picture opacity differs.");
                var crop = e.TryGetProperty("crop", out var sourceRectangle) ? JsonSerializer.Deserialize<PictureCrop>(sourceRectangle.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) : null;
                Require(p.Crop == crop, "Picture crop differs.");
                Require(p.Rotation == (e.TryGetProperty("rotation", out var rotation) ? rotation.GetInt32() : 0), "Picture rotation differs.");
                foreach (var (property, value) in new[] { ("start", p.Start), ("end", p.End), ("position", p.Position), ("extent", p.Extent) })
                { if (e.TryGetProperty(property, out var numbers)) { Require(value.SequenceEqual(numbers.EnumerateArray().Select(n => n.GetInt64())), "Picture geometry differs: " + property); } }
            }
        }
        var media = new List<(string Hash, string Type)>();
        foreach (var entry in zip.Entries)
        {
            var type = Type(entry.FullName); if (type is not ("image/png" or "image/jpeg" or "image/svg+xml")) { continue; }
            media.Add((Resource(entry.FullName).Sha256, type));
        }
        var wantedMedia = expected.GetProperty("media").EnumerateArray().Select(e => (e.GetProperty("sha256").GetString() ?? "", e.GetProperty("type").GetString() ?? "")).ToList();
        Require(media.OrderBy(e => e).SequenceEqual(wantedMedia.OrderBy(e => e)), "Retained original media count, MIME identities or payload bytes differ.");
        return errors;

        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        PicturePart Resource(string part)
        {
            if (resources.TryGetValue(part, out var found)) { return found; }
            using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing picture bytes.")).Open();
            found = new(Type(part), Convert.ToHexString(SHA256.HashData(stream))); resources.Add(part, found); return found;
        }
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing picture graph part: " + part)).Open(); return XDocument.Load(stream); }
        XElement[] Relationships(string owner)
        { var slash = owner.LastIndexOf('/'); return Read(owner[..(slash + 1)] + "_rels/" + owner[(slash + 1)..] + ".rels").Root?.Elements().ToArray() ?? []; }
        string? Related(string owner, XElement[] links, string? id, string type)
        {
            var matches = links.Where(e => (string?)e.Attribute("Id") == id && ((string?)e.Attribute("Type"))?.EndsWith("/" + type, StringComparison.Ordinal) == true).ToArray();
            Require(id is not null && matches.Length == 1, "A picture graph relationship is missing or ambiguous: " + type);
            return id is null || matches.Length != 1 ? null : Target(owner, matches[0]);
        }
        string Target(string owner, XElement link)
        {
            if ((string?)link.Attribute("TargetMode") == "External") { throw new InvalidDataException("A native picture graph target must be internal."); }
            return Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + owner), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
        }
        string Type(string part) => (string?)types.Root?.Elements(ct + "Override").SingleOrDefault(e => (string?)e.Attribute("PartName") == "/" + part)?.Attribute("ContentType")
            ?? (string?)types.Root?.Elements(ct + "Default").SingleOrDefault(e => (string?)e.Attribute("Extension") == Path.GetExtension(part).TrimStart('.'))?.Attribute("ContentType") ?? "";
        long Number(XElement? element, string name) => long.TryParse((string?)element?.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : long.MinValue;
        long[] Pair(XElement? element, string first, string second) => element is null ? [] : [Number(element, first), Number(element, second)];
        long[] Marker(XElement? element) => element is null ? [] : new[] { "col", "row", "colOff", "rowOff" }
            .Select(name => long.TryParse(element.Element(x + name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : long.MinValue).ToArray();
        bool Flag(XElement? element, string name)
        {
            var value = (string?)element?.Attribute(name); Require(value is null or "1" or "true" or "0" or "false", "A native picture flag is malformed."); return value is "1" or "true";
        }
    }
}

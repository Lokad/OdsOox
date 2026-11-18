using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal static class SpreadsheetGroups
{
    public static IReadOnlyList<string> Check(ZipArchive zip, JsonElement intent)
    {
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace x = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        List<string> errors = [];
        var binding = NativeWorksheet.Bind(zip, intent.GetProperty("sheet").GetString() ?? "", errors);
        if (binding is null) { return errors; }
        var link = binding.Value.Sheet.Root?.Elements(s + "drawing").ToArray() ?? [];
        if (link.Length != 1) { errors.Add("Expected one live worksheet drawing."); return errors; }
        var part = DocumentPackage.RelatedPart(zip, binding.Value.Part, "drawing", (string?)link[0].Attribute(r + "id"), errors, true);
        if (part is null) { return errors; }
        var anchors = Read(part).Root?.Elements().ToArray() ?? [];
        HashSet<uint> ids = [];
        var current = 0;
        foreach (var group in intent.GetProperty("drawingGroups").EnumerateArray())
        {
            foreach (var expected in group.GetProperty("anchors").EnumerateArray())
            {
                if (current == anchors.Length) { errors.Add("A group anchor is missing."); return errors; }
                var anchor = anchors[current++];
                Require(anchor.Name == x + expected.GetProperty("kind").GetString()!, "Group anchor kind differs.");
                Require((string?)anchor.Attribute("editAs") is null or "twoCell", "Group move and size policy differs.");
                foreach (var (property, node, keys) in new[]
                {
                    ("position", anchor.Element(x + "pos"), new[] { "@x", "@y" }),
                    ("extent", anchor.Element(x + "ext"), new[] { "@cx", "@cy" }),
                    ("from", anchor.Element(x + "from"), new[] { "col", "row", "colOff", "rowOff" }),
                    ("to", anchor.Element(x + "to"), new[] { "col", "row", "colOff", "rowOff" })
                })
                {
                    if (expected.TryGetProperty(property, out var value)) { CheckFields(node, keys, value, property); }
                    else { Require(node is null, "Unexpected group anchor geometry: " + property); }
                }
                var children = anchor.Elements(x + "grpSp").ToArray();
                if (children.Length != 1) { errors.Add("The anchor does not contain one native group."); continue; }
                Member(children[0], group);
            }
        }
        Require(current == anchors.Length, "Unexpected anchors remain after checking the groups.");
        return errors;

        void Member(XElement node, JsonElement expected)
        {
            var kind = expected.GetProperty("kind").GetString();
            var (tag, identityElement, propertyElement) = kind switch
            {
                "group" => ("grpSp", "nvGrpSpPr", "grpSpPr"),
                "picture" => ("pic", "nvPicPr", "spPr"),
                "chart" => ("graphicFrame", "nvGraphicFramePr", ""),
                _ => ("sp", "nvSpPr", "spPr")
            };
            var name = expected.GetProperty("name").GetString();
            Require(node.Name == x + tag, "Drawing kind differs: " + name);
            var identity = node.Element(x + identityElement)?.Element(x + "cNvPr");
            Require(uint.TryParse((string?)identity?.Attribute("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && id > 0 && ids.Add(id), "Group and member drawing IDs must be distinct and nonzero.");
            Require((string?)identity?.Attribute("name") == name, "Drawing name or member order differs: " + name);
            foreach (var (property, attribute) in new[] { ("title", "title"), ("description", "descr") })
            { Require((string?)identity?.Attribute(attribute) == (expected.TryGetProperty(property, out var value) ? value.GetString() : null), "Drawing alternative metadata differs: " + name); }
            var properties = kind == "chart" ? node : node.Element(x + propertyElement);
            var transform = properties?.Element((kind == "chart" ? x : a) + "xfrm");
            CheckFields(transform?.Element(a + "off"), ["@x", "@y"], expected.GetProperty("offset"), name + " offset");
            CheckFields(transform?.Element(a + "ext"), ["@cx", "@cy"], expected.GetProperty("extent"), name + " extent");
            switch (kind)
            {
                case "group":
                    CheckFields(transform?.Element(a + "chOff"), ["@x", "@y"], expected.GetProperty("offset"), name + " child offset");
                    CheckFields(transform?.Element(a + "chExt"), ["@cx", "@cy"], expected.GetProperty("extent"), name + " child extent");
                    var members = node.Elements().Where(e => e.Name != x + "nvGrpSpPr" && e.Name != x + "grpSpPr").ToArray();
                    var children = expected.GetProperty("members").EnumerateArray().ToArray();
                    Require(members.Length == children.Length, "Drawing group member count differs: " + name);
                    for (var index = 0; index < Math.Min(members.Length, children.Length); index++) { Member(members[index], children[index]); }
                    break;
                case "picture":
                    var embed = (string?)node.Element(x + "blipFill")?.Element(a + "blip")?.Attribute(r + "embed");
                    if (Related("image", embed) is { } media)
                    {
                        using var stream = zip.GetEntry(media)!.Open();
                        Require(Convert.ToHexString(SHA256.HashData(stream)) == expected.GetProperty("sha256").GetString(), "Group picture payload differs.");
                    }
                    break;
                case "chart":
                    var reference = (string?)node.Element(a + "graphic")?.Element(a + "graphicData")?.Element(c + "chart")?.Attribute(r + "id");
                    if (Related("chart", reference) is { } chart)
                    {
                        var formulas = Read(chart).Descendants(c + "f").Select(e => e.Value);
                        Require(formulas.SequenceEqual(expected.GetProperty("formulas").EnumerateArray().Select(e => e.GetString())), "Grouped chart live formulas differ.");
                    }
                    break;
                default:
                    Require((string?)properties?.Element(a + "prstGeom")?.Attribute("prst") == kind, "Group member primitive differs: " + name);
                    Require((string?)properties?.Element(a + "solidFill")?.Element(a + "srgbClr")?.Attribute("val")
                        == expected.GetProperty("fill").GetString(), "Group member fill differs: " + name);
                    break;
            }
        }

        string? Related(string kind, string? id)
        {
            if (string.IsNullOrEmpty(id)) { errors.Add("A group member has no live " + kind + " link."); return null; }
            return DocumentPackage.RelatedPart(zip, part, kind, id, errors, true);
        }
        XDocument Read(string entry) { using var stream = zip.GetEntry(entry)!.Open(); return XDocument.Load(stream); }
        void CheckFields(XElement? node, string[] keys, JsonElement values, string label)
        {
            var actual = keys.Select(key => key[0] == '@' ? (long?)node?.Attribute(key[1..]) : (long?)node?.Element(x + key));
            Require(node is not null && actual.SequenceEqual(values.EnumerateArray().Select(e => (long?)e.GetInt64())), "Drawing geometry differs: " + label);
        }
        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
    }
}

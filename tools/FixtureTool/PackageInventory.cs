using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Decode source metadata separately from the runtime parser and follow the current native roles.
public static class PackageInventory
{
    public static IReadOnlyList<string> Check(string path, JsonElement expected)
    {
        const string vocabulary = "urn:lokad:odsoox:source-package:1";
        const string officeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
        const string packageVocabulary = "http://docs.oasis-open.org/ns/office/1.2/meta/pkg#";
        XNamespace data = vocabulary;
        XNamespace properties = "http://schemas.openxmlformats.org/officeDocument/2006/customXml";
        using var zip = ZipFile.OpenRead(path);
        var errors = new List<string>();
        var main = Target("", "officeDocument");
        if (main.Length == 0) { return errors; }
        var root = Read(main).Root;
        Require(root?.Name == XName.Get("workbook", "http://schemas.openxmlformats.org/spreadsheetml/2006/main")
            || root?.Name == XName.Get("document", "http://schemas.openxmlformats.org/wordprocessingml/2006/main"), "The inventory content binding does not reach a native document.");
        var candidates = new List<(string Part, XDocument Xml)>();
        foreach (var link in Links(main).Where(link => (string?)link.Attribute("Type") == officeRelationships + "customXml"))
        {
            var part = Resolve(main, link);
            if (part.Length == 0) { continue; }
            var xml = Read(part);
            if (xml.Root?.Name == data + "sourcePackage") { candidates.Add((part, xml)); }
        }
        Require(candidates.Count == 1, "The source inventory data binding is missing or ambiguous.");
        if (candidates.Count != 1) { return errors; }
        var inventory = candidates[0];
        var triples = inventory.Xml.Root?.Elements(data + "statement").Select(node => (
            Subject: (string?)node.Attribute("subject"), Predicate: (string?)node.Attribute("predicate"), Resource: (string?)node.Attribute("resource"))).ToHashSet() ?? [];
        var authored = expected.EnumerateArray().Select(row => (Subject: row[0].GetString(), Predicate: row[1].GetString(), Resource: row[2].GetString())).ToHashSet();
        Require(triples.SetEquals(authored), "Source inventory statements differ.");
        var sources = authored.Select(triple => triple.Subject).Concat(authored.Where(triple => triple.Predicate == packageVocabulary + "hasPart").Select(triple => triple.Resource)).ToHashSet();
        var resources = inventory.Xml.Root?.Elements(data + "resource").ToArray() ?? [];
        Require(resources.Length == sources.Count, "Source inventory resource identities differ.");
        foreach (var source in sources)
        {
            var found = resources.Where(node => (string?)node.Attribute("source") == source).ToArray();
            Require(found.Length == 1, "An inventory resource binding is missing or duplicated.");
            if (found.Length != 1) { continue; }
            var binding = source switch { "" => "package", "content.xml" => "officeDocument", "styles.xml" => "styles", _ => "unsupported" };
            Require((string?)found[0].Attribute("binding") == binding && binding != "unsupported", "An inventory resource has the wrong native role.");
            if (binding == "styles")
            {
                var styles = Target(main, "styles");
                if (styles.Length != 0) { Require(Read(styles).Root?.Name == XName.Get(root?.Name.LocalName == "workbook" ? "styleSheet" : "styles", root?.Name.NamespaceName ?? ""), "The inventory styles binding does not reach native styles."); }
            }
        }
        var storePart = Target(inventory.Part, "customXmlProps");
        if (storePart.Length != 0)
        {
            var store = Read(storePart).Root;
            Require(store?.Name == properties + "datastoreItem" && Guid.TryParse((string?)store.Attribute(properties + "itemID"), out _), "The inventory data store has no valid identity.");
            Require(store?.Descendants(properties + "schemaRef").Any(node => (string?)node.Attribute(properties + "uri") == vocabulary) == true, "The inventory data store does not advertise its source vocabulary.");
        }
        return errors;

        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        XDocument Read(string part)
        {
            var entry = zip.GetEntry(part);
            if (entry is null) { errors.Add("Missing inventory binding target: " + part); return new(); }
            using var stream = entry.Open();
            return XDocument.Load(stream);
        }
        IEnumerable<XElement> Links(string origin)
        {
            var slash = origin.LastIndexOf('/');
            var part = origin.Length == 0 ? "_rels/.rels" : origin[..(slash + 1)] + "_rels/" + origin[(slash + 1)..] + ".rels";
            return Read(part).Root?.Elements() ?? [];
        }
        string Target(string origin, string kind)
        {
            var found = Links(origin).Where(link => (string?)link.Attribute("Type") == officeRelationships + kind).ToArray();
            Require(found.Length == 1, "A required inventory relationship is missing or ambiguous: " + kind);
            return found.Length == 1 ? Resolve(origin, found[0]) : "";
        }
        string Resolve(string origin, XElement link)
        {
            if ((string?)link.Attribute("TargetMode") is null or "Internal"
                && Uri.TryCreate(new Uri("https://package.invalid/" + origin), (string?)link.Attribute("Target"), out var target)
                && target.Scheme == "https" && target.Host == "package.invalid" && target.Query.Length == 0 && target.Fragment.Length == 0)
            { return Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/')); }
            errors.Add("An inventory relationship is not an internal package target.");
            return "";
        }
    }
}

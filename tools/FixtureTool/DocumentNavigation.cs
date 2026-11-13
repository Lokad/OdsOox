using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public sealed record DocumentPosition(int Paragraph, int Offset);
public sealed record BookmarkRange(string Name, DocumentPosition Start, DocumentPosition End);
public sealed record DocumentHyperlink(DocumentPosition Start, int Length, string? Target, string? Anchor, string? Tooltip, string? Frame);
public sealed record DocumentNavigation(IReadOnlyList<BookmarkRange> Bookmarks, IReadOnlyList<DocumentHyperlink> Links, IReadOnlyList<string> Errors)
{
    public static DocumentNavigation Read(string path)
        => Read(path, "word/document.xml");
    public static DocumentNavigation Read(string path, string documentPart)
    {
        using var zip = ZipFile.OpenRead(path);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        var document = ReadPart(documentPart);
        var relationshipPart = Path.GetDirectoryName(documentPart)?.Replace('\\', '/') + "/_rels/" + Path.GetFileName(documentPart) + ".rels";
        var relationships = (zip.GetEntry(relationshipPart) is null ? new XDocument() : ReadPart(relationshipPart)).Descendants(rel + "Relationship")
            .ToDictionary(e => (string?)e.Attribute("Id") ?? "");
        var starts = new Dictionary<string, (string Name, DocumentPosition Position)>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var ranges = new List<BookmarkRange>();
        var links = new List<DocumentHyperlink>();
        var errors = new List<string>();
        var paragraph = -1;
        var offset = 0;
        foreach (var element in document.Descendants())
        {
            var position = new DocumentPosition(Math.Max(0, paragraph), offset);
            if (element.Name == w + "p") { paragraph++; offset = 0; }
            else if (element.Name == w + "t") { offset += element.Value.Length; }
            else if (element.Name == w + "br" && (string?)element.Attribute(w + "type") is null or "textWrapping" || element.Name == w + "tab" && element.Parent?.Name == w + "r") { offset++; }
            else if (element.Name == w + "drawing" && element.Elements().Any(e => e.Name.LocalName == "inline")) { offset++; }
            else if (element.Name == w + "bookmarkStart")
            {
                var name = (string?)element.Attribute(w + "name") ?? "";
                var id = (string?)element.Attribute(w + "id") ?? "";
                var newName = names.Add(name);
                var uniqueId = ids.Add(id);
                var newId = starts.TryAdd(id, (name, position));
                if (!newName || !uniqueId || !newId) { errors.Add("Duplicate native bookmark name/ID."); }
            }
            else if (element.Name == w + "bookmarkEnd")
            {
                var id = (string?)element.Attribute(w + "id") ?? "";
                if (!starts.Remove(id, out var start)) { errors.Add("Native bookmark end has no start."); }
                else { ranges.Add(new(start.Name, start.Position, position)); }
            }
            else if (element.Name == w + "hyperlink")
            {
                var id = (string?)element.Attribute(r + "id");
                string? target = null;
                if (id is not null)
                {
                    if (!relationships.TryGetValue(id, out var relationship)
                        || (string?)relationship.Attribute("TargetMode") != "External"
                        || (string?)relationship.Attribute("Type") != r.NamespaceName + "/hyperlink") { errors.Add("Unresolved hyperlink relationship."); }
                    else { target = (string?)relationship.Attribute("Target"); }
                }
                var text = string.Concat(element.Descendants().Select(e => e.Name == w + "t" ? e.Value : e.Name == w + "br" && (string?)e.Attribute(w + "type") is null or "textWrapping" ? "\n" : e.Name == w + "tab" && e.Parent?.Name == w + "r" ? "\t" : e.Name == w + "drawing" && e.Elements().Any(child => child.Name.LocalName == "inline") ? "\uFFFC" : ""));
                links.Add(new(position, text.Length, target, (string?)element.Attribute(w + "anchor"), (string?)element.Attribute(w + "tooltip"), (string?)element.Attribute(w + "tgtFrame")));
            }
        }
        if (starts.Count != 0) { errors.Add("Native bookmark start has no end."); }
        foreach (var entry in zip.Entries.Where(e => e.FullName is "word/document.xml" or "word/footnotes.xml" or "word/endnotes.xml" || e.FullName.StartsWith("word/header", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal) || e.FullName.StartsWith("word/footer", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        { foreach (var bookmark in ReadPart(entry.FullName).Descendants(w + "bookmarkStart")) { if (bookmark.Attribute(w + "name") is { } name) { names.Add(name.Value); } } }
        foreach (var link in links)
        {
            if (link.Target is null && (link.Anchor is null || !names.Contains(link.Anchor))) { errors.Add("Internal hyperlink has no native bookmark destination."); }
        }
        return new(ranges, links, errors);

        XDocument ReadPart(string part)
        {
            using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing navigation part.")).Open();
            return XDocument.Load(stream);
        }
    }
}

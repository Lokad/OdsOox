using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class DocumentPackage
{
    public static string? RelatedPart(ZipArchive zip, string source, string kind, List<string> errors, bool required)
        => RelatedPart(zip, source, kind, null, errors, required);

    public static string? RelatedPart(ZipArchive zip, string source, string kind, string? id, List<string> errors, bool required)
    {
        XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
        var slash = source.LastIndexOf('/');
        var relationshipPart = source.Length == 0 ? "_rels/.rels" : source[..(slash + 1)] + "_rels/" + source[(slash + 1)..] + ".rels";
        var entry = zip.GetEntry(relationshipPart);
        if (entry is null) { if (required) { errors.Add("A document relationship part is missing."); } return null; }
        using var stream = entry.Open(); var xml = XDocument.Load(stream);
        var matches = xml.Root?.Elements(p + "Relationship").Where(r => (string?)r.Attribute("Type") == "http://schemas.openxmlformats.org/officeDocument/2006/relationships/" + kind
            && (id is null || (string?)r.Attribute("Id") == id)).ToArray() ?? [];
        if (matches.Length != 1)
        { if (required || matches.Length > 1) { errors.Add("A document part relationship is missing or duplicated: " + kind + "."); } return null; }
        var relationship = matches[0]; var target = (string?)relationship.Attribute("Target");
        if (target is null || (string?)relationship.Attribute("TargetMode") == "External") { errors.Add("A document part relationship is external or has no target."); return null; }
        var uri = new Uri(new Uri("https://package.invalid/" + source), target);
        if (uri.Scheme != "https" || uri.Host != "package.invalid" || uri.Fragment.Length != 0 || uri.Query.Length != 0) { errors.Add("A document relationship target is outside the package or includes a fragment/query."); return null; }
        var part = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (zip.GetEntry(part) is null) { errors.Add("A live document relationship target is missing."); return null; }
        return part;
    }
}

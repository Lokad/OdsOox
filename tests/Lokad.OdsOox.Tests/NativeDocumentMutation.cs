using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

internal static class NativeDocumentMutation
{
    // Keep canonical parts intact so an oracle must follow the redirected live relationship.
    public static void Redirect(MemoryStream output, string original, string active, string kind)
        => Redirect(output, "word", "document.xml", original, active, kind);

    public static void RedirectSpreadsheet(MemoryStream output, string original, string active, string kind)
        => Redirect(output, "xl", "workbook.xml", original, active, kind);

    private static void Redirect(MemoryStream output, string folder, string main, string original, string active, string kind)
        => RedirectRelatedPart(output, kind == "officeDocument" ? "" : folder + "/" + main, folder + "/" + original, folder + "/" + active, kind);

    public static void RedirectRelatedPart(MemoryStream output, string owner, string original, string active, string kind)
    {
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            RedirectRelatedPart(zip, owner, original, active, kind, Read(zip, original));
        }
        output.Position = 0;
    }

    // Use an already-read replacement when a corruption test has an open package.
    public static void RedirectRelatedPart(ZipArchive zip, string owner, string original, string active, string kind, XDocument replacement)
    {
        Write(zip, active, replacement);
        if (zip.GetEntry(Relationships(original)) is not null)
        { Write(zip, Relationships(active), Read(zip, Relationships(original))); }
        var types = Read(zip, "[Content_Types].xml"); var declaration = new XElement(types.Root?.Elements().Single(node => (string?)node.Attribute("PartName") == "/" + original) ?? throw new InvalidDataException());
        declaration.SetAttributeValue("PartName", "/" + active); types.Root?.Add(declaration); Write(zip, "[Content_Types].xml", types);
        var path = Relationships(owner);
        var links = Read(zip, path);
        var basis = new Uri("https://package.invalid/" + owner);
        var selected = links.Descendants().Where(node => ((string?)node.Attribute("Type"))?.EndsWith("/" + kind, StringComparison.Ordinal) == true
            && node.Attribute("TargetMode") is null
            && Uri.UnescapeDataString(new Uri(basis, (string?)node.Attribute("Target") ?? "").AbsolutePath.TrimStart('/')) == original).ToArray();
        if (selected.Length == 0) { throw new InvalidDataException("The original mutation relationship is missing."); }
        foreach (var link in selected) { link.SetAttributeValue("Target", basis.MakeRelativeUri(new Uri("https://package.invalid/" + active)).OriginalString); }
        Write(zip, path, links);
    }
    private static string Relationships(string part)
    { var slash = part.LastIndexOf('/'); return part.Length == 0 ? "_rels/.rels" : part[..(slash + 1)] + "_rels/" + part[(slash + 1)..] + ".rels"; }
    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml)
    {
        zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open();
        // Preserve carriage returns in authored text when rebinding a part.
        using var writer = XmlWriter.Create(stream, new() { NewLineHandling = NewLineHandling.Entitize });
        xml.Save(writer);
    }
}

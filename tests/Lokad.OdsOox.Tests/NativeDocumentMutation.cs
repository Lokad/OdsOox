using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

internal static class NativeDocumentMutation
{
    // Keep canonical parts intact so an oracle must follow the redirected live relationship.
    public static void Redirect(MemoryStream output, string original, string active, string kind)
    {
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            Write(zip, "word/" + active, Read(zip, "word/" + original));
            if (kind == "officeDocument") { Write(zip, "word/_rels/" + active + ".rels", Read(zip, "word/_rels/" + original + ".rels")); }
            var types = Read(zip, "[Content_Types].xml"); var declaration = new XElement(types.Root?.Elements().Single(node => (string?)node.Attribute("PartName") == "/word/" + original) ?? throw new InvalidDataException());
            declaration.SetAttributeValue("PartName", "/word/" + active); types.Root?.Add(declaration); Write(zip, "[Content_Types].xml", types);
            var path = kind == "officeDocument" ? "_rels/.rels" : "word/_rels/document.xml.rels";
            var links = Read(zip, path); links.Descendants().Single(node => ((string?)node.Attribute("Type"))?.EndsWith("/" + kind, StringComparison.Ordinal) == true).SetAttributeValue("Target", kind == "officeDocument" ? "word/" + active : active); Write(zip, path, links);
        }
        output.Position = 0;
    }
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

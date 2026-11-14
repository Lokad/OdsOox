using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

internal static class MetadataTestPackages
{
    public static MemoryStream WithMetadata(MemoryStream input, string properties)
    {
        const string office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        const string dc = "http://purl.org/dc/elements/1.1/";
        const string meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
        XNamespace manifestNamespace = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var manifest = SpreadsheetConversionTests.ReadXml(zip, "META-INF/manifest.xml");
            manifest.Root?.Add(new XElement(manifestNamespace + "file-entry", new XAttribute(manifestNamespace + "full-path", "meta.xml"),
                new XAttribute(manifestNamespace + "media-type", "text/xml")));
            zip.GetEntry("META-INF/manifest.xml")?.Delete();
            using (var stream = zip.CreateEntry("META-INF/manifest.xml").Open()) { manifest.Save(stream); }
            using var metadata = zip.CreateEntry("meta.xml").Open();
            metadata.Write(Encoding.UTF8.GetBytes("<office:document-meta xmlns:office=\"" + office + "\" xmlns:dc=\"" + dc + "\" xmlns:meta=\"" + meta
                + "\" office:version=\"1.3\"><office:meta>" + properties + "</office:meta></office:document-meta>"));
        }
        input.Position = 0;
        return input;
    }
}

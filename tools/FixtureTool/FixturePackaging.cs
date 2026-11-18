using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class FixturePackaging
{
    public static void Create(string sourcePath, string outputPath)
    {
        var extension = Path.GetExtension(outputPath);
        var media = extension switch
        {
            ".ods" => "application/vnd.oasis.opendocument.spreadsheet",
            ".odt" => "application/vnd.oasis.opendocument.text",
            _ => throw new ArgumentException("Expected .ods or .odt output.", nameof(outputPath))
        };
        XNamespace ns = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var version = (string?)XElement.Load(sourcePath).Attribute(office + "version") ?? "1.3";
        var manifest = new XElement(ns + "manifest", new XAttribute(ns + "version", version),
            new XElement(ns + "file-entry", new XAttribute(ns + "full-path", "/"),
                new XAttribute(ns + "media-type", media), new XAttribute(ns + "version", version)),
            new XElement(ns + "file-entry", new XAttribute(ns + "full-path", "content.xml"),
                new XAttribute(ns + "media-type", "text/xml")));
        // Optional authored style/media parts live beside a fixture, independently of the
        // converter and its URI resolver. Their package names are directory-relative.
        var parts = Path.ChangeExtension(sourcePath, "parts");
        var assets = Directory.Exists(parts) ? Directory.GetFiles(parts, "*", SearchOption.AllDirectories)
            .OrderBy(path => Path.GetRelativePath(parts, path), StringComparer.Ordinal).ToArray() : [];
        var authoredManifest = Path.Combine(parts, "META-INF", "manifest.xml");
        var hasAuthoredManifest = File.Exists(authoredManifest);
        // Embedded documents can declare a directory that has no ZIP entry of its own.
        foreach (var path in hasAuthoredManifest ? [] : assets)
        {
            var relative = Path.GetRelativePath(parts, path).Replace('\\', '/');
            var type = relative == "manifest.rdf" ? "application/rdf+xml" : relative is "styles.xml" or "meta.xml" or "settings.xml" ? "text/xml" : Path.GetExtension(path).ToLowerInvariant() switch
            { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".svg" => "image/svg+xml", ".ttf" => "font/ttf", ".otf" => "font/otf", _ => throw new InvalidDataException("Unsupported authored fixture asset type.") };
            manifest.Add(new XElement(ns + "file-entry", new XAttribute(ns + "full-path", Path.GetRelativePath(parts, path).Replace('\\', '/')), new XAttribute(ns + "media-type", type)));
        }
        using var file = File.Create(outputPath);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        Write("mimetype", Encoding.ASCII.GetBytes(media), CompressionLevel.NoCompression);
        Write("content.xml", File.ReadAllBytes(sourcePath), CompressionLevel.Optimal);
        foreach (var path in assets) { Write(Path.GetRelativePath(parts, path).Replace('\\', '/'), File.ReadAllBytes(path), Path.GetExtension(path) == ".xml" ? CompressionLevel.Optimal : CompressionLevel.NoCompression); }
        if (hasAuthoredManifest) { return; }
        // Match the frozen authored payloads on every host. XElement.ToString otherwise
        // chooses the operating system's newline, changing manifest bytes on Linux.
        var manifestText = new StringBuilder();
        using (var writer = XmlWriter.Create(manifestText, new XmlWriterSettings
        { Indent = true, OmitXmlDeclaration = true, NewLineChars = "\r\n" })) { manifest.Save(writer); }
        Write("META-INF/manifest.xml", Encoding.UTF8.GetBytes(manifestText.ToString()), CompressionLevel.Optimal);

        void Write(string name, byte[] bytes, CompressionLevel compression)
        {
            var entry = zip.CreateEntry(name, compression);
            entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var stream = entry.Open();
            stream.Write(bytes);
        }
    }
}

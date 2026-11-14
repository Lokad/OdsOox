using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class TargetValidation
{
    public static IReadOnlyList<string> Validate(string path)
    {
        var errors = new List<string>();
        using (var zip = ZipFile.OpenRead(path))
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in zip.Entries)
            {
                if (!names.Add(entry.FullName))
                {
                    errors.Add($"Duplicate entry: {entry.FullName}");
                }
            }
            foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".rels", StringComparison.Ordinal)))
            {
                using var stream = entry.Open();
                using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                var document = XDocument.Load(reader);
                XNamespace ns = "http://schemas.openxmlformats.org/package/2006/relationships";
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var relationship in document.Descendants(ns + "Relationship"))
                {
                    var id = (string?)relationship.Attribute("Id") ?? "";
                    if (id.Length == 0 || !ids.Add(id))
                    {
                        errors.Add($"Invalid relationship identity: {entry.FullName}/{id}");
                    }
                    var target = (string?)relationship.Attribute("Target") ?? "";
                    if ((string?)relationship.Attribute("TargetMode") == "External")
                    {
                        if (target.Length == 0 || !Uri.TryCreate(target, UriKind.RelativeOrAbsolute, out _))
                        {
                            errors.Add($"Invalid external target: {entry.FullName}/{id}");
                        }
                        continue;
                    }
                    var origin = entry.FullName == "_rels/.rels" ? "" :
                        entry.FullName.Replace("/_rels/", "/", StringComparison.Ordinal)[..^5];
                    var resolved = new Uri(new Uri("https://package.invalid/" + origin), target);
                    var name = Uri.UnescapeDataString(resolved.AbsolutePath.TrimStart('/'));
                    if (resolved.Host != "package.invalid" || !names.Contains(name))
                    {
                        errors.Add($"Missing internal target: {entry.FullName}/{id} -> {target}");
                    }
                }
            }
        }
        if (errors.Count != 0)
        {
            // Broken targets can prevent the SDK opening the package at all. The OPC
            // findings already fail validation; do not turn them into a tool crash.
            return errors;
        }
        // An explicitly read-only OPC container prevents the SDK from copying input to a
        // writable temporary file for URI repair. Validation must inspect the original package.
        using var container = System.IO.Packaging.Package.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using OpenXmlPackage package = Path.GetExtension(path) switch
        {
            ".xlsx" => SpreadsheetDocument.Open(container),
            ".docx" => WordprocessingDocument.Open(container),
            _ => throw new ArgumentException("Expected .xlsx or .docx.", nameof(path))
        };
        errors.AddRange(new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package)
            .Select(e => $"{e.Part?.Uri}: {e.Path?.XPath}: {e.Description}"));
        return errors;
    }
}

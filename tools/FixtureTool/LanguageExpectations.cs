using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class LanguageExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var stylePart = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (stylePart is null) { return errors; }
        var resolver = new NativeRunProperties(Read(stylePart));
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var document = Read(main);
        foreach (var item in intent.EnumerateArray())
        {
            var found = document.Descendants(w + "r").Where(run => string.Concat(run.Descendants(w + "t").Select(text => text.Value)) == item.GetProperty("text").GetString()).ToArray();
            if (found.Length != 1) { errors.Add("An intended language run is missing or ambiguous."); continue; }
            foreach (var (property, attribute) in new[] { ("latin", "val"), ("asian", "eastAsia"), ("complex", "bidi") })
            {
                if (!item.TryGetProperty(property, out var expected)) { continue; }
                if (!string.Equals(resolver.Language(found[0], attribute), expected.GetString(), StringComparison.OrdinalIgnoreCase))
                { errors.Add("Run language differs: " + property); }
            }
        }
        return errors;
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }
}

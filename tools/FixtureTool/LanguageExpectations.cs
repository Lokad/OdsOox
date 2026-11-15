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
        var document = Read(main);
        foreach (var item in intent.EnumerateArray())
        {
            var found = NativeTextSelections.Find(document, item.GetProperty("text").GetString() ?? "",
                item.TryGetProperty("paragraph", out var paragraph) ? paragraph.GetInt32() : null);
            if (found.Count != 1) { errors.Add("An intended language run is missing or ambiguous."); continue; }
            foreach (var (property, attribute) in new[] { ("latin", "val"), ("asian", "eastAsia"), ("complex", "bidi") })
            {
                if (!item.TryGetProperty(property, out var expected)) { continue; }
                if (!found[0].All(run => string.Equals(resolver.Language(run, attribute), expected.GetString(), StringComparison.OrdinalIgnoreCase)))
                { errors.Add("Run language differs: " + property); }
            }
        }
        return errors;
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }
}

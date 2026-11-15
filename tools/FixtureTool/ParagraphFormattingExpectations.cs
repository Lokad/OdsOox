using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class ParagraphFormattingExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var styles = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (styles is null) { return errors; }
        var resolver = new NativeParagraphProperties(Read(styles));
        var paragraphs = Read(main).Descendants(NativeParagraphProperties.W + "p").ToArray();
        foreach (var expected in intent.EnumerateArray())
        {
            var index = expected.GetProperty("index").GetInt32();
            if (index < 0 || index >= paragraphs.Length) { errors.Add("An intended paragraph is missing."); continue; }
            var flag = resolver.Find(paragraphs[index], "widowControl");
            var value = (string?)flag?.Attribute(NativeParagraphProperties.W + "val");
            if (value is not (null or "true" or "false" or "on" or "off" or "1" or "0"))
            { errors.Add("A paragraph widow-control flag is malformed."); continue; }
            // Native default is enabled, including an omitted element or val.
            var enabled = value is not ("false" or "off" or "0");
            if (enabled != expected.GetProperty("widowControl").GetBoolean()) { errors.Add("Paragraph widow control differs."); }
        }
        return errors;
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }
}

using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class ParagraphSpacingPairExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var styles = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (styles is null) { return errors; }
        var resolver = new NativeParagraphProperties(Read(styles)); var paragraphs = Read(main).Descendants(NativeParagraphProperties.W + "p").ToArray();
        foreach (var pair in intent.EnumerateArray())
        {
            var first = pair.GetProperty("first").GetInt32(); var second = pair.GetProperty("second").GetInt32();
            if (first < 0 || second != first + 1 || second >= paragraphs.Length || paragraphs[first].Parent != paragraphs[second].Parent)
            { errors.Add("An intended adjacent paragraph pair is missing or outside one native content area."); continue; }
            var same = resolver.StyleId(paragraphs[first]) == resolver.StyleId(paragraphs[second]);
            var after = same && Enabled(paragraphs[first]); var before = same && Enabled(paragraphs[second]);
            var expected = pair.GetProperty("suppressed").GetBoolean();
            // A one-sided native flag still removes one margin. Accepting merely
            // 'not both' would hide that partial loss at an ODF mixed-state boundary.
            if (after != expected || before != expected) { errors.Add("Paragraph pair spacing suppression differs."); }
        }
        return errors;
        bool Enabled(XElement paragraph)
        {
            var flag = resolver.Find(paragraph, "contextualSpacing"); var value = (string?)flag?.Attribute(NativeParagraphProperties.W + "val");
            if (value is not (null or "true" or "false" or "on" or "off" or "1" or "0")) { errors.Add("A contextual-spacing flag is malformed."); }
            return flag is not null && value is not ("false" or "off" or "0");
        }
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }
}

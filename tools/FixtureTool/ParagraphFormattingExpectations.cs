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
        errors.AddRange(Check(Read(main), Read(styles), intent));
        return errors;
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }

    internal static IReadOnlyList<string> Check(XDocument content, XDocument styles, JsonElement intent)
    {
        var errors = new List<string>();
        var resolver = new NativeParagraphProperties(styles);
        var paragraphs = content.Descendants(NativeParagraphProperties.W + "p").ToArray();
        foreach (var expected in intent.EnumerateArray())
        {
            var index = expected.GetProperty("index").GetInt32();
            if (index < 0 || index >= paragraphs.Length) { errors.Add("An intended paragraph is missing."); continue; }
            if (expected.TryGetProperty("background", out var background)
                && !string.Equals(NativeShading.Background(resolver.Find(paragraphs[index], "shd")), background.GetString(), StringComparison.OrdinalIgnoreCase))
            { errors.Add("Paragraph background differs."); }
            CheckFlag("widowControl", "widow control", true); CheckFlag("contextualSpacing", "contextual spacing", false);
            CheckFlag("bidi", "writing direction", false);
            CheckFlag("pageBreakBefore", "page break", false);
            CheckFlag("suppressLineNumbers", "line-number suppression", false);
            CheckFlag("kinsoku", "East Asian line-breaking policy", true);
            CheckFlag("overflowPunct", "hanging punctuation", true);
            CheckFlag("autoSpaceDE", "Latin/East Asian spacing", true);
            CheckFlag("autoSpaceDN", "numeric/East Asian spacing", true);
            if (expected.TryGetProperty("alignment", out var alignment))
            {
                var flag = resolver.Find(paragraphs[index], "bidi");
                var rtl = flag is not null && (string?)flag.Attribute(NativeParagraphProperties.W + "val") is not ("false" or "off" or "0");
                var actual = (string?)resolver.Find(paragraphs[index], "jc")?.Attribute(NativeParagraphProperties.W + "val") ?? "left";
                var desired = alignment.GetString();
                actual = actual switch { "start" or "left" => rtl ? "right" : "left", "end" or "right" => rtl ? "left" : "right", _ => actual };
                desired = desired switch { "start" => rtl ? "right" : "left", "end" => rtl ? "left" : "right", _ => desired };
                if (actual != desired) { errors.Add("Paragraph alignment differs."); }
            }
            if (expected.TryGetProperty("lineSpacing", out var line))
            {
                var rule = resolver.Attribute(paragraphs[index], "lineRule", "spacing") ?? "auto";
                if (rule != line.GetProperty("rule").GetString()
                    || !int.TryParse(resolver.Attribute(paragraphs[index], "line", "spacing") ?? "240", System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var units) || units != line.GetProperty("value").GetInt32())
                { errors.Add("Paragraph line spacing differs."); }
            }
            foreach (var name in new[] { "before", "after" })
            {
                if (expected.TryGetProperty(name, out var spacing)
                    && (!int.TryParse(resolver.Attribute(paragraphs[index], name, "spacing") ?? "0", System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var actual) || actual != spacing.GetInt32()))
                { errors.Add("Paragraph spacing differs: " + name); }
            }
            void CheckFlag(string name, string label, bool fallback)
            {
                if (!expected.TryGetProperty(name, out var intent)) { return; }
                var flag = resolver.Find(paragraphs[index], name); var value = (string?)flag?.Attribute(NativeParagraphProperties.W + "val");
                if (value is not (null or "true" or "false" or "on" or "off" or "1" or "0")) { errors.Add("A paragraph " + label + " flag is malformed."); return; }
                var enabled = flag is null ? fallback : value is not ("false" or "off" or "0");
                if (enabled != intent.GetBoolean()) { errors.Add("Paragraph " + label + " differs."); }
            }
        }
        return errors;
    }
}

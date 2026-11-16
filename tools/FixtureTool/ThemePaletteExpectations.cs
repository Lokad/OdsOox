using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class ThemePaletteExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        var part = main is null ? null : DocumentPackage.RelatedPart(zip, main, "theme", errors, true);
        if (part is null) { return errors; }
        var types = Read("[Content_Types].xml");
        var type = (string?)types.Root?.Elements(ct + "Override").SingleOrDefault(e => (string?)e.Attribute("PartName") == "/" + part)?.Attribute("ContentType")
            ?? (string?)types.Root?.Elements(ct + "Default").SingleOrDefault(e => (string?)e.Attribute("Extension") == Path.GetExtension(part).TrimStart('.'))?.Attribute("ContentType");
        if (type != "application/vnd.openxmlformats-officedocument.theme+xml") { errors.Add("The live palette has another content type."); }
        var theme = Read(part).Root;
        if (theme?.Name != a + "theme" || (string?)theme.Attribute("name") != intent.GetProperty("name").GetString()) { errors.Add("The theme name/root differs."); }
        var elements = theme?.Elements(a + "themeElements").ToArray() ?? [];
        var schemes = elements.SelectMany(e => e.Elements(a + "clrScheme")).ToArray();
        if (elements.Length != 1 || schemes.Length != 1) { errors.Add("The live theme color scheme is missing or duplicated."); return errors; }
        var scheme = schemes[0];
        if ((string?)scheme.Attribute("name") != intent.GetProperty("schemeName").GetString()) { errors.Add("The palette name differs."); }
        string[] slots = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];
        var colors = intent.GetProperty("colors").EnumerateArray().Select(c => c.GetString()).ToArray();
        if (colors.Length != 12) { throw new InvalidDataException("A palette intent requires twelve colors."); }
        for (var i = 0; i < slots.Length; i++)
        {
            var matches = scheme.Elements(a + slots[i]).ToArray();
            var paint = matches.Length == 1 ? matches[0].Elements().ToArray() : [];
            var rgb = paint.Length == 1 && paint[0].Name == a + "srgbClr" && !paint[0].HasElements ? (string?)paint[0].Attribute("val") : null;
            if (rgb?.Length != 6 || rgb.AsSpan().IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0
                || !string.Equals(rgb, colors[i], StringComparison.OrdinalIgnoreCase)) { errors.Add("The live theme color differs: " + slots[i]); }
        }
        return errors;
        XDocument Read(string name) { using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException("A live theme part is missing.")).Open(); return XDocument.Load(stream); }
    }
}

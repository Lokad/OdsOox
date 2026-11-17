using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class FootnoteSeparatorExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var notes = DocumentPackage.RelatedPart(zip, main, "footnotes", errors, true);
        var settings = DocumentPackage.RelatedPart(zip, main, "settings", errors, true);
        var styles = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (notes is null || settings is null || styles is null) { return errors; }
        XNamespace w = NativeParagraphProperties.W, v = "urn:schemas-microsoft-com:vml", o = "urn:schemas-microsoft-com:office:office";
        var root = Read(notes).Root;
        var bindings = Read(settings).Root?.Elements(w + "footnotePr").ToArray() ?? [];
        if (root?.Name != w + "footnotes" || bindings.Length != 1) { errors.Add("The live footnote separator part or settings are invalid."); return errors; }
        var ids = bindings[0].Elements(w + "footnote").Select(n => (string?)n.Attribute(w + "id")).ToArray();
        var definitions = Read(styles);
        var paragraphs = new NativeParagraphProperties(definitions);
        var runs = new NativeRunProperties(definitions);
        foreach (var type in new[] { "separator", "continuationSeparator" })
        {
            var bodies = root.Elements(w + "footnote").Where(n => (string?)n.Attribute(w + "type") == type && ids.Contains((string?)n.Attribute(w + "id"))).ToArray();
            if (bodies.Length != 1) { errors.Add("A live footnote separator binding is missing or ambiguous: " + type); continue; }
            var body = bodies[0]; var ps = body.Elements(w + "p").ToArray();
            var rects = body.Descendants(v + "rect").ToArray();
            if (ps.Length != 1 || rects.Length != 1) { errors.Add("The native footnote separator has no unique horizontal rule: " + type); continue; }
            var p = ps[0];
            var rect = rects[0];
            if (rect.Parent?.Name != w + "pict" || rect.Elements().Any()
                || rect.Ancestors(XName.Get("AlternateContent", "http://schemas.openxmlformats.org/markup-compatibility/2006")).Any())
            { errors.Add("The separator uses unqualified nested paint, transforms or alternate branches: " + type); }
            var run = rect.Ancestors(w + "r").FirstOrDefault();
            if (run is null || !int.TryParse(runs.BaselinePosition(run), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var position) || position != -5)
            { errors.Add("Footnote separator baseline changes the declared line separation: " + type); }
            if (run is not null && (runs.Hidden(run) || runs.Strike(run) || runs.Underline(run) != "none" || runs.VerticalAlignment(run) != "baseline"
                || runs.Background(run) != "transparent") || NativeShading.Background(paragraphs.Find(p, "shd")) != "transparent")
            { errors.Add("Footnote separator paint inherits unrelated text or paragraph effects: " + type); }
            var css = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var declaration in ((string?)rect.Attribute("style") ?? "").Split(';'))
            {
                var colon = declaration.IndexOf(':');
                if (colon > 0) { css[declaration[..colon].Trim()] = declaration[(colon + 1)..].Trim(); }
            }
            var percentageToken = (string?)rect.Attribute(o + "hrpct");
            var hasPercentage = decimal.TryParse(percentageToken, NumberStyles.Float, CultureInfo.InvariantCulture, out var percentage);
            // Word omits hrpct at the standard full-width default, retaining a zero CSS cache.
            if (percentageToken is null && Flag(rect, o + "hrstd", false) && Length(css.GetValueOrDefault("width")) == 0)
            { percentage = 1000; hasPercentage = true; }
            var filled = Flag(rect, "filled", true);
            if (filled != (intent.GetProperty("lineStyle").GetString() == "solid"))
            { errors.Add("Footnote separator paint activation differs: " + type); }
            if (!Flag(rect, o + "hr", false) || !Flag(rect, o + "hrnoshade", false)
                || Flag(rect, "stroked", true) || Length(css.GetValueOrDefault("height")) != intent.GetProperty("thickness").GetDecimal()
                || !hasPercentage
                || percentage != intent.GetProperty("percentage").GetDecimal() * 10
                || ((string?)rect.Attribute(o + "hralign") ?? "left") != intent.GetProperty("alignment").GetString()
                || !string.Equals(Color((string?)rect.Attribute("fillcolor") ?? "white"), intent.GetProperty("color").GetString(), StringComparison.OrdinalIgnoreCase))
            { errors.Add("Footnote separator geometry, paint or alignment differs: " + type); }
            foreach (var name in new[] { "before", "after" })
            {
                if (!int.TryParse(paragraphs.Attribute(p, name, "spacing") ?? "0", NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var spacing)
                    || spacing != intent.GetProperty(name).GetInt32() || paragraphs.Attribute(p, name + "Lines", "spacing") is not null
                    || paragraphs.Attribute(p, name + "Autospacing", "spacing") is "1" or "true" or "on")
                { errors.Add("Footnote separator paragraph separation differs: " + name + "/" + type); }
            }
            if (new[] { "left", "right", "start", "end", "firstLine", "hanging" }.Any(name => paragraphs.Attribute(p, name, "ind") is { } token && token != "0"))
            { errors.Add("Footnote separator relative width uses indented paragraph bounds: " + type); }
        }
        return errors;

        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }

    private static bool Flag(XElement node, XName name, bool absent) => (string?)node.Attribute(name) switch
    { null => absent, "t" or "true" or "1" => true, "f" or "false" or "0" => false, _ => throw new InvalidDataException("Invalid native horizontal-rule flag.") };

    private static decimal? Length(string? value)
    {
        if (value is null) { return null; }
        if (value == "0") { return 0; }
        if (value.Length < 3 || !decimal.TryParse(value.AsSpan(0, value.Length - 2), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var number)) { return null; }
        return value[^2..] switch { "pt" => number * 20, "in" => number * 1440, "cm" => number * 72000 / 127, "mm" => number * 7200 / 127, "pc" => number * 240, _ => null };
    }

    private static string? Color(string value)
    {
        if (value.StartsWith('#'))
        {
            var digits = value.AsSpan(1);
            if (digits.IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0) { return null; }
            if (digits.Length == 6) { return value[1..]; }
            if (digits.Length == 3) { return string.Concat(digits[0], digits[0], digits[1], digits[1], digits[2], digits[2]); }
        }
        return value.ToLowerInvariant() switch { "black" => "000000", "white" => "FFFFFF", _ => null };
    }
}

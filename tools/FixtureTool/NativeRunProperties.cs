using System.Xml.Linq;
using System.Globalization;

namespace Lokad.OdsOox.FixtureTool;

internal sealed class NativeRunProperties(XDocument styles)
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private readonly Dictionary<string, XElement> definitions = styles.Descendants(W + "style").ToDictionary(s => (string?)s.Attribute(W + "styleId") ?? "");
    private readonly string? standard = (string?)styles.Descendants(W + "style").FirstOrDefault(s => (string?)s.Attribute(W + "type") == "paragraph" && (string?)s.Attribute(W + "default") is "1" or "true" or "on")?.Attribute(W + "styleId");
    private XElement? Defaults => styles.Root?.Element(W + "docDefaults")?.Element(W + "rPrDefault")?.Element(W + "rPr");

    public bool Bold(XElement run) => Toggle(run, "b");
    public bool ComplexBold(XElement run) => Toggle(run, "bCs");
    public bool Italic(XElement run) => Toggle(run, "i");
    public bool ComplexItalic(XElement run) => Toggle(run, "iCs");
    public bool Strike(XElement run) => Strikethrough(run) != "none";
    public string Strikethrough(XElement run) => Toggle(run, "dstrike") ? "double" : Toggle(run, "strike") ? "single" : "none";
    public bool Hidden(XElement run) => Toggle(run, "vanish");
    public bool SmallCaps(XElement run) => !AllCaps(run) && Toggle(run, "smallCaps");
    public bool AllCaps(XElement run) => Toggle(run, "caps");
    public string Underline(XElement run) => Scalar(run, "u", "val") ?? "none";
    public string? UnderlineColor(XElement run)
    {
        if (Underline(run) == "none") { return null; }
        foreach (var properties in Layers(run))
        {
            var line = properties?.Element(W + "u");
            if (line?.Attribute(W + "themeColor") is not null) { return null; }
            if (line?.Attribute(W + "color") is { } color) { return color.Value == "auto" ? "font-color" : color.Value; }
        }
        return "font-color";
    }
    private bool Toggle(XElement run, string name)
    {
        if (run.Element(W + "rPr")?.Element(W + name) is { } direct) { return Enabled(direct); }
        var result = Defaults?.Element(W + name) is { } initial && Enabled(initial);
        foreach (var root in Roots(run))
        { foreach (var style in Chain(root).Reverse()) { if (style.Element(W + "rPr")?.Element(W + name) is { } toggle && Enabled(toggle)) { result = !result; } } }
        return result;
    }
    public string? Color(XElement run) => Paint(run).Color;
    public (string? Color, int? Opacity) Paint(XElement run)
    {
        string? baseColor = "auto"; var hasColor = false; XElement? fill = null;
        foreach (var properties in Layers(run))
        {
            fill ??= properties?.Element(W14 + "textFill");
            if (!hasColor && properties?.Element(W + "color") is { } color)
            {
                hasColor = true;
                baseColor = color.Attribute(W + "themeColor") is null ? (string?)color.Attribute(W + "val") ?? "auto" : null;
            }
            if (fill is not null && hasColor) { break; }
        }
        if (fill is null) { return (baseColor, 100000); }
        if (fill.Element(W14 + "noFill") is not null) { return (baseColor, 0); }
        var solid = fill.Element(W14 + "solidFill");
        if (solid?.Elements().SingleOrDefault() is not { } selector) { return (null, null); }
        var alpha = selector.Elements(W14 + "alpha").ToArray();
        int? opacity = alpha.Length == 0 ? 100000 : alpha.Length == 1
            && int.TryParse((string?)alpha[0].Attribute(W14 + "val"), NumberStyles.None, CultureInfo.InvariantCulture, out var transparency)
            && transparency is >= 0 and <= 100000 ? 100000 - transparency : null;
        if (selector.Elements().Any(e => e.Name != W14 + "alpha")) { return (null, opacity); }
        // Native Word's phClr selects automatic font color, even over an explicit w:color.
        if (selector.Name == W14 + "schemeClr" && (string?)selector.Attribute(W14 + "val") == "phClr") { return ("auto", opacity); }
        var rgb = (string?)selector.Attribute(W14 + "val");
        return selector.Name == W14 + "srgbClr" && rgb?.Length == 6
            && uint.TryParse(rgb, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _) ? (rgb, opacity) : (null, opacity);
    }
    public string Background(XElement run)
    {
        var layers = Layers(run).ToArray();
        var highlight = layers.Select(layer => layer?.Element(W + "highlight")).FirstOrDefault(value => value is not null);
        if (highlight is not null && (string?)highlight.Attribute(W + "val") != "none") { return "unqualified"; }
        return NativeShading.Background(layers.Select(layer => layer?.Element(W + "shd")).FirstOrDefault(value => value is not null));
    }
    public string? Size(XElement run) => Scalar(run, "sz", "val");
    public string? ComplexSize(XElement run) => Scalar(run, "szCs", "val");
    public string? KerningThreshold(XElement run) => Scalar(run, "kern", "val");
    public string CharacterSpacing(XElement run) => Scalar(run, "spacing", "val") ?? "0";
    public string BaselinePosition(XElement run) => Scalar(run, "position", "val") ?? "0";
    public string VerticalAlignment(XElement run) => Scalar(run, "vertAlign", "val") ?? "baseline";
    public string Emphasis(XElement run) => Scalar(run, "em", "val") ?? "none";
    public string? Font(XElement run) => Font(run, "ascii");
    public string? Font(XElement run, string attribute)
    {
        var theme = attribute == "cs" ? "cstheme" : attribute + "Theme";
        foreach (var properties in Layers(run))
        {
            var fonts = properties?.Element(W + "rFonts");
            // These fixture contracts qualify literal names, not theme resolution.
            if (fonts?.Attribute(W + theme) is not null) { return null; }
            if (fonts?.Attribute(W + attribute) is { } name) { return name.Value; }
        }
        return null;
    }
    public string? Language(XElement run, string attribute) => Scalar(run, "lang", attribute);
    private string? Scalar(XElement run, string name, string attribute)
    {
        foreach (var properties in Layers(run))
        { if (properties?.Element(W + name)?.Attribute(W + attribute) is { } value) { return value.Value; } }
        return null;
    }
    private IEnumerable<XElement?> Layers(XElement run)
    {
        yield return run.Element(W + "rPr");
        foreach (var root in Roots(run).Reverse())
        { foreach (var style in Chain(root)) { yield return style.Element(W + "rPr"); } }
        yield return Defaults;
    }
    private IEnumerable<string?> Roots(XElement run)
    {
        yield return (string?)run.Ancestors(W + "p").FirstOrDefault()?.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val") ?? standard;
        yield return (string?)run.Element(W + "rPr")?.Element(W + "rStyle")?.Attribute(W + "val");
    }
    private IEnumerable<XElement> Chain(string? id)
    {
        var seen = new HashSet<string>();
        while (id is not null)
        {
            if (!seen.Add(id) || !definitions.TryGetValue(id, out var style)) { throw new InvalidDataException("Native run style graph is cyclic or incomplete."); }
            yield return style; id = (string?)style.Element(W + "basedOn")?.Attribute(W + "val");
        }
    }
    private static bool Enabled(XElement element) => (string?)element.Attribute(W + "val") is not ("0" or "false" or "off");
}

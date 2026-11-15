using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal sealed class NativeRunProperties(XDocument styles)
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private readonly Dictionary<string, XElement> definitions = styles.Descendants(W + "style").ToDictionary(s => (string?)s.Attribute(W + "styleId") ?? "");
    private readonly string? standard = (string?)styles.Descendants(W + "style").FirstOrDefault(s => (string?)s.Attribute(W + "type") == "paragraph" && (string?)s.Attribute(W + "default") is "1" or "true" or "on")?.Attribute(W + "styleId");
    private XElement? Defaults => styles.Root?.Element(W + "docDefaults")?.Element(W + "rPrDefault")?.Element(W + "rPr");

    public bool Bold(XElement run) => Toggle(run, "b");
    public bool ComplexBold(XElement run) => Toggle(run, "bCs");
    public bool Italic(XElement run) => Toggle(run, "i");
    public bool ComplexItalic(XElement run) => Toggle(run, "iCs");
    public bool Strike(XElement run) => Toggle(run, "strike");
    public string Underline(XElement run)
    {
        if (run.Element(W + "rPr")?.Element(W + "u") is { } direct) { return (string?)direct.Attribute(W + "val") ?? "single"; }
        foreach (var root in Roots(run).Reverse())
        { foreach (var style in Chain(root)) { if (style.Element(W + "rPr")?.Element(W + "u") is { } value) { return (string?)value.Attribute(W + "val") ?? "single"; } } }
        return Defaults?.Element(W + "u") is { } initial ? (string?)initial.Attribute(W + "val") ?? "single" : "none";
    }
    private bool Toggle(XElement run, string name)
    {
        if (run.Element(W + "rPr")?.Element(W + name) is { } direct) { return Enabled(direct); }
        var result = Defaults?.Element(W + name) is { } initial && Enabled(initial);
        foreach (var root in Roots(run))
        { foreach (var style in Chain(root).Reverse()) { if (style.Element(W + "rPr")?.Element(W + name) is { } toggle && Enabled(toggle)) { result = !result; } } }
        return result;
    }
    public string? Color(XElement run)
    {
        foreach (var properties in Layers(run))
        {
            if (properties?.Element(W + "color") is not { } color) { continue; }
            // A theme reference selects the active color even when a stale val remains.
            if (color.Attribute(W + "themeColor") is not null) { return null; }
            return (string?)color.Attribute(W + "val") ?? "auto";
        }
        return "auto";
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

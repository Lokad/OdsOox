using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal sealed class NativeRunProperties(XDocument styles)
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private readonly Dictionary<string, XElement> definitions = styles.Descendants(W + "style").ToDictionary(s => (string?)s.Attribute(W + "styleId") ?? "");
    private readonly string? standard = (string?)styles.Descendants(W + "style").FirstOrDefault(s => (string?)s.Attribute(W + "type") == "paragraph" && (string?)s.Attribute(W + "default") is "1" or "true" or "on")?.Attribute(W + "styleId");
    private XElement? Defaults => styles.Root?.Element(W + "docDefaults")?.Element(W + "rPrDefault")?.Element(W + "rPr");

    public bool Bold(XElement run)
    {
        if (run.Element(W + "rPr")?.Element(W + "b") is { } direct) { return Enabled(direct); }
        var result = Defaults?.Element(W + "b") is { } initial && Enabled(initial);
        foreach (var root in Roots(run))
        { foreach (var style in Chain(root).Reverse()) { if (style.Element(W + "rPr")?.Element(W + "b") is { } toggle && Enabled(toggle)) { result = !result; } } }
        return result;
    }
    public string? Color(XElement run)
    {
        if (run.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val") is { } direct) { return direct.Value; }
        foreach (var root in Roots(run).Reverse())
        { foreach (var style in Chain(root)) { if (style.Element(W + "rPr")?.Element(W + "color")?.Attribute(W + "val") is { } value) { return value.Value; } } }
        return (string?)Defaults?.Element(W + "color")?.Attribute(W + "val");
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

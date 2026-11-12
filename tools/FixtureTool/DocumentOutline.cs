using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public sealed record ParagraphStructure(int Level, bool KeepNext, bool KeepLines);

public static class DocumentOutline
{
    public static IReadOnlyList<ParagraphStructure> Read(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var properties = new NativeParagraphProperties(Read("word/styles.xml"));
        return Read("word/document.xml").Descendants(NativeParagraphProperties.W + "p").Select(p => new ParagraphStructure(
            int.TryParse(properties.Find(p, "outlineLvl")?.Attribute(NativeParagraphProperties.W + "val")?.Value,
                NumberStyles.None, CultureInfo.InvariantCulture, out var level) && level != 9 ? level + 1 : 0,
            Enabled(properties.Find(p, "keepNext")), Enabled(properties.Find(p, "keepLines")))).ToArray();
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
        static bool Enabled(XElement? property) => property is not null && (string?)property.Attribute(NativeParagraphProperties.W + "val") is not ("0" or "false" or "off");
    }
}

// Development-only effective-property reader. Resolves the native style graph independently
// of the converter's source style and outline tables; it never rewrites a package.
internal sealed class NativeParagraphProperties(XDocument styles)
{
    public static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private readonly Dictionary<string, XElement> definitions = styles.Descendants(W + "style").ToDictionary(s => (string?)s.Attribute(W + "styleId") ?? "");
    private readonly string? standard = (string?)styles.Descendants(W + "style").FirstOrDefault(s => (string?)s.Attribute(W + "type") == "paragraph"
        && (string?)s.Attribute(W + "default") is "1" or "true" or "on")?.Attribute(W + "styleId");

    public XElement? Find(XElement paragraph, params ReadOnlySpan<string> path)
    {
        if (At(paragraph.Element(W + "pPr"), path) is { } direct) { return direct; }
        var id = (string?)paragraph.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val") ?? standard;
        var seen = new HashSet<string>();
        while (id is not null)
        {
            if (!seen.Add(id) || !definitions.TryGetValue(id, out var style)) { throw new InvalidDataException("Native paragraph style graph is cyclic or incomplete."); }
            if (At(style.Element(W + "pPr"), path) is { } inherited) { return inherited; }
            id = (string?)style.Element(W + "basedOn")?.Attribute(W + "val");
        }
        return At(styles.Root?.Element(W + "docDefaults")?.Element(W + "pPrDefault")?.Element(W + "pPr"), path);
        static XElement? At(XElement? element, ReadOnlySpan<string> names)
        { foreach (var name in names) { element = element?.Element(W + name); } return element; }
    }
}

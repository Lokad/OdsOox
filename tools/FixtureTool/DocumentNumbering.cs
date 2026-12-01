using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Independent fixture reader: derives visible labels from native DOCX definitions, IDs,
// starts, restarts and level placeholders. It does not call conversion implementation code.
public static class DocumentNumbering
{
    public static IReadOnlyList<string?> Labels(string path)
        => ReadLabels(path, null);
    public static IReadOnlyList<string?> Labels(string path, string documentPart)
        => ReadLabels(path, documentPart);

    private static IReadOnlyList<string?> ReadLabels(string path, string? documentPart)
    {
        using var zip = ZipFile.OpenRead(path);
        var errors = new List<string>();
        var main = Related(zip, "", "officeDocument", errors);
        var document = Read(zip, documentPart ?? main);
        return Labels(zip, main, document.Descendants(NativeParagraphProperties.W + "p"));
    }

    internal static IReadOnlyList<string?> Labels(ZipArchive zip, string main, IEnumerable<XElement> paragraphs)
    {
        var errors = new List<string>();
        var styles = new NativeParagraphProperties(Read(zip, Related(zip, main, "styles", errors)));
        return Labels(paragraphs, Read(zip, Related(zip, main, "numbering", errors)), styles);
    }

    private static string Related(ZipArchive zip, string source, string kind, List<string> errors)
        => DocumentPackage.RelatedPart(zip, source, kind, errors, true)
            ?? throw new InvalidDataException(string.Join(" ", errors));

    private static XDocument Read(ZipArchive zip, string part)
    {
        using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing numbering part.")).Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }

    public static IReadOnlyList<string?> Labels(XDocument document, XDocument numbering)
        => Labels(document.Descendants(NativeParagraphProperties.W + "p"), numbering, null);

    private static IReadOnlyList<string?> Labels(IEnumerable<XElement> paragraphs, XDocument numbering, NativeParagraphProperties? styles)
    {
        var w = NativeParagraphProperties.W;
        var abstracts = numbering.Descendants(w + "abstractNum").ToDictionary(n => Required(n, "abstractNumId"));
        var instances = numbering.Descendants(w + "num").ToDictionary(n => Required(n, "numId"));
        var lists = new Dictionary<string, (Dictionary<int, XElement> Levels, Dictionary<int, XElement> Overrides, long?[] Counters)>();
        var result = new List<string?>();
        foreach (var paragraph in paragraphs)
        {
            var id = (string?)Find("numId")?.Attribute(w + "val");
            if (id is null or "0") { result.Add(null); continue; }
            var current = int.Parse((string?)Find("ilvl")?.Attribute(w + "val") ?? "0", CultureInfo.InvariantCulture);
            if (!lists.TryGetValue(id, out var list))
            {
                var instance = instances[id];
                var abstractId = Required(instance.Element(w + "abstractNumId"), "val");
                var definitions = abstracts[abstractId].Elements(w + "lvl").ToDictionary(l => int.Parse(Required(l, "ilvl"), CultureInfo.InvariantCulture));
                var changes = instance.Elements(w + "lvlOverride").ToDictionary(l => int.Parse(Required(l, "ilvl"), CultureInfo.InvariantCulture));
                foreach (var (level, value) in changes) { if (value.Element(w + "lvl") is { } replacement) { definitions[level] = replacement; } }
                list = (definitions, changes, new long?[9]);
                lists.Add(id, list);
            }
            var (levels, overrides, values) = list;
            long Start(int level) => long.Parse((string?)overrides.GetValueOrDefault(level)?.Element(w + "startOverride")?.Attribute(w + "val")
                ?? (string?)levels[level].Element(w + "start")?.Attribute(w + "val") ?? "0", CultureInfo.InvariantCulture);
            values[current] = values[current] is { } prior ? prior + 1 : Start(current);
            for (var level = current + 1; level < values.Length; level++)
            {
                if (!levels.TryGetValue(level, out var definition)) { continue; }
                var restart = (string?)definition.Element(w + "lvlRestart")?.Attribute(w + "val");
                var after = restart is null ? level - 1 : int.Parse(restart, CultureInfo.InvariantCulture) - 1;
                if (after >= current) { values[level] = null; }
            }
            var format = Required(levels[current].Element(w + "numFmt"), "val");
            var template = (string?)levels[current].Element(w + "lvlText")?.Attribute(w + "val") ?? "";
            var label = new StringBuilder();
            for (var index = 0; index < template.Length; index++)
            {
                if (template[index] == '%' && index + 1 < template.Length && template[index + 1] is >= '1' and <= '9')
                {
                    var referenced = template[++index] - '1';
                    if (referenced <= current) { label.Append(Format(values[referenced] ?? Start(referenced), Required(levels[referenced].Element(w + "numFmt"), "val"))); }
                }
                else { label.Append(template[index]); }
            }
            result.Add(format == "none" || label.Length == 0 ? null : label.ToString());

            XElement? Find(string name) => styles is null ? paragraph.Element(w + "pPr")?.Element(w + "numPr")?.Element(w + name)
                : styles.Find(paragraph, "numPr", name);
        }
        return result;

        string Required(XElement? element, string attribute) => (string?)element?.Attribute(w + attribute) ?? throw new InvalidDataException("Missing native numbering identity or format.");
    }

    private static string Format(long value, string format)
    {
        if (format == "decimal") { return value.ToString(CultureInfo.InvariantCulture); }
        if (format is "upperLetter" or "lowerLetter")
        {
            if (value < 1 || value > 32767) { throw new InvalidDataException("Alphabetic label lies outside the fixture checker range."); }
            var letter = (char)((format == "upperLetter" ? 'A' : 'a') + (value - 1) % 26);
            return new string(letter, checked((int)((value - 1) / 26 + 1)));
        }
        if (format is "upperRoman" or "lowerRoman")
        {
            if (value < 1 || value > 3999) { throw new InvalidDataException("Roman label lies outside the fixture checker range."); }
            var result = new StringBuilder();
            foreach (var (number, text) in new[] { (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
            {
                while (value >= number) { result.Append(text); value -= number; }
            }
            return format == "upperRoman" ? result.ToString() : result.ToString().ToLowerInvariant();
        }
        if (format == "none") { return ""; }
        throw new InvalidDataException("Numbering format lies outside the fixture checker profile.");
    }
}

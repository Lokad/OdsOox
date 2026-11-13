using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public sealed record FieldFormat(string? Language, string? Color)
{
    public bool Hidden { get; init; }
}
public sealed record FieldValue(string Part, int Paragraph, int Offset, string Instruction, string Result, bool Locked, bool Dirty)
{
    public int EndParagraph { get; init; } = Paragraph;
    public int EndOffset { get; init; } = Offset;
    public IReadOnlyList<FieldFormat> InstructionFormats { get; init; } = [];
    public IReadOnlyList<FieldFormat> ResultFormats { get; init; } = [];
}
public sealed record DocumentFields(IReadOnlyList<FieldValue> Values, IReadOnlyList<string> Errors)
{
    public static DocumentFields Read(string path)
        => Read(path, "word/document.xml");
    public static DocumentFields Read(string path, string documentPart)
    {
        using var zip = ZipFile.OpenRead(path);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var values = new List<FieldValue>(); var errors = new List<string>();
        var stylePart = DocumentPackage.RelatedPart(zip, documentPart, "styles", errors, false);
        var styleEntry = stylePart is null ? null : zip.GetEntry(stylePart); XDocument styles;
        if (styleEntry is null) { styles = new(); }
        else { using var stream = styleEntry.Open(); styles = XDocument.Load(stream); }
        var definitions = styles.Descendants(w + "style").GroupBy(s => (string?)s.Attribute(w + "styleId") ?? "").ToDictionary(g => g.Key, g => g.ToArray());
        foreach (var part in zip.Entries.Where(e => e.FullName == documentPart || e.FullName is "word/footnotes.xml" or "word/endnotes.xml"
            || e.FullName.StartsWith("word/header", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)
            || e.FullName.StartsWith("word/footer", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            using var stream = part.Open(); var xml = XDocument.Load(stream);
            var stack = new Stack<Frame>(); XElement? story = null;
            foreach (var (paragraph, index) in xml.Descendants(w + "p").Where(p => !Carrier(p) && !p.Ancestors().Any(n => n.Name == w + "footnote" || n.Name == w + "endnote"
                ? (string?)n.Attribute(w + "type") is "separator" or "continuationSeparator" or "continuationNotice" : false)).Select((p, i) => (p, i)))
            {
                var currentStory = paragraph.Ancestors().FirstOrDefault(n => n.Name == w + "footnote" || n.Name == w + "endnote") ?? xml.Root;
                if (story != currentStory)
                {
                    if (stack.Count != 0) { errors.Add("A field crosses its body/note/header/footer story boundary or has no ending."); stack.Clear(); }
                    story = currentStory;
                }
                foreach (var frame in stack.Where(f => f.Separated)) { frame.Result.Append('\n'); }
                foreach (var (node, offset, _) in DocumentText.Walk(paragraph))
                {
                    if (node.Name == w + "fldSimple")
                    {
                        var text = Text(node); var formats = node.Descendants(w + "t").Select(Format).ToArray();
                        values.Add(new(part.FullName, index, offset, ((string?)node.Attribute(w + "instr") ?? "").Trim(), text, Flag(node, "fldLock"), Flag(node, "dirty"))
                        { EndOffset = offset + DocumentText.Read(node).Length, InstructionFormats = formats.Take(1).ToArray(), ResultFormats = formats });
                    }
                    else if (node.Name == w + "fldChar")
                    {
                        var type = (string?)node.Attribute(w + "fldCharType");
                        if (type == "begin") { stack.Push(new(index, offset, Flag(node, "fldLock"), Flag(node, "dirty"), paragraph.Ancestors(w + "tc").FirstOrDefault())); }
                        else if (type == "separate")
                        { if (stack.Count == 0 || stack.Peek().Separated) { errors.Add("An unmatched/duplicate field separator was found."); } else { stack.Peek().Separated = true; } }
                        else if (type == "end")
                        {
                            if (stack.Count == 0) { errors.Add("A field end has no beginning."); continue; }
                            var frame = stack.Pop(); if (!frame.Separated) { errors.Add("A field has no cached-result separator."); }
                            if (frame.Cell != paragraph.Ancestors(w + "tc").FirstOrDefault()) { errors.Add("A field endpoint crosses a table-cell boundary."); }
                            values.Add(new(part.FullName, frame.Paragraph, frame.Offset, frame.Code.ToString().Trim(), frame.Result.ToString(), frame.Locked, frame.Dirty)
                            { EndParagraph = index, EndOffset = offset, InstructionFormats = frame.InstructionFormats, ResultFormats = frame.ResultFormats });
                        }
                        else { errors.Add("A field marker has an invalid type."); }
                    }
                    else if (node.Name == w + "instrText")
                    {
                        if (stack.Count == 0 || stack.Peek().Separated) { errors.Add("A field instruction occurs outside its code range."); }
                        else { stack.Peek().Code.Append(node.Value); stack.Peek().InstructionFormats.Add(Format(node)); }
                    }
                    else if (node.Name == w + "t" || node.Parent?.Name == w + "r" && (node.Name == w + "tab" || node.Name == w + "br"))
                    {
                        var text = node.Name == w + "t" ? node.Value : node.Name == w + "tab" ? "\t" : "\n";
                        foreach (var frame in stack.Where(f => f.Separated)) { frame.Result.Append(text); frame.ResultFormats.Add(Format(node)); }
                    }
                }
            }
            if (stack.Count != 0) { errors.Add("A field has no ending in its story."); }
        }
        return new(values, errors);
        FieldFormat Format(XElement node)
        {
            var run = node.Ancestors(w + "r").FirstOrDefault()?.Element(w + "rPr");
            var paragraph = node.Ancestors(w + "p").FirstOrDefault()?.Element(w + "pPr");
            var hidden = Property("vanish");
            return new(Property("lang"), Property("color")) { Hidden = hidden is "1" or "true" or "on" };
            string? Property(string name)
            {
                var direct = Value(run?.Element(w + name)); if (direct is not null) { return direct; }
                foreach (var id in new[] { (string?)run?.Element(w + "rStyle")?.Attribute(w + "val"), (string?)paragraph?.Element(w + "pStyle")?.Attribute(w + "val") })
                {
                    var current = id; var visited = new HashSet<string>();
                    while (current is not null && visited.Add(current) && definitions.TryGetValue(current, out var matches) && matches.Length == 1)
                    {
                        var definition = matches[0]; var value = Value(definition.Element(w + "rPr")?.Element(w + name));
                        if (value is not null) { return value; } current = (string?)definition.Element(w + "basedOn")?.Attribute(w + "val");
                    }
                }
                return Value(styles.Root?.Element(w + "docDefaults")?.Element(w + "rPrDefault")?.Element(w + "rPr")?.Element(w + name));
                string? Value(XElement? element) => element is null ? null : (string?)element.Attribute(w + "val") ?? (name == "vanish" ? "1" : null);
            }
        }
        static bool Flag(XElement node, string name) => (string?)node.Attribute(node.Name.Namespace + name) is "true" or "1" or "on";
        string Text(XElement node) => string.Concat(node.Descendants().Where(e => e.Name == w + "t" || e.Parent?.Name == w + "r" && (e.Name == w + "tab" || e.Name == w + "br")).Select(e => e.Name == w + "t" ? e.Value : e.Name == w + "tab" ? "\t" : "\n"));
        bool Carrier(XElement paragraph)
        {
            var spacing = paragraph.Element(w + "pPr")?.Element(w + "spacing");
            return !paragraph.Elements().Any(e => e.Name != w + "pPr") && (string?)spacing?.Attribute(w + "before") == "0"
                && (string?)spacing?.Attribute(w + "after") == "0" && (string?)spacing?.Attribute(w + "line") == "1" && (string?)spacing?.Attribute(w + "lineRule") == "exact";
        }
    }

    private sealed class Frame(int paragraph, int offset, bool locked, bool dirty, XElement? cell)
    {
        public int Paragraph { get; } = paragraph;
        public XElement? Cell { get; } = cell;
        public int Offset { get; } = offset;
        public bool Locked { get; } = locked;
        public bool Dirty { get; } = dirty;
        public bool Separated { get; set; }
        public StringBuilder Code { get; } = new();
        public StringBuilder Result { get; } = new();
        public List<FieldFormat> InstructionFormats { get; } = [];
        public List<FieldFormat> ResultFormats { get; } = [];
    }
}

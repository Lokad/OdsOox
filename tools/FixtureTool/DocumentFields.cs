using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public sealed record FieldValue(string Part, int Paragraph, int Offset, string Instruction, string Result, bool Locked, bool Dirty);
public sealed record DocumentFields(IReadOnlyList<FieldValue> Values, IReadOnlyList<string> Errors)
{
    public static DocumentFields Read(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var values = new List<FieldValue>(); var errors = new List<string>();
        foreach (var part in zip.Entries.Where(e => e.FullName is "word/document.xml" or "word/footnotes.xml" or "word/endnotes.xml"
            || e.FullName.StartsWith("word/header", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)
            || e.FullName.StartsWith("word/footer", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)).OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            using var stream = part.Open(); var xml = XDocument.Load(stream);
            foreach (var (paragraph, index) in xml.Descendants(w + "p").Where(p => !Carrier(p) && !p.Ancestors().Any(n => n.Name == w + "footnote" || n.Name == w + "endnote"
                ? (string?)n.Attribute(w + "type") is "separator" or "continuationSeparator" or "continuationNotice" : false)).Select((p, i) => (p, i)))
            {
                var offset = 0; var stack = new Stack<Frame>();
                foreach (var node in paragraph.Descendants())
                {
                    if (node.Name == w + "fldSimple")
                    {
                        var text = Text(node); values.Add(new(part.FullName, index, offset, ((string?)node.Attribute(w + "instr") ?? "").Trim(), text, Flag(node, "fldLock"), Flag(node, "dirty")));
                    }
                    else if (node.Name == w + "fldChar")
                    {
                        var type = (string?)node.Attribute(w + "fldCharType");
                        if (type == "begin") { stack.Push(new(offset, Flag(node, "fldLock"), Flag(node, "dirty"))); }
                        else if (type == "separate")
                        { if (stack.Count == 0 || stack.Peek().Separated) { errors.Add("An unmatched/duplicate field separator was found."); } else { stack.Peek().Separated = true; } }
                        else if (type == "end")
                        {
                            if (stack.Count == 0) { errors.Add("A field end has no beginning."); continue; }
                            var frame = stack.Pop(); if (!frame.Separated) { errors.Add("A field has no cached-result separator."); }
                            values.Add(new(part.FullName, index, frame.Offset, frame.Code.ToString().Trim(), frame.Result.ToString(), frame.Locked, frame.Dirty));
                        }
                        else { errors.Add("A field marker has an invalid type."); }
                    }
                    else if (node.Name == w + "instrText")
                    {
                        if (stack.Count == 0 || stack.Peek().Separated) { errors.Add("A field instruction occurs outside its code range."); }
                        else { stack.Peek().Code.Append(node.Value); }
                    }
                    else if (node.Name == w + "t" || node.Parent?.Name == w + "r" && (node.Name == w + "tab" || node.Name == w + "br"))
                    {
                        var text = node.Name == w + "t" ? node.Value : node.Name == w + "tab" ? "\t" : "\n";
                        foreach (var frame in stack.Where(f => f.Separated)) { frame.Result.Append(text); }
                        offset += text.Length;
                    }
                }
                if (stack.Count != 0) { errors.Add("A field crosses its paragraph boundary or has no ending."); }
            }
        }
        return new(values, errors);
        static bool Flag(XElement node, string name) => (string?)node.Attribute(node.Name.Namespace + name) is "true" or "1" or "on";
        string Text(XElement node) => string.Concat(node.Descendants().Where(e => e.Name == w + "t" || e.Parent?.Name == w + "r" && (e.Name == w + "tab" || e.Name == w + "br")).Select(e => e.Name == w + "t" ? e.Value : e.Name == w + "tab" ? "\t" : "\n"));
        bool Carrier(XElement paragraph)
        {
            var spacing = paragraph.Element(w + "pPr")?.Element(w + "spacing");
            return !paragraph.Elements().Any(e => e.Name != w + "pPr") && (string?)spacing?.Attribute(w + "before") == "0"
                && (string?)spacing?.Attribute(w + "after") == "0" && (string?)spacing?.Attribute(w + "line") == "1" && (string?)spacing?.Attribute(w + "lineRule") == "exact";
        }
    }

    private sealed class Frame(int offset, bool locked, bool dirty)
    {
        public int Offset { get; } = offset;
        public bool Locked { get; } = locked;
        public bool Dirty { get; } = dirty;
        public bool Separated { get; set; }
        public StringBuilder Code { get; } = new();
        public StringBuilder Result { get; } = new();
    }
}

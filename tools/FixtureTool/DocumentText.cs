using System.Text;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// SET has no displayed result (ECMA-376 17.16.5.57). Cached SET text and
// explicitly vanished text remain in field dumps, but do not move visible anchors.
public static class DocumentText
{
    // Inspect stored history with the same field/visibility rules. Native revision
    // wrappers and paragraph marks stay intact for the caller's view projection.
    internal static void DecodeDeletedText(XContainer content)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        foreach (var text in content.Descendants(w + "delText")) { text.Name = w + "t"; }
        foreach (var instruction in content.Descendants(w + "delInstrText")) { instruction.Name = w + "instrText"; }
    }

    public static string Read(XElement paragraph) => string.Concat(Walk(paragraph).Select(n => n.Text));
    public static IEnumerable<(XElement Node, int Offset, string Text)> Walk(XElement paragraph)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var frames = new Stack<Frame>(); var offset = 0;
        foreach (var node in paragraph.Descendants())
        {
            if (node.Name == w + "fldChar")
            {
                var type = (string?)node.Attribute(w + "fldCharType");
                if (type == "begin") { frames.Push(new()); }
                else if (type == "separate" && frames.Count != 0) { frames.Peek().Separated = true; }
                else if (type == "end" && frames.Count != 0) { frames.Pop(); }
            }
            else if (node.Name == w + "instrText" && frames.Count != 0 && !frames.Peek().Separated) { frames.Peek().Instruction.Append(node.Value); }
            var text = node.Name == w + "t" ? node.Value : node.Parent?.Name == w + "r" && node.Name == w + "tab" ? "\t" : node.Parent?.Name == w + "r" && node.Name == w + "br" && (string?)node.Attribute(w + "type") is null or "textWrapping" ? "\n" : "";
            if (text.Length != 0)
            {
                var vanish = node.Ancestors(w + "r").FirstOrDefault()?.Element(w + "rPr")?.Element(w + "vanish");
                var hidden = vanish is not null && (string?)vanish.Attribute(w + "val") is not ("0" or "false" or "off");
                if (hidden || frames.Any(f => !f.Separated || Setter(f.Instruction.ToString())) || node.Ancestors(w + "fldSimple").Any(f => Setter((string?)f.Attribute(w + "instr") ?? ""))) { text = ""; }
            }
            yield return (node, offset, text); offset += text.Length;
        }
        static bool Setter(string instruction) { var code = instruction.Trim(); return code.StartsWith("SET", StringComparison.OrdinalIgnoreCase) && (code.Length == 3 || code.Length > 3 && char.IsWhiteSpace(code[3])); }
    }
    private sealed class Frame
    { public StringBuilder Instruction { get; } = new(); public bool Separated { get; set; } }
}

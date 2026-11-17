using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Find stored text, including hidden runs, independently of the producer's run segmentation.
internal static class NativeTextSelections
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    public static IReadOnlyList<XElement[]> ForIntent(XContainer document, JsonElement intent)
    {
        var matches = Find(document, intent.GetProperty("text").GetString() ?? "", intent.TryGetProperty("paragraph", out var paragraph) ? paragraph.GetInt32() : null);
        if (!intent.TryGetProperty("occurrence", out var occurrence)) { return matches; }
        var index = occurrence.GetInt32();
        if (index < 0) { throw new InvalidDataException("A text occurrence must be nonnegative."); }
        return index < matches.Count ? [matches[index]] : [];
    }
    public static IReadOnlyList<XElement[]> Find(XContainer document, string text)
        => Find(document, text, null);
    public static IReadOnlyList<XElement[]> Find(XContainer document, string text, int? paragraphIndex)
    {
        if (text.Length == 0) { throw new InvalidDataException("A text selection must be nonempty."); }
        var matches = new List<XElement[]>();
        foreach (var (paragraph, index) in document.Descendants(W + "p").Select((paragraph, index) => (paragraph, index)))
        {
            if (paragraphIndex is not null && paragraphIndex != index) { continue; }
            var pieces = new List<(XElement Run, int Start, int End)>(); var value = new StringBuilder();
            foreach (var run in paragraph.Descendants(W + "r").Where(run => run.Ancestors(W + "p").First() == paragraph))
            {
                var start = value.Length;
                foreach (var node in run.Descendants().Where(node => node.Ancestors(W + "r").FirstOrDefault() == run))
                {
                    if (node.Name == W + "t") { value.Append(node.Value); }
                    else if (node.Name == W + "tab") { value.Append('\t'); }
                    else if (node.Name == W + "br" || node.Name == W + "cr") { value.Append('\n'); }
                }
                if (value.Length != start) { pieces.Add((run, start, value.Length)); }
            }
            var content = value.ToString(); var offset = 0;
            while ((offset = content.IndexOf(text, offset, StringComparison.Ordinal)) >= 0)
            {
                var end = offset + text.Length;
                matches.Add(pieces.Where(piece => piece.End > offset && piece.Start < end).Select(piece => piece.Run).ToArray());
                offset++;
            }
        }
        return matches;
    }
}

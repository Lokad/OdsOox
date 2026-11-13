using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtIndexSourceReader(IMemoryBudget budget, ConversionContext context)
{
    private const string Text = OdfPackage.Text;

    public async Task<WordField?> ReadAsync(XmlPart xml)
    {
        using var scratch = context.Reserve(budget, 65536);
        var r = xml.Reader;
        var level = Level(r.GetAttribute("outline-level", Text));
        var headings = Boolean(r.GetAttribute("use-outline-level", Text), true);
        var marks = Boolean(r.GetAttribute("use-index-marks", Text), false);
        var styles = Boolean(r.GetAttribute("use-index-source-styles", Text), false);
        var scope = r.GetAttribute("index-scope", Text)?.Trim() ?? "document";
        if (scope is not ("document" or "chapter")) { context.Invalid("The table-of-contents scope is invalid."); }
        var relative = r.GetAttribute("relative-tab-stop-position", Text);
        if (relative is not null) { Boolean(relative, true); }
        var mapped = headings && !marks && !styles && scope == "document";
        if (!mapped)
        { context.Unsupported("This index source uses marks, source styles, chapter scope or disabled headings; its saved content is retained without a weakened native generation instruction."); }
        if (relative is not null)
        { context.Unsupported("Explicit index tab-position regeneration has no qualified native mapping; saved content is retained without generation."); mapped = false; }
        mapped &= xml.CheckAttributes((Text, "outline-level"), (Text, "use-outline-level"), (Text, "use-index-marks"),
            (Text, "use-index-source-styles"), (Text, "index-scope"), (Text, "relative-tab-stop-position"));
        var depth = r.Depth;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (r.NodeType == XmlNodeType.Element)
                {
                    if (xml.Is(Text, "index-title-template"))
                    { context.Unsupported("The index title creation template has no native mapping; the complete saved title is retained separately from its TOC field."); }
                    else
                    {
                        context.Unsupported("This index entry/source template has no qualified native regeneration mapping; its saved content is retained without generation.");
                        mapped = false;
                    }
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("An index source requires template elements."); }
            }
        }
        return mapped ? new("TOC \\o \"1-" + level.ToString(CultureInfo.InvariantCulture) + "\" \\u \\h", false) { Dirty = false } : null;
    }

    private bool Boolean(string? value, bool fallback) => value is null ? fallback : DocumentTemporalStyles.Boolean(value, context);
    private int Level(string? source)
    {
        if (source is null) { return 9; }
        var digits = source.AsSpan().Trim(); if (!digits.IsEmpty && digits[0] == '+') { digits = digits[1..]; }
        if (digits.IsEmpty || digits.IndexOfAnyExcept("0123456789") >= 0) { context.Invalid("A table-of-contents outline level must be a positive integer."); }
        digits = digits.TrimStart('0'); if (digits.IsEmpty) { context.Invalid("A table-of-contents outline level must be positive."); }
        // The document path already rejects actual headings beyond Word's nine levels.
        return digits.Length > 1 ? 9 : Math.Min(9, digits[0] - '0');
    }
}

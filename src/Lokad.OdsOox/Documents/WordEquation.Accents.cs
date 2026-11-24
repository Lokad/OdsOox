using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    internal enum AccentKind { Mark, Bar, GroupingBrace }

    [Flags]
    internal enum AccentWidth { Native = 0, WideHat = 1, FixedVector = 2 }

    internal sealed record Accent(string Command, string Value, AccentKind Kind, AccentWidth Width = AccentWidth.Native)
    {
        public MathPaint? Paint { get; init; }
    }

    private sealed partial class Parser
    {
        private AccentWidth adjustedAccentWidths;

        private static Accent? GroupingBrace(bool below, string? mark, string? stretchy) => (below, mark, stretchy) switch
        {
            (true, "⏟", null or "true") => new("underbrace", "⏟", AccentKind.GroupingBrace),
            (false, "⏞", null or "true") => new("overbrace", "⏞", AccentKind.GroupingBrace),
            _ => null
        };

        private async Task<Accent?> ReadAccentAsync(XmlPart xml, bool below, int nesting)
        {
            if (nesting == 64 || !xml.Is(MathMl, "mo"))
            {
                xml.Unsupported("This MathML accent needs a single operator mark; the equation is omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
                return null;
            }
            var stretchy = xml.Reader.GetAttribute("stretchy");
            if (stretchy is not (null or "true" or "false")) { context.Invalid("The MathML accent stretchy value is invalid."); }
            var paint = ReadMathColor(xml);
            xml.CheckAttributes(("", "stretchy"), ("", "mathcolor"));
            var mark = await ReadLeafAsync(xml, true).ConfigureAwait(false);
            Admit(256);
            var accent = (below, mark, stretchy) switch
            {
                (true, "\u0332", null or "true") => new Accent("underline", "bot", AccentKind.Bar),
                (false, "¯", null or "true") => new Accent("overline", "top", AccentKind.Bar),
                // The combining forms of the hat and vector resize in Word.
                (false, "^", "false") => new Accent("hat", "\u02C6", AccentKind.Mark),
                (false, "^", null or "true") => new Accent("widehat", "\u0302", AccentKind.Mark, AccentWidth.WideHat),
                (false, "\u20D7", "true") => new Accent("widevec", "\u20D7", AccentKind.Mark),
                (false, "\u20D7", "false") => new Accent("vec", "\u20D7", AccentKind.Mark, AccentWidth.FixedVector),
                (false, "˙", null or "false") => new Accent("dot", "\u0307", AccentKind.Mark),
                (false, "~", "false") => new Accent("tilde", "\u02DC", AccentKind.Mark),
                _ => GroupingBrace(below, mark, stretchy)
            };
            if (accent is null)
            {
                xml.Unsupported("This MathML accent mark or width has no qualified mapping; the equation is omitted.");
                return null;
            }
            adjustedAccentWidths |= accent.Width;
            return paint is null ? accent : accent with { Paint = paint };
        }

        private async Task<Accent?> ReadDefaultGroupingBraceAsync(XmlPart xml, bool below)
        {
            var reader = xml.Reader;
            var stretchy = reader.GetAttribute("stretchy");
            var paint = ReadMathColor(xml);
            if (stretchy is not (null or "true") || !xml.CheckAttributes(("", "stretchy"), ("", "mathcolor")))
            {
                await xml.SkipElementAsync().ConfigureAwait(false);
                return null;
            }

            // The default accent can be one specific character. Leave other
            // bounds on the streaming omission path without retaining the token.
            var glyph = below ? '⏟' : '⏞';
            var found = false;
            var qualified = true;
            if (reader.IsEmptyElement) { return null; }
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement) { break; }
                if (reader.NodeType == XmlNodeType.Element)
                {
                    await xml.SkipElementAsync().ConfigureAwait(false);
                    qualified = false;
                    continue;
                }
                if (!qualified || !IsText(reader.NodeType)) { continue; }
                int count;
                while (qualified && (count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                {
                    foreach (var c in xml.TextChunk(count))
                    {
                        if (c is ' ' or '\t' or '\r' or '\n') { continue; }
                        if (c != glyph || found)
                        {
                            qualified = false;
                            break;
                        }
                        found = true;
                    }
                }
            }
            return qualified && found && GroupingBrace(below, below ? "⏟" : "⏞", stretchy) is { } brace ? brace with { Paint = paint } : null;
        }

        private void ReportAccentWidths()
        {
            if ((adjustedAccentWidths & AccentWidth.WideHat) != 0)
            { context.Unsupported("A wide MathML hat uses Word's limited accent width; the editable hat and base are retained."); }
            if ((adjustedAccentWidths & AccentWidth.FixedVector) != 0)
            { context.Unsupported("A fixed-width MathML vector arrow uses Word's stretching accent; the editable arrow and base are retained."); }
        }
    }
}

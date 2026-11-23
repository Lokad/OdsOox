namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    [Flags]
    internal enum AccentWidth { Native = 0, WideHat = 1, FixedVector = 2 }

    internal sealed record Accent(string Command, string Value, bool Bar = false, AccentWidth Width = AccentWidth.Native);

    private sealed partial class Parser
    {
        private AccentWidth adjustedAccentWidths;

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
            xml.CheckAttributes(("", "stretchy"));
            var mark = await ReadLeafAsync(xml, true).ConfigureAwait(false);
            Admit(256);
            var accent = (below, mark, stretchy) switch
            {
                (true, "\u0332", null or "true") => new Accent("underline", "bot", Bar: true),
                (false, "¯", null or "true") => new Accent("overline", "top", Bar: true),
                // The combining forms of the hat and vector resize in Word.
                (false, "^", "false") => new Accent("hat", "\u02C6"),
                (false, "^", null or "true") => new Accent("widehat", "\u0302", Width: AccentWidth.WideHat),
                (false, "\u20D7", "true") => new Accent("widevec", "\u20D7"),
                (false, "\u20D7", "false") => new Accent("vec", "\u20D7", Width: AccentWidth.FixedVector),
                (false, "˙", null or "false") => new Accent("dot", "\u0307"),
                (false, "~", "false") => new Accent("tilde", "\u02DC"),
                _ => null
            };
            if (accent is null)
            {
                xml.Unsupported("This MathML accent mark or width has no qualified mapping; the equation is omitted.");
                return null;
            }
            adjustedAccentWidths |= accent.Width;
            return accent;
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

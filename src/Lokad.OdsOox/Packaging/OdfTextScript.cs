using System.Buffers;
using System.Text;

namespace Lokad.OdsOox;

internal enum TextScript { Latin, Asian, Complex, Weak }

// ODF 1.3/1.4, section 20.358, table 23. Unassigned scalars inherit the preceding
// classified script within the paragraph; an initial weak scalar uses Latin.
internal static class OdfTextScript
{
    public static TextScript Classify(Rune rune) => rune.Value switch
    {
        >= 0x1100 and <= 0x11FF or >= 0x2E80 and <= 0x31BF or >= 0x31C0 and <= 0x31EF
            or >= 0x3200 and <= 0x4DBF or >= 0x4E00 and <= 0xA4CF or >= 0xAC00 and <= 0xD7AF
            or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE4F or >= 0xFF00 and <= 0xFFEF
            or >= 0x20000 and <= 0x2A6DF or >= 0x2F800 and <= 0x2FA1F => TextScript.Asian,
        >= 0x0590 and <= 0x074F or >= 0x0780 and <= 0x07BF or >= 0x0900 and <= 0x109F
            or >= 0x1200 and <= 0x137F or >= 0x1780 and <= 0x18AF or >= 0xFB50 and <= 0xFDFF
            or >= 0xFE70 and <= 0xFEFF => TextScript.Complex,
        >= 0x0003 and <= 0x001F or >= 0x0021 and <= 0x009F or >= 0x00A1 and <= 0x04FF
            or >= 0x0530 and <= 0x058F or >= 0x10A0 and <= 0x10FF or >= 0x13A0 and <= 0x16FF
            or >= 0x1E00 and <= 0x1FFF or >= 0x2C60 and <= 0x2C7F or >= 0x2C80 and <= 0x2CE3
            or >= 0xA720 and <= 0xA7FF => TextScript.Latin,
        _ => TextScript.Weak
    };

    public static TextScript Advance(Rune rune, TextScript previous)
    { var script = Classify(rune); return script == TextScript.Weak ? previous : script; }

    public static (int Length, TextScript Script) Next(ReadOnlySpan<char> text, TextScript previous, ConversionContext context)
    {
        var position = 0; var selected = previous;
        while (position < text.Length)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (Rune.DecodeFromUtf16(text[position..], out var rune, out var consumed) != OperationStatus.Done)
            { context.Invalid("A text run contains an incomplete Unicode scalar."); }
            var script = Advance(rune, selected);
            if (position == 0) { selected = script; }
            else if (script != selected) { break; }
            position += consumed;
        }
        return (position, selected);
    }
}

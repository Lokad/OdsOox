using System.Drawing;
using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    internal readonly record struct MathPaint(int Rgb, byte Transparency)
    {
        public string NativeColor => Rgb.ToString("X6", CultureInfo.InvariantCulture);
    }

    private static bool TryHex(ReadOnlySpan<char> text, out uint value)
        => uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);

    private static int? NamedMathColor(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty || name.Length > 32) { return null; }
        // Known named colors are fixed sRGB values. System colors depend on the host.
        var token = name.ToString().Replace("grey", "gray", StringComparison.OrdinalIgnoreCase);
        var color = Color.FromName(token);
        return color.IsKnownColor && !color.IsSystemColor && color.A == 255 ? color.ToArgb() & 0xFFFFFF : null;
    }

    private sealed partial class Parser
    {
        private bool hasTransparency;
        public bool HasTransparency => hasTransparency;

        private MathPaint? ReadMathColor(XmlPart xml)
        {
            if (xml.Reader.GetAttribute("mathcolor") is not { } value) { return null; }
            var text = value.AsSpan().Trim(" \t\r\n");
            if (text is "transparent") { hasTransparency = true; return new(0, 255); }
            if (text.Length is 4 or 7 && text[0] == '#' && TryHex(text[1..], out var rgb))
            {
                if (text.Length == 4) { rgb = ((rgb & 0xF00) << 8 | (rgb & 0xF0) << 4 | rgb & 0xF) * 17; }
                return new((int)rgb, 0);
            }
            if (NamedMathColor(text) is { } named) { return new(named, 0); }
            xml.Unsupported("This MathML foreground color has no qualified mapping; inherited paint is retained.");
            return null;
        }
    }
}

using System.Globalization;

namespace Lokad.OdsOox;

internal enum NumberSectionColor : byte { None, Black, Blue, Cyan, Green, Magenta, Red, White, Yellow }

internal static class NumberSectionColors
{
    public static NumberSectionColor Read(ReadOnlySpan<char> value)
    {
        if (value.Length != 7 || value[0] != '#'
            || !uint.TryParse(value[1..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
        { return NumberSectionColor.None; }
        return rgb switch
        {
            0x000000 => NumberSectionColor.Black, 0x0000ff => NumberSectionColor.Blue,
            0x00ffff => NumberSectionColor.Cyan, 0x00ff00 => NumberSectionColor.Green,
            0xff00ff => NumberSectionColor.Magenta, 0xff0000 => NumberSectionColor.Red,
            0xffffff => NumberSectionColor.White, 0xffff00 => NumberSectionColor.Yellow,
            _ => NumberSectionColor.None
        };
    }

    public static string Token(this NumberSectionColor color) => color switch
    {
        NumberSectionColor.Black => "[BLACK]", NumberSectionColor.Blue => "[BLUE]",
        NumberSectionColor.Cyan => "[CYAN]", NumberSectionColor.Green => "[GREEN]",
        NumberSectionColor.Magenta => "[MAGENTA]", NumberSectionColor.Red => "[RED]",
        NumberSectionColor.White => "[WHITE]", NumberSectionColor.Yellow => "[YELLOW]", _ => ""
    };
}

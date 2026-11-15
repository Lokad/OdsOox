using System.Globalization;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Finite native color bindings. Unqualified themes, tints and competing selectors
// must not be hidden by an old RGB/automatic fallback in a semantic fixture check.
internal static class NativeSpreadsheetColor
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static string? Read(XElement color, XDocument styles)
    {
        if (color.Attribute("tint") is { } tint && (!decimal.TryParse(tint.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) || amount != 0)) { return null; }
        var automatic = (string?)color.Attribute("auto") is "1" or "true";
        var rgb = (string?)color.Attribute("rgb"); var indexed = (string?)color.Attribute("indexed");
        if (color.Attribute("theme") is not null || (automatic ? 1 : 0) + (rgb is null ? 0 : 1) + (indexed is null ? 0 : 1) != 1) { return null; }
        if (automatic) { return "auto"; }
        if (rgb is not null) { return Rgb(rgb); }
        if (!int.TryParse(indexed, NumberStyles.None, CultureInfo.InvariantCulture, out var index)) { return null; }
        if (index == 64) { return "auto"; }
        var palette = styles.Root?.Element(S + "colors")?.Element(S + "indexedColors")?.Elements(S + "rgbColor").ToArray();
        return palette is not null ? index >= 0 && index < palette.Length && palette[index].Attribute("rgb") is { } value ? Rgb(value.Value) : null
            : index switch { 0 or 8 => "FF000000", 1 or 9 => "FFFFFFFF", _ => null };
    }

    private static string? Rgb(string value) => value.Length == 8 && value.AsSpan().IndexOfAnyExcept("0123456789abcdefABCDEF") < 0
        && value[..2] is "FF" or "ff" or "00" ? "FF" + value[2..].ToUpperInvariant() : null;
}
